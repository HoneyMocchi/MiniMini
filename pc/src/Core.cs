using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace MiniMini
{
    // 데이터 폴더입니다. 시험할 때는 MINIMINI_HOME으로 다른 폴더를 씁니다.
    static class Paths
    {
        public static string Dir
        {
            get
            {
                string env = Environment.GetEnvironmentVariable("MINIMINI_HOME");
                string d = string.IsNullOrEmpty(env) ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MiniMini") : env;
                Directory.CreateDirectory(d);
                return d;
            }
        }
        public static string Ledger { get { return Path.Combine(Dir, "ledger.jsonl"); } }
        public static string Closet { get { return Path.Combine(Dir, "closet.jsonl"); } }
        public static string Settings { get { return Path.Combine(Dir, "settings.json"); } }
        public static string LogFile { get { return Path.Combine(Dir, "minimini.log"); } }
    }

    static class Log
    {
        const long MaxBytes = 512 * 1024;   // 넘으면 minimini.old.log로 넘기고 새로 씁니다(오래된 쪽 하나만 남김)
        static readonly object gate = new object();
        public static void Write(string s)
        {
            lock (gate)
            {
                try
                {
                    string f = Paths.LogFile;
                    var info = new FileInfo(f);
                    if (info.Exists && info.Length > MaxBytes)
                    {
                        string old = Path.Combine(info.DirectoryName, "minimini.old.log");
                        if (File.Exists(old)) File.Delete(old);
                        File.Move(f, old);
                    }
                    File.AppendAllText(f, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + s + Environment.NewLine, new UTF8Encoding(false));
                }
                catch { }
            }
        }
    }

    static class Json
    {
        static readonly JavaScriptSerializer js = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
        public static Dictionary<string, object> Parse(string s) { return js.Deserialize<Dictionary<string, object>>(s); }
        public static string Write(object o) { return js.Serialize(o); }
        public static string Str(Dictionary<string, object> d, string k) { object v; return d != null && d.TryGetValue(k, out v) && v != null ? v.ToString() : null; }
        public static T Read<T>(string s) { return js.Deserialize<T>(s); }
    }

    // 업데이트 안내와 측정에 쓰는 설정입니다. 목표는 여기 두지 않고 원장에 남깁니다.
    sealed class Settings
    {
        public string HistoryLog { get; set; }   // 포토샵 작업 내역 로그 파일(없으면 펜 획을 캔버스 증거로)
        public string SkipVersion { get; set; }
        public bool ShareOn { get; set; }          // 아이폰에서 보기
        public string ShareKey { get; set; }       // 쓰기 열쇠(끄면 지우고, 다시 켜면 새 링크)
        public string ShareServer { get; set; }    // 비우면 Share.DefaultServer
        public long RemindAfterUnix { get; set; }
        public long LastCheckUnix { get; set; }
        public string Theme { get; set; }          // 화면 스타일(비우면 dark). Themes 중 하나
        public bool AutostartChosen { get; set; }  // 시작 시 실행을 한 번 정했는지(처음엔 켬, 그 뒤로는 사용자가 고른 대로)
        public bool? AutostartOn { get; set; }  // 이전 버전은 선택값을 저장하지 않았습니다.
        public bool SharingChosen { get; set; }    // 기록 공유를 한 번 정했는지(처음엔 켬, 그 뒤로는 사용자가 고른 대로)
        public Dictionary<string, string> Wear { get; set; }   // 미니밍이 걸친 것(슬롯 → 이름). 산 목록은 closet.jsonl에 따로 있습니다
        public string Nick { get; set; }           // 친구에게 보일 별명(실명 대신). 비어 있으면 처음에 "그림친구 1234"처럼 만듭니다

        public static readonly string[] Themes = { "system", "dark", "navy", "white", "pink", "mint", "peach" };
        [ScriptIgnore] public string ThemeOrDefault { get { return Array.IndexOf(Themes, Theme) >= 0 ? Theme : "dark"; } }

        // 별명 다듬기: 제어 문자와 < >를 빼고, 공백을 하나로 줄이고, 20글자까지. 남는 게 없으면 null(web/api/_summary.js cleanNick과 같은 규칙)
        public static string CleanNick(string s)
        {
            if (s == null) return null;
            var sb = new StringBuilder(s.Length);
            foreach (char c in s) if (c >= 0x20 && c != 0x7f && c != '<' && c != '>') sb.Append(c);
            string t = System.Text.RegularExpressions.Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
            if (t.Length > 20) t = t.Substring(0, 20);
            return t.Length > 0 ? t : null;
        }

        public static string NewNick()
        {
            var b = new byte[2];
            using (var rng = System.Security.Cryptography.RandomNumberGenerator.Create()) rng.GetBytes(b);
            return "그림친구 " + (1000 + (b[0] << 8 | b[1]) % 9000);
        }

        public static Settings Load()
        {
            try { if (File.Exists(Paths.Settings)) return Json.Read<Settings>(File.ReadAllText(Paths.Settings)) ?? new Settings(); }
            catch (Exception ex) { Log.Write("설정을 읽지 못했습니다: " + ex.Message); }
            return new Settings();
        }

        // 임시 파일에 다 쓴 뒤 바꿔 끼웁니다. 쓰는 도중에 꺼져도 settings.json은 이전 내용 그대로 남습니다(공유 열쇠를 잃지 않게).
        public void Save()
        {
            string f = Paths.Settings, tmp = f + ".tmp";
            try
            {
                File.WriteAllText(tmp, Json.Write(this), new UTF8Encoding(false));
                if (File.Exists(f)) File.Replace(tmp, f, null);
                else File.Move(tmp, f);
            }
            catch (Exception ex) { Log.Write("설정을 저장하지 못했습니다: " + ex.Message); try { File.Delete(tmp); } catch { } }
        }
    }

    static class Clock
    {
        public static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        public static long NowUnix { get { return (long)(DateTime.UtcNow - Epoch).TotalSeconds; } }
        public static long ToMinute(DateTime utc) { return (long)Math.Floor((utc - Epoch).TotalMinutes); }

        // 다음 하루가 시작하는(새벽 4시) 순간을 원장의 분으로 돌려줍니다. 새벽 2시라면 아직 어제이므로 오늘 4시입니다.
        public static long NextDayStartMinute(DateTime nowLocal)
        {
            var d = nowLocal.Date.AddHours(Rules.DayStartHour);
            if (nowLocal >= d) d = d.AddDays(1);
            return ToMinute(DateTime.SpecifyKind(d, DateTimeKind.Local).ToUniversalTime());
        }
    }

    // 윈도우를 켤 때 자동 실행합니다(HKCU Run).
    static class Autostart
    {
        const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "MiniMini";

        public static bool Enabled
        {
            get { using (var k = Registry.CurrentUser.OpenSubKey(Key)) return k != null && k.GetValue(Name) != null; }
            set
            {
                using (var k = Registry.CurrentUser.CreateSubKey(Key))
                {
                    if (value) k.SetValue(Name, "\"" + System.Windows.Forms.Application.ExecutablePath + "\"");
                    else k.DeleteValue(Name, false);
                }
            }
        }

        // exe를 옮겼으면 등록된 경로를 고칩니다.
        public static void Repair()
        {
            try { if (Enabled) Enabled = true; } catch { }
        }
    }
}
