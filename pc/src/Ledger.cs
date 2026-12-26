using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace MiniMini
{
    // 사용자가 정한 목표입니다. 한 달 · 한 해의 0은 "하루 × 주 목표에서 자동"입니다. 범위는 web/lib/achievements.js의 GOAL_LIMIT과 같습니다.
    sealed class Goal
    {
        public long From;      // 적용이 시작되는 분(다음 하루 시작)
        public int Daily = 360, Weekly = 5, Monthly, Yearly;   // 기본값도 achievements.js의 GOAL과 같습니다

        public static Goal Clamp(Goal g)
        {
            return new Goal
            {
                From = g.From,
                Daily = Math.Max(10, Math.Min(720, g.Daily)),
                Weekly = Math.Max(1, Math.Min(7, g.Weekly)),
                Monthly = g.Monthly <= 0 ? 0 : Math.Max(5, Math.Min(300, g.Monthly)),
                Yearly = g.Yearly <= 0 ? 0 : Math.Max(50, Math.Min(3000, g.Yearly)),
            };
        }

        public bool SameValues(Goal o) { return o != null && Daily == o.Daily && Weekly == o.Weekly && Monthly == o.Monthly && Yearly == o.Yearly; }

        public static string Minutes(int v)
        {
            if (v < 60) return v + "분";
            return v % 60 == 0 ? v / 60 + "시간" : v / 60 + "시간 " + v % 60 + "분";
        }
    }

    // 추가만 하는 로컬 원장입니다. 줄마다 앞 줄의 해시를 이어 받아서, 중간을 고치거나 빼면 그 줄부터 어긋납니다.
    // 분 기록(m)과 목표 기록(g) 두 가지 줄이 한 사슬에 섞여 있습니다.
    // 처음 열 때 사슬 전체를 확인해 메모리에 두고, 그 뒤에는 파일 끝에 붙은 줄만 이어서 읽습니다(10년치여도 분마다 다시 읽지 않음).
    sealed class Ledger
    {
        public static readonly string Zero = new string('0', 64);
        static readonly Regex BeatRx = new Regex("^\\{\"m\":(\\d+),\"s\":(\\d+),\"k\":(\\d+),\"h\":\"([0-9a-f]{64})\"\\}$", RegexOptions.Compiled);
        static readonly Regex GoalRx = new Regex("^\\{\"g\":(\\d+),\"d\":(\\d+),\"w\":(\\d+),\"mo\":(\\d+),\"y\":(\\d+),\"h\":\"([0-9a-f]{64})\"\\}$", RegexOptions.Compiled);

        readonly string path;
        string last = Zero;
        long lastMinute = -1, knownLength;   // knownLength: 확인을 마친 바이트 수(끝의 덜 쓴 줄은 다음에 읽음)
        int lineNo;

        public readonly List<Beat> Beats = new List<Beat>();
        public readonly List<Goal> Goals = new List<Goal>();
        public int Count { get { return Beats.Count; } }
        public int BrokenAt { get; private set; }   // 처음 어긋난 줄(0부터), 없으면 -1
        public long LastMinute { get { return lastMinute; } }
        public long Length { get { return knownLength; } }
        public int Generation { get; private set; }   // 처음부터 다시 읽을 때마다 늘어남(캐시를 버릴 때 씀)

        public Ledger(string path)
        {
            this.path = path;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            Reload();
        }

        void Reload()
        {
            BrokenAt = -1; last = Zero; lastMinute = -1; knownLength = 0; lineNo = 0;
            Beats.Clear();
            Goals.Clear();
            Generation++;
            ReadMore();
        }

        // 다른 프로세스(--goal, 업데이트 중인 새 버전)가 이어 쓴 줄을 읽습니다. 파일이 줄었으면(고쳐 쓴 것) 처음부터 다시 확인합니다.
        public void Refresh()
        {
            long len = File.Exists(path) ? new FileInfo(path).Length : 0;
            if (len < knownLength || (len > knownLength && !TailIntact())) Reload();
            else if (len > knownLength) ReadMore();
        }

        // 확인을 마친 자리 바로 앞이 여전히 마지막 해시로 끝나는지 봅니다. 앞부분을 고쳐 써서 길이가 늘어난 경우를 잡습니다.
        bool TailIntact()
        {
            if (knownLength == 0 || BrokenAt >= 0) return true;
            string want = last + "\"}\n";
            var tail = new byte[want.Length];
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (knownLength < tail.Length) return false;
                fs.Seek(knownLength - tail.Length, SeekOrigin.Begin);
                if (fs.Read(tail, 0, tail.Length) != tail.Length) return false;
            }
            return Encoding.ASCII.GetString(tail) == want;
        }

        void ReadMore()
        {
            if (!File.Exists(path)) return;
            byte[] data;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (fs.Length <= knownLength) return;
                fs.Seek(knownLength, SeekOrigin.Begin);
                data = new byte[fs.Length - knownLength];
                int got = 0, n;
                while (got < data.Length && (n = fs.Read(data, got, data.Length - got)) > 0) got += n;
                if (got < data.Length) Array.Resize(ref data, got);
            }
            int end = Array.LastIndexOf(data, (byte)'\n');
            if (end < 0) return;   // 아직 한 줄도 다 쓰이지 않음
            if (BrokenAt >= 0) { knownLength += end + 1; return; }   // 어긋난 뒤로는 확인하지 않습니다
            int start = 0;
            while (start <= end)
            {
                int nl = Array.IndexOf(data, (byte)'\n', start, end - start + 1);
                int len = nl - start;
                if (len > 0 && data[nl - 1] == '\r') len--;
                if (len > 0 && !Take(Encoding.ASCII.GetString(data, start, len))) { BrokenAt = lineNo; knownLength += end + 1; return; }
                lineNo++;
                start = nl + 1;
            }
            knownLength += end + 1;
        }

        // 한 줄을 확인하고 사슬에 잇습니다. 맞지 않으면 false입니다.
        bool Take(string line)
        {
            var m = BeatRx.Match(line);
            if (m.Success)
            {
                var b = new Beat { Minute = long.Parse(m.Groups[1].Value), Seconds = int.Parse(m.Groups[2].Value), Strokes = int.Parse(m.Groups[3].Value) };
                if (b.Seconds > 60 || b.Minute <= lastMinute || Hash(last, b) != m.Groups[4].Value) return false;
                Beats.Add(b);
                last = m.Groups[4].Value;
                lastMinute = b.Minute;
                return true;
            }
            m = GoalRx.Match(line);
            if (!m.Success) return false;
            var g = new Goal { From = long.Parse(m.Groups[1].Value), Daily = int.Parse(m.Groups[2].Value), Weekly = int.Parse(m.Groups[3].Value), Monthly = int.Parse(m.Groups[4].Value), Yearly = int.Parse(m.Groups[5].Value) };
            if (!Goal.Clamp(g).SameValues(g) || Hash(last, g) != m.Groups[6].Value) return false;
            Goals.Add(g);
            last = m.Groups[6].Value;
            return true;
        }

        // SHA-256 개체는 스레드마다 하나를 다시 씁니다(줄마다 새로 만들면 10년치 확인이 몇 배 느려짐).
        [ThreadStatic] static SHA256 sha;
        static readonly char[] HexDigits = "0123456789abcdef".ToCharArray();
        static string Sha(string s)
        {
            if (sha == null) sha = SHA256.Create();
            byte[] d = sha.ComputeHash(Encoding.ASCII.GetBytes(s));
            var c = new char[64];
            for (int i = 0; i < 32; i++) { c[i * 2] = HexDigits[d[i] >> 4]; c[i * 2 + 1] = HexDigits[d[i] & 15]; }
            return new string(c);
        }
        public static string Hash(string prev, Beat b) { return Sha(prev + "|" + b.Minute + "|" + b.Seconds + "|" + b.Strokes); }
        public static string Hash(string prev, Goal g) { return Sha(prev + "|g|" + g.From + "|" + g.Daily + "|" + g.Weekly + "|" + g.Monthly + "|" + g.Yearly); }

        public static string Line(Beat b, string h) { return "{\"m\":" + b.Minute + ",\"s\":" + b.Seconds + ",\"k\":" + b.Strokes + ",\"h\":\"" + h + "\"}"; }
        public static string Line(Goal g, string h) { return "{\"g\":" + g.From + ",\"d\":" + g.Daily + ",\"w\":" + g.Weekly + ",\"mo\":" + g.Monthly + ",\"y\":" + g.Yearly + ",\"h\":\"" + h + "\"}"; }

        void Write(string line, string h)
        {
            var bytes = Encoding.ASCII.GetBytes(line + "\n");
            using (var fs = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read))
            {
                // 끝에 덜 쓴 줄이 있으면(다른 프로세스가 쓰다 멈춤) 줄을 바꾸고 씁니다. 그 줄은 사슬에서 어긋난 줄로 남습니다.
                if (fs.Length > knownLength) { fs.WriteByte(10); if (BrokenAt < 0) BrokenAt = lineNo; lineNo++; }
                fs.Write(bytes, 0, bytes.Length);
            }
            last = h;
            lineNo++;
            if (BrokenAt < 0) knownLength = new FileInfo(path).Length;
        }

        public void Append(Beat b)
        {
            Refresh();
            if (b.Minute <= lastMinute) throw new InvalidOperationException("분은 앞으로만 갑니다");
            string h = Hash(last, b);
            Write(Line(b, h), h);
            lastMinute = b.Minute;
            Beats.Add(b);
        }

        public Goal AppendGoal(Goal g)
        {
            Refresh();
            g = Goal.Clamp(g);
            string h = Hash(last, g);
            Write(Line(g, h), h);
            Goals.Add(g);
            return g;
        }

        // 그 분에 적용되는 목표입니다. 같은 시작 분이면 나중에 쓴 줄이 이깁니다.
        public Goal GoalAt(long minute)
        {
            Goal best = null;
            foreach (var g in Goals) if (g.From <= minute && (best == null || g.From >= best.From)) best = g;
            return best ?? new Goal();
        }

        // 아직 시작하지 않은 목표가 있으면 그것, 없으면 지금 목표입니다(설정 화면에 보여 줄 값).
        public Goal Upcoming(long nowMinute)
        {
            Goal best = null;
            foreach (var g in Goals) if (best == null || g.From >= best.From) best = g;
            return best != null && best.From > nowMinute ? best : GoalAt(nowMinute);
        }
    }
}
