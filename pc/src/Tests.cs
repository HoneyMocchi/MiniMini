using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net.Sockets;
using System.Text;
using System.Windows.Forms;

namespace MiniMini
{
    // --selftest: 인정 규칙 · 원장 · 목표 · 업데이트 검증 · 화면 서버 · 아이콘을 바깥 네트워크 없이 확인합니다. 종료 코드 = 실패 수.
    static class Tests
    {
        static int failed;

        static void Check(string name, bool ok)
        {
            if (!ok) failed++;
            Console.WriteLine((ok ? "통과  " : "실패  ") + name);
        }
        static void Throws(string name, Action a, string contains)
        {
            string msg = null;
            try { a(); } catch (Exception ex) { msg = ex.Message; }
            Check(name, msg != null && msg.Contains(contains));
        }

        // 가짜 시간표를 1초씩 흘려 넣고 인정된 초를 셉니다.
        static int Run(int seconds, Func<int, bool> front, Func<int, bool> input, Func<int, bool> stroke, List<Beat> beats)
        {
            var tr = new Tracker();
            long lastInput = -1, lastCanvas = -1;
            const long start = 28900000L * 60;
            for (int t = 0; t < seconds; t++)
            {
                bool s = stroke(t);
                if (input(t) || s) lastInput = t;
                if (s) lastCanvas = t;
                var b = tr.Tick(start + t, front(t), lastInput < 0 ? -1 : (t - lastInput) * 1000L, lastCanvas < 0 ? -1 : (t - lastCanvas) * 1000L, s ? 1 : 0);
                if (b != null) beats.Add(b);
            }
            var tail = tr.Flush();
            if (tail != null) beats.Add(tail);
            int sum = 0;
            foreach (var b in beats) sum += b.Seconds;
            return sum;
        }

        public static int Run()
        {
            string dir = Path.Combine(Path.GetTempPath(), "minimini-selftest-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            Environment.SetEnvironmentVariable("MINIMINI_HOME", dir);   // 실제 데이터 폴더를 건드리지 않습니다
            try
            {
                RulesTests();
                LedgerTests(Path.Combine(dir, "ledger.jsonl"));
                GoalTests(Path.Combine(dir, "goal.jsonl"));
                ClosetTests(Path.Combine(dir, "closet.jsonl"));
                UpdateTests(dir);
                MeterTests();
                { var s1 = new Settings { Nick = "하나", ShareKey = "k1" }; s1.Save(); s1.Nick = "둘"; s1.Save(); var back = Settings.Load();
                  Check("설정 저장: 임시 파일로 바꿔 끼우고 다시 읽힘", back.Nick == "둘" && back.ShareKey == "k1" && !File.Exists(Paths.Settings + ".tmp")); }
                Check("별명: 제어 문자 · < > 빼고 공백 하나로, 20글자까지, 비면 null", Settings.CleanNick("  하나\u0000<b>  둘\t셋 ") == "하나b 둘셋" && Settings.CleanNick(" \u0001 ") == null && Settings.CleanNick(new string('가', 30)).Length == 20 && Settings.NewNick().StartsWith("그림친구 "));
                Check("화면 스타일: 모르는 값 · 빈 값은 다크, 아는 값은 그대로", new Settings { Theme = "rainbow" }.ThemeOrDefault == "dark" && new Settings().ThemeOrDefault == "dark" && new Settings { Theme = "pink" }.ThemeOrDefault == "pink" && !Json.Write(new Settings()).Contains("ThemeOrDefault"));
                HistoryTests(Path.Combine(dir, "history.txt"));
                ExternalWriterTests(Path.Combine(dir, "shared.jsonl"));
                ServerTests();
                IconTests(dir);
            }
            catch (Exception ex) { failed++; Console.WriteLine("예외  " + ex); }
            finally { try { Directory.Delete(dir, true); } catch { } }
            Console.WriteLine(failed == 0 ? "모두 통과" : "실패 " + failed + "개");
            return failed;
        }

        static void RulesTests()
        {
            Check("포토샵이 앞이 아니면 인정하지 않음", !Rules.Counts(false, 0, 0));
            Check("입력 유예 45초까지 인정", Rules.Counts(true, 45000, 0) && !Rules.Counts(true, 45001, 0));
            Check("캔버스 유예 5분까지 인정", Rules.Counts(true, 0, 300000) && !Rules.Counts(true, 0, 300001));
            Check("입력이나 캔버스 변화가 한 번도 없으면 인정하지 않음", !Rules.Counts(true, -1, 0) && !Rules.Counts(true, 0, -1));
            var beats = new List<Beat>();
            Check("3분 내내 그리면 180초, 분마다 기록 하나", Run(180, t => true, t => true, t => t % 10 == 0, beats) == 180 && beats.Count == 3 && beats.TrueForAll(b => b.Seconds == 60 && b.Strokes == 6));
            beats.Clear();
            Check("메뉴만 만지면 0초", Run(600, t => true, t => true, t => false, beats) == 0 && beats.Count == 0);
            beats.Clear();
            Check("획 한 번 뒤 손만 움직이면 5분까지만", Run(600, t => true, t => true, t => t == 0, beats) == 301);
            beats.Clear();
            Check("손을 멈추면 45초 뒤 멈춤", Run(600, t => true, t => false, t => t <= 60 && t % 10 == 0, beats) == 106);
            beats.Clear();
            Check("창을 오가면 포토샵에 있던 초만", Run(120, t => t < 60, t => true, t => t % 10 == 0, beats) == 60);
        }

        static void LedgerTests(string file)
        {
            var lg = new Ledger(file);
            for (int i = 0; i < 5; i++) lg.Append(new Beat { Minute = 28900000 + i, Seconds = 60 - i, Strokes = i });
            string[] good = File.ReadAllLines(file);
            Check("원장 다시 열기", new Ledger(file).Count == 5 && new Ledger(file).BrokenAt == -1);
            Throws("분은 앞으로만", () => lg.Append(new Beat { Minute = 28900002, Seconds = 1 }), "앞으로만");

            var again = new Ledger(file);
            again.Append(new Beat { Minute = 28900010, Seconds = 30, Strokes = 2 });
            Check("다시 연 원장에 이어 쓰기", new Ledger(file).Count == 6 && new Ledger(file).BrokenAt == -1);

            var edited = (string[])good.Clone();
            edited[2] = edited[2].Replace("\"s\":58", "\"s\":60");
            File.WriteAllLines(file, edited);
            Check("초를 고치면 그 줄에서 드러남", new Ledger(file).BrokenAt == 2);

            var removed = new List<string>(good);
            removed.RemoveAt(1);
            File.WriteAllLines(file, removed);
            Check("줄을 빼면 그 자리에서 드러남", new Ledger(file).BrokenAt == 1);

            var swapped = (string[])good.Clone();
            string tmp = swapped[3]; swapped[3] = swapped[4]; swapped[4] = tmp;
            File.WriteAllLines(file, swapped);
            Check("순서를 바꾸면 드러남", new Ledger(file).BrokenAt == 3);

            var forged = new List<string>(good);
            var fake = new Beat { Minute = 28900005, Seconds = 60, Strokes = 9 };
            forged.Add(Ledger.Line(fake, Ledger.Hash(Ledger.Zero, fake)));
            File.WriteAllLines(file, forged);
            Check("사슬에 맞지 않는 줄을 덧붙이면 드러남", new Ledger(file).BrokenAt == 5);
        }

        static void GoalTests(string file)
        {
            var c = Goal.Clamp(new Goal { Daily = 1, Weekly = 9, Monthly = 2, Yearly = 99999 });
            Check("목표 범위: 하루 10 ~ 720분, 주 1 ~ 7일, 달 5 ~ 300, 해 50 ~ 3000", c.Daily == 10 && c.Weekly == 7 && c.Monthly == 5 && c.Yearly == 3000);
            Check("달 · 해 0은 자동으로 남음", Goal.Clamp(new Goal { Monthly = 0, Yearly = 0 }).Monthly == 0);

            var lg = new Ledger(file);
            lg.Append(new Beat { Minute = 1000, Seconds = 60 });
            lg.AppendGoal(new Goal { From = 2000, Daily = 60, Weekly = 3 });
            lg.Append(new Beat { Minute = 1001, Seconds = 60 });
            lg.AppendGoal(new Goal { From = 2000, Daily = 90, Weekly = 4 });
            var re = new Ledger(file);
            Check("목표 줄과 분 줄이 한 사슬로 이어짐", re.BrokenAt == -1 && re.Count == 2 && re.Goals.Count == 2);
            Check("목표가 생기기 전에는 기본값", re.GoalAt(1999).Daily == 360);
            Check("같은 시작 분이면 나중에 쓴 목표", re.GoalAt(2000).Daily == 90 && re.GoalAt(5000).Weekly == 4);
            Check("아직 시작 전인 목표를 목표 창에 보여 줌", re.Upcoming(1500).Daily == 90);

            var lines = File.ReadAllLines(file);
            lines[1] = lines[1].Replace("\"d\":60", "\"d\":30");
            File.WriteAllLines(file, lines);
            Check("목표를 고치면 드러남", new Ledger(file).BrokenAt == 1);
            lines = File.ReadAllLines(file);
            lines[1] = lines[1].Replace("\"d\":30", "\"d\":5");
            File.WriteAllLines(file, lines);
            Check("범위 밖 목표는 받지 않음", new Ledger(file).BrokenAt == 1);

            var night = new DateTime(2026, 12, 31, 2, 0, 0, DateTimeKind.Local);
            var eve = new DateTime(2026, 12, 31, 23, 0, 0, DateTimeKind.Local);
            Check("새벽 2시에 바꾸면 그날 4시부터(아직 어제의 그림)", Clock.NextDayStartMinute(night) == Clock.ToMinute(new DateTime(2026, 12, 31, 4, 0, 0, DateTimeKind.Local).ToUniversalTime()));
            Check("밤 11시에 바꾸면 2027년 1월 1일 4시부터", Clock.NextDayStartMinute(eve) == Clock.ToMinute(new DateTime(2027, 1, 1, 4, 0, 0, DateTimeKind.Local).ToUniversalTime()));
        }

        static void ClosetTests(string file)
        {
            var c = new Closet(file);
            Check("옷장: 사면 남고, 두 번 사도 한 줄", c.Buy("party", 4000, 100) && c.Buy("bow", 3000, 101) && c.Buy("party", 4000, 102) && new Closet(file).Rows.Count == 2);
            Check("옷장: 이름 · 값이 이상하면 사지 않음", !c.Buy("a\"b", 1, 1) && !c.Buy("x", -1, 1) && !c.Buy(null, 1, 1));
            Check("옷장: 화면에 주는 모양", new Closet(file).Json(new Dictionary<string, string> { { "hat", "party" }, { "face", null } }) == "{\"owned\":[[\"party\",4000,100],[\"bow\",3000,101]],\"wear\":{\"hat\":\"party\",\"face\":null}}");
            File.WriteAllText(file, File.ReadAllText(file).Replace("\"p\":4000", "\"p\":4"));
            c = new Closet(file);
            Check("옷장: 값을 고치면 드러나고 더 살 수 없음", c.Broken && c.Rows.Count == 0 && !c.Buy("crown", 1, 1));
        }

        static void UpdateTests(string dir)
        {
            Check("버전 읽기", Updater.ParseVersion("v1.2.3") == new Version(1, 2, 3) && Updater.ParseVersion("0.3") == new Version(0, 3, 0) && Updater.ParseVersion("x") == null);
            Check("버전 비교", Updater.ParseVersion("v0.10.0") > Updater.ParseVersion("v0.9.9"));
            Check("지금 버전", Updater.Current > new Version(0, 0, 0));

            const string json = "{\"tag_name\":\"v1.4.0\",\"body\":\"## 바뀐 점\\r\\n- **목표** 창 추가\\r\\n- 링 색 by @someone in https://github.com/x/y/pull/1\\r\\n\\r\\n**Full Changelog**: https://x\","
                + "\"assets\":[{\"name\":\"MiniMini-1.4.0.zip\",\"browser_download_url\":\"https://e/z\"},{\"name\":\"MiniMini-1.4.0.zip.sha256\",\"browser_download_url\":\"https://e/s\"},{\"name\":\"other.txt\",\"browser_download_url\":\"https://e/o\"}]}";
            var r = Updater.ParseRelease(json);
            Check("릴리스 읽기: 버전 · zip · 해시 파일", r != null && r.VersionText == "1.4.0" && r.ZipUrl == "https://e/z" && r.ShaUrl == "https://e/s");
            Check("태그가 버전이 아니면 무시", Updater.ParseRelease("{\"tag_name\":\"nightly\"}") == null);

            // 지금 exe를 그대로 넣은 zip으로 받기 · 검증 경로를 밟습니다.
            string pack = Path.Combine(dir, "pack"), cur = App.CurrentVersion;
            Directory.CreateDirectory(pack);
            File.Copy(Application.ExecutablePath, Path.Combine(pack, "MiniMini.exe"));
            string zip = Path.Combine(dir, "MiniMini-" + cur + ".zip");
            ZipFile.CreateFromDirectory(pack, zip);
            File.WriteAllText(zip + ".sha256", Updater.Sha256(zip) + "  MiniMini-" + cur + ".zip\n");
            File.WriteAllText(zip + ".bad", new string('0', 64));
            Func<string, ReleaseInfo> rel = sha => new ReleaseInfo { Version = Updater.Current, VersionText = cur, ZipName = Path.GetFileName(zip), ZipUrl = new Uri(zip).AbsoluteUri, ShaUrl = sha == null ? null : new Uri(sha).AbsoluteUri };
            string got = null;
            try { got = Updater.Download(rel(zip + ".sha256"), null); } catch (Exception ex) { Console.WriteLine("      " + ex.Message); }
            Check("받기 · 해시 · 버전 검증", got != null && File.Exists(got));
            Throws("해시가 다르면 거절", () => Updater.Download(rel(zip + ".bad"), null), "해시가 맞지 않습니다");
            Throws("해시 파일이 없으면 거절", () => Updater.Download(rel(null), null), ".sha256");
            var wrong = rel(zip + ".sha256");
            wrong.Version = new Version(9, 9, 9);
            Throws("버전이 릴리스와 다르면 거절", () => Updater.Download(wrong, null), "버전이 릴리스와 다릅니다");
        }

        // 가짜 신호표로 Meter를 1초씩 돌립니다. pen(t)는 그 초의 펜 신호(null = 없음, 아니면 down 값), hist(t)는 작업 내역 로그 줄 수.
        static int Drive(Meter m, int seconds, Func<int, bool> front, Func<int, int?> pen, Func<int, int> hist, List<Beat> beats)
        {
            const long start = 28900000L * 60;
            for (int t = 0; t < seconds; t++)
            {
                long ms = t * 1000L;
                var p = pen(t);
                if (p.HasValue) m.Pen(ms, PenKind.Digitizer, p.Value);
                m.History(ms, hist(t));
                var b = m.Second(start + t, ms + 999, front(t));
                if (b != null) beats.Add(b);
            }
            var tail = m.Flush();
            if (tail != null) beats.Add(tail);
            int sum = 0;
            foreach (var b in beats) sum += b.Seconds;
            return sum;
        }

        // 0초에 획 하나를 긋고, 그 뒤 120초 동안 매초 reports(t)건의 와콤 전용 보고만 5ms 간격으로 흘려 넣어 인정된 초를 셉니다.
        static int DriveVendor(Func<int, int> reports)
        {
            const long start = 28900000L * 60;
            var m = new Meter();
            m.Pen(0, PenKind.Digitizer, 1);
            m.Pen(100, PenKind.Digitizer, 0);
            int sum = 0;
            for (int t = 0; t < 120; t++)
            {
                for (int i = 0; i < reports(t); i++) m.Pen(t * 1000L + 200 + i * 4, PenKind.Wacom, -1);
                m.Second(start + t, t * 1000L + 999, true);
                if (m.Counting) sum++;
            }
            return sum;
        }

        static void MeterTests()
        {
            var beats = new List<Beat>();
            // 10초마다 펜을 대고 떼며 그림(로그 없음 → 획이 캔버스 증거)
            Func<int, int?> drawing = t => t % 10 == 0 ? 1 : t % 10 == 1 ? 0 : -1;
            Check("측정: 로그 없이 펜으로 2분 그리면 120초, 획 12번", Drive(new Meter(), 120, t => true, drawing, t => 0, beats) == 120 && beats.Count == 2 && beats[0].Strokes == 6);
            beats.Clear();
            Check("측정: 펜을 대지 않고 떠 있기만 하면 0초", Drive(new Meter(), 120, t => true, t => -1, t => 0, beats) == 0);
            beats.Clear();
            Check("측정: 포토샵이 뒤에 있으면 0초", Drive(new Meter(), 120, t => false, drawing, t => 0, beats) == 0);
            beats.Clear();
            var withLog = new Meter { HistoryActive = true };
            Check("측정: 로그를 쓰면 획만으로는 인정하지 않음", Drive(withLog, 120, t => true, drawing, t => 0, beats) == 0);
            beats.Clear();
            withLog = new Meter { HistoryActive = true };
            Check("측정: 로그 줄이 있으면 인정하고 줄 수를 셈", Drive(withLog, 120, t => true, drawing, t => t % 20 == 2 ? 1 : 0, beats) >= 118 && beats[0].Strokes == 3);
            var m = new Meter();
            m.Pen(1000, PenKind.Digitizer, 1);
            m.Pen(1005, PenKind.Ink, 1);     // 같은 획이 다른 길로도 들어옴
            m.Pen(1300, PenKind.Digitizer, 0);
            m.Pen(1320, PenKind.Ink, 0);
            m.Pen(1340, PenKind.Ink, 1);     // 뗀 직후 늦게 온 같은 획
            m.Pen(1350, PenKind.Ink, 0);
            m.Pen(2000, PenKind.Digitizer, 1);
            var b2 = m.Second(28900000L * 60, 2100, true);
            var t2 = m.Flush();
            Check("측정: 여러 길로 들어온 같은 획은 한 번", t2 != null && t2.Strokes == 2 && b2 == null);
            Check("측정: 펜을 내려놓은 뒤 와콤 상태 보고(2초에 1건)는 손 움직임이 아님", DriveVendor(t => t % 2 == 0 ? 1 : 0) <= 46);
            Check("측정: 와콤 전용 보고가 몰려 오면 손 움직임", DriveVendor(t => 200) >= 119);
            var v = new Meter();
            v.Pen(0, PenKind.Wacom, -1); v.Pen(30, PenKind.Wacom, -1);
            bool two = v.LastPenMs < 0;
            v.Pen(60, PenKind.Wacom, -1);
            Check("측정: 와콤 전용 보고는 이어서 3건째부터", two && v.LastPenMs == 60 && v.LastKind == PenKind.Wacom);
        }

        static void HistoryTests(string file)
        {
            File.WriteAllText(file, "옛 줄\r\n옛 줄\r\n");
            var h = new HistoryLog();
            h.SetPath(file, 0);
            Check("작업 내역 로그: 열 때는 세지 않음", h.Poll(0) == 0 && h.IsOpen);
            File.AppendAllText(file, "브러시 도구\r\n지우개\r\n");
            Check("작업 내역 로그: 새 줄만 셈", h.Poll(1000) == 2);
            File.AppendAllText(file, "올가미\n", Encoding.Unicode);
            Check("작업 내역 로그: UTF-16 줄도 셈", h.Poll(2000) == 1);
            File.WriteAllText(file, "");
            Check("작업 내역 로그: 비우면 처음부터", h.Poll(3000) == 0);
            File.AppendAllText(file, "a\n");
            Check("작업 내역 로그: 비운 뒤 이어 씀", h.Poll(4000) == 1);
            h.Dispose();
            var none = new HistoryLog();
            none.SetPath(file + ".none", 0);
            Check("작업 내역 로그: 파일이 없으면 열지 않음", none.Poll(0) == 0 && !none.IsOpen);
        }

        static void ExternalWriterTests(string file)
        {
            var a = new Ledger(file);
            a.Append(new Beat { Minute = 100, Seconds = 60 });
            var b = new Ledger(file);
            b.AppendGoal(new Goal { From = 500, Daily = 60 });   // 다른 프로세스(--goal)가 이어 씀
            a.Append(new Beat { Minute = 101, Seconds = 30 });   // a는 그사이 쓴 줄을 다시 읽고 잇습니다
            var re = new Ledger(file);
            Check("다른 프로세스가 이어 써도 사슬이 끊기지 않음", re.BrokenAt == -1 && re.Count == 2 && re.Goals.Count == 1 && re.LastMinute == 101);
            int gen = a.Generation;
            b.Append(new Beat { Minute = 102, Seconds = 10 });
            a.Refresh();
            Check("붙은 줄만 이어서 읽음(처음부터 다시 읽지 않음)", a.Generation == gen && a.Count == 3 && a.Goals.Count == 1 && a.LastMinute == 102);
            File.AppendAllText(file, "{\"m\":103,\"s\":");   // 다른 쪽이 아직 쓰는 중인 줄
            a.Refresh();
            Check("덜 쓴 줄은 기다림", a.BrokenAt == -1 && a.Count == 3);
            var lines = File.ReadAllLines(file);
            lines[0] = lines[0].Replace("\"s\":60", "\"s\":59");
            File.WriteAllLines(file, lines);   // 고쳐 쓰면 길이가 줄어 처음부터 다시 확인
            a.Refresh();
            Check("고쳐 쓴 원장은 처음부터 다시 확인", a.Generation == gen + 1 && a.BrokenAt == 0);
        }

        // 127.0.0.1에 직접 HTTP 요청을 보내고 상태 줄과 본문을 돌려받습니다.
        static string Http(int port, string raw, out int status)
        {
            using (var c = new TcpClient("127.0.0.1", port))
            {
                var st = c.GetStream();
                var req = Encoding.UTF8.GetBytes(raw);
                st.Write(req, 0, req.Length);
                var ms = new MemoryStream();
                st.CopyTo(ms);
                string all = Encoding.UTF8.GetString(ms.ToArray());
                int sp = all.IndexOf(' ');
                status = sp > 0 && all.Length >= sp + 4 ? int.Parse(all.Substring(sp + 1, 3)) : 0;
                int body = all.IndexOf("\r\n\r\n");
                return body < 0 ? "" : all.Substring(body + 4);
            }
        }

        static void ServerTests()
        {
            string lastBody = null;
            var srv = new WebServer((method, name, body) =>
            {
                if (name == "state") return ApiReply.Ok("{\"ok\":1}");
                if (name == "parts") return new ApiReply { Parts = new[] { new ArraySegment<byte>(Encoding.ASCII.GetBytes("{\"a\":[")), new ArraySegment<byte>(Encoding.ASCII.GetBytes("xx1,2yy"), 2, 3), new ArraySegment<byte>(Encoding.ASCII.GetBytes("]}")) } };
                if (name == "goal") { lastBody = body; return ApiReply.Ok("{\"saved\":1}"); }
                return null;
            });
            srv.Start(0);
            try
            {
                int p = srv.Port, code;
                string host = "Host: 127.0.0.1:" + p + "\r\n";
                string page = Http(p, "GET /app.html HTTP/1.1\r\n" + host + "\r\n", out code);
                Check("화면 파일을 exe 안에서 내줌", code == 200 && page.Contains("<title>MiniMini</title>"));
                Http(p, "GET / HTTP/1.1\r\n" + host + "\r\n", out code);
                Check("첫 주소는 app.html", code == 200);
                Http(p, "GET /lib/stats.js HTTP/1.1\r\n" + host + "\r\n", out code);
                Check("공용 스크립트도 들어 있음", code == 200);
                Check("조각으로 보내는 응답", Http(p, "GET /api/parts HTTP/1.1\r\n" + host + "\r\n", out code) == "{\"a\":[1,2]}" && code == 200);
                Check("상태 API",Http(p, "GET /api/state HTTP/1.1\r\n" + host + "\r\n", out code) == "{\"ok\":1}" && code == 200);
                Http(p, "GET /api/state HTTP/1.1\r\nHost: evil.example:" + p + "\r\n\r\n", out code);
                Check("다른 이름으로 들어온 요청은 거절(DNS 리바인딩)", code == 403);
                const string json = "{\"daily\":90}";
                Http(p, "POST /api/goal HTTP/1.1\r\n" + host + "Content-Type: application/json\r\nContent-Length: " + json.Length + "\r\n\r\n" + json, out code);
                Check("표시 머리글 없는 쓰기는 거절", code == 403 && lastBody == null);
                Http(p, "POST /api/goal HTTP/1.1\r\n" + host + "X-MiniMini: 1\r\nOrigin: https://evil.example\r\nContent-Length: " + json.Length + "\r\n\r\n" + json, out code);
                Check("다른 사이트에서 온 쓰기는 거절", code == 403 && lastBody == null);
                Check("같은 곳에서 온 쓰기는 받음", Http(p, "POST /api/goal HTTP/1.1\r\n" + host + "X-MiniMini: 1\r\nOrigin: http://127.0.0.1:" + p + "\r\nContent-Length: " + json.Length + "\r\n\r\n" + json, out code) == "{\"saved\":1}" && lastBody == json);
                Http(p, "GET /../src/App.cs HTTP/1.1\r\n" + host + "\r\n", out code);
                Check("상위 경로는 내주지 않음", code == 404);
                Http(p, "GET /api/nothing HTTP/1.1\r\n" + host + "\r\n", out code);
                Check("모르는 API는 404", code == 404);
                var png = Http(p, "GET /icon.png HTTP/1.1\r\n" + host + "\r\n", out code);
                Check("아이콘 그림", code == 200 && png.Length > 500);
            }
            finally { srv.Dispose(); }
        }

        static void IconTests(string dir)
        {
            using (var b = Icons.Draw(64))
            {
                var mid = b.GetPixel(32, 32);
                var ring = b.GetPixel(32 + (int)(4.6 * 4 * Math.Cos(Math.PI / 2)), 32 + (int)(4.6 * 4 * Math.Sin(Math.PI / 2)));   // 링 아래쪽
                Check("아이콘: 가운데는 어두운 판, 링은 밝은 색", mid.A == 255 && mid.GetBrightness() < 0.2f && ring.GetBrightness() > 0.4f);
            }
            Check("링 색은 여섯 색이 이어짐", Icons.ColorAt(0).ToArgb() == Icons.ColorAt(1).ToArgb() && Icons.ColorAt(0).ToArgb() != Icons.ColorAt(0.5).ToArgb());
            string ico = Path.Combine(dir, "t.ico");
            Icons.WriteIco(ico);
            var bytes = File.ReadAllBytes(ico);
            Check("ico: 크기 " + Icons.IcoSizes.Length + "개, 첫 그림은 PNG", bytes[2] == 1 && bytes[4] == Icons.IcoSizes.Length && bytes[6 + 16 * Icons.IcoSizes.Length] == 0x89);

            // 아이폰에서 보기: 읽기 열쇠는 서버(web/api/_key.js) · 파이썬 base32와 같은 값
            Check("읽기 열쇠: 서버와 같은 계산", Share.ReadKey("minimini-test-key-0123456789abcdefghijklmn") == "hnkrmdbgv2vnzjoy4734w75mb5zn7cfs" && Share.ReadKey("Zk3_-xY") == "qs4yvfnmepndbzssvzijczda2mq5uqmg");
            string k1 = Share.NewKey(), k2 = Share.NewKey();
            Check("쓰기 열쇠: 43글자, 매번 다름, 링크엔 읽기 열쇠만", k1.Length == 43 && k1 != k2 && !Share.Link("https://x", k1).Contains(k1) && Share.Link("https://x", k1) == "https://x/?k=" + Share.ReadKey(k1));
            var gz = Share.Gzip(new ArraySegment<byte>(Encoding.ASCII.GetBytes("{\"v\":1,")), new ArraySegment<byte>(Encoding.ASCII.GetBytes("\"beats\":[]}")));
            using (var g = new System.IO.Compression.GZipStream(new MemoryStream(gz), System.IO.Compression.CompressionMode.Decompress))
            using (var sr = new StreamReader(g)) Check("묶음: 조각을 이어 gzip", gz[0] == 0x1f && gz[1] == 0x8b && sr.ReadToEnd() == "{\"v\":1,\"beats\":[]}");
        }
    }
}
