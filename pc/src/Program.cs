using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]
[assembly: System.Reflection.AssemblyTitle("MiniMini")]
[assembly: System.Reflection.AssemblyDescription("MiniMini — 순수 그림 시간 기록")]
[assembly: System.Reflection.AssemblyProduct("MiniMini")]
// 버전을 올릴 때는 아래 두 줄을 함께 바꿉니다. 릴리스 태그(vX.Y.Z)와 zip 이름은 InformationalVersion을 따릅니다.
[assembly: System.Reflection.AssemblyFileVersion("0.3.3.0")]
[assembly: System.Reflection.AssemblyInformationalVersion("0.3.3")]
[assembly: System.Reflection.AssemblyVersion("0.0.0.0")]

namespace MiniMini
{
    sealed class Options
    {
        public bool SelfTest, CheckUpdate, Exit, Yes, Version, OpenGoals, Open, Demo;
        public string TestUpdateZip, WriteIcon;
        public int ExitAfter, AfterUpdatePid, PenTest;
        public List<string> Goal;

        public static Options Parse(string[] args)
        {
            var o = new Options();
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i].ToLowerInvariant(), next = i + 1 < args.Length ? args[i + 1] : null;
                if (a == "--selftest") o.SelfTest = true;
                else if (a == "--check-update") o.CheckUpdate = true;
                else if (a == "--exit") o.Exit = true;
                else if (a == "--yes") o.Yes = true;
                else if (a == "--version") o.Version = true;
                else if (a == "--goals" || a == "--settings") o.OpenGoals = true;
                else if (a == "--open") o.Open = true;
                else if (a == "--demo") o.Demo = true;
                else if (a == "--write-icon" && next != null) { o.WriteIcon = next; i++; }
                else if (a == "--exit-after" && next != null) { int.TryParse(next, out o.ExitAfter); i++; }
                else if (a == "--after-update" && next != null) { int.TryParse(next, out o.AfterUpdatePid); i++; }
                else if (a == "--test-update" && next != null) { o.TestUpdateZip = next; i++; }
                else if (a == "--pentest") { o.PenTest = 120; int s; if (next != null && int.TryParse(next, out s)) { o.PenTest = s; i++; } }
                else if (a == "--goal") { o.Goal = new List<string>(); while (i + 1 < args.Length && !args[i + 1].StartsWith("--")) o.Goal.Add(args[++i]); }
            }
            return o;
        }
    }

    static class Program
    {
        public const string HostTitle = "MiniMini.Host";
        const string MutexName = @"Local\MiniMini.Singleton";

        // 한 번에 하나만 실행되게 잡는 잠금입니다. 업데이트할 때는 새 버전이 뜰 수 있게 잠시 놓았다가, 실패하면 다시 잡습니다.
        static Mutex instance;
        static string[] launchArgs = new string[0];

        public static void ReleaseInstance()
        {
            if (instance == null) return;
            try { instance.ReleaseMutex(); } catch { }
            instance.Dispose();
            instance = null;
        }

        public static void ReacquireInstance()
        {
            bool created;
            var m = new Mutex(true, MutexName, out created);
            if (!created) { try { m.WaitOne(5000); } catch (AbandonedMutexException) { } }
            instance = m;
        }

        // 업데이트 후 새 버전을 같은 옵션으로 띄웁니다(업데이트 · 시험용 옵션은 빼고).
        public static string RestartArgs()
        {
            var keep = new List<string>();
            for (int i = 0; i < launchArgs.Length; i++)
            {
                string a = launchArgs[i].ToLowerInvariant();
                if (a == "--after-update" || a == "--test-update") { i++; continue; }
                if (a == "--yes" || a == "--goals" || a == "--settings" || a == "--open") continue;
                keep.Add(launchArgs[i].Contains(" ") ? "\"" + launchArgs[i] + "\"" : launchArgs[i]);
            }
            return string.Join(" ", keep);
        }

        [DllImport("kernel32.dll")] static extern bool AttachConsole(int pid);
        [DllImport("kernel32.dll")] static extern IntPtr GetStdHandle(int which);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern IntPtr CreateFile(string name, uint access, uint share, IntPtr sa, uint disposition, uint flags, IntPtr template);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);

        // 창 프로그램이라 콘솔이 없습니다. 출력을 파일 · 파이프로 넘겼으면 그대로 쓰고, 아니면 부른 콘솔에 붙습니다.
        static void ConsoleOut()
        {
            try
            {
                // 창 프로그램은 표준 출력 핸들이 비어 있고, 이때 Console.IsOutputRedirected가 참으로 나와 콘솔에 붙지 않던 문제가 있었습니다.
                // 그래서 핸들을 직접 보고, 비어 있으면 부른 콘솔에 붙은 뒤 CONOUT$를 열어 씁니다.
                Stream s;
                IntPtr std = GetStdHandle(-11);   // STD_OUTPUT_HANDLE
                if (std != IntPtr.Zero && std != new IntPtr(-1)) s = Console.OpenStandardOutput();
                else
                {
                    if (!AttachConsole(-1)) return;
                    IntPtr h = CreateFile("CONOUT$", 0x40000000 | 0x80000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);   // 읽기·쓰기, 공유, OPEN_EXISTING
                    if (h == new IntPtr(-1)) return;
                    s = new FileStream(new Microsoft.Win32.SafeHandles.SafeFileHandle(h, true), FileAccess.Write);
                }
                Console.SetOut(new StreamWriter(s, new System.Text.UTF8Encoding(false)) { AutoFlush = true });
            }
            catch { }
        }

        [STAThread]
        static int Main(string[] args)
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | (SecurityProtocolType)12288; // TLS 1.2 | 1.3
            launchArgs = args;
            var opt = Options.Parse(args);

            if (opt.SelfTest) { ConsoleOut(); return Tests.Run(); }
            if (opt.PenTest > 0) { ConsoleOut(); return PenTest.Run(opt.PenTest); }
            if (opt.Version) { ConsoleOut(); Console.WriteLine(App.CurrentVersion); return 0; }
            if (opt.CheckUpdate) { ConsoleOut(); return CheckUpdateCli(); }
            if (opt.Goal != null) { ConsoleOut(); return GoalCli(opt.Goal); }
            if (opt.WriteIcon != null) { Icons.WriteIco(opt.WriteIcon); return 0; }
            if (opt.Exit)
            {
                var h = FindWindow(null, HostTitle);
                if (h != IntPtr.Zero) PostMessage(h, App.WM_APP_EXIT, IntPtr.Zero, IntPtr.Zero);
                return 0;
            }

            bool created;
            instance = new Mutex(true, MutexName, out created);
            // 업데이트로 띄워진 경우 이전 버전이 잠금을 막 놓는 중일 수 있어 잠시 기다립니다.
            if (!created && opt.AfterUpdatePid > 0)
            {
                try { created = instance.WaitOne(15000); } catch (AbandonedMutexException) { created = true; }
            }
            if (!created)
            {
                // 이미 켜져 있으면 그쪽에 화면을 열라고 알리고 끝납니다(exe를 다시 눌렀을 때).
                instance.Dispose(); instance = null;
                var h = FindWindow(null, HostTitle);
                AllowSetForegroundWindow(-1);   // 켜져 있는 쪽이 창을 앞으로 가져올 수 있게
                if (h != IntPtr.Zero) PostMessage(h, App.WM_APP_OPEN, (IntPtr)(opt.OpenGoals ? 1 : 0), IntPtr.Zero);
                return 0;
            }
            try
            {
                Autostart.Repair();
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.ThreadException += (s, e) => Log.Write("UI 예외: " + e.Exception);
                AppDomain.CurrentDomain.UnhandledException += (s, e) => Log.Write("처리되지 않은 예외: " + e.ExceptionObject);
                Application.Run(new App(opt));
            }
            finally { ReleaseInstance(); }
            return 0;
        }

        static int CheckUpdateCli()
        {
            Console.WriteLine("지금: " + App.CurrentVersion);
            Console.WriteLine("저장소: " + Updater.Repo);
            try
            {
                var r = Updater.Latest();
                if (r == null) { Console.WriteLine("최신 릴리스: 없음"); return 0; }
                Console.WriteLine("최신 릴리스: " + r.VersionText + (r.Version > Updater.Current ? " (새 버전)" : ""));
                Console.WriteLine("  " + r.ZipName + ": " + (r.ZipUrl ?? "없음"));
                Console.WriteLine("  " + r.ZipName + ".sha256: " + (r.ShaUrl ?? "없음"));
                Console.WriteLine("이 폴더에 쓰기: " + (Updater.CanWrite() ? "가능" : "불가"));
                return 0;
            }
            catch (Exception ex) { Console.WriteLine("확인 실패: " + ex.Message); return 1; }
        }

        // --goal daily=90 weekly=4 monthly=auto yearly=300 : 다음 날부터 적용되는 목표를 원장에 남깁니다.
        static int GoalCli(List<string> parts)
        {
            var ledger = new Ledger(Paths.Ledger);
            long now = Clock.ToMinute(DateTime.UtcNow);
            var cur = ledger.Upcoming(now);
            var g = new Goal { Daily = cur.Daily, Weekly = cur.Weekly, Monthly = cur.Monthly, Yearly = cur.Yearly };
            foreach (var p in parts)
            {
                var kv = p.Split('=');
                if (kv.Length != 2) { Console.WriteLine("모르는 값: " + p); return 2; }
                int v = kv[1] == "auto" ? 0 : int.Parse(kv[1]);
                switch (kv[0])
                {
                    case "daily": g.Daily = v; break;
                    case "weekly": g.Weekly = v; break;
                    case "monthly": g.Monthly = v; break;
                    case "yearly": g.Yearly = v; break;
                    default: Console.WriteLine("모르는 목표: " + kv[0]); return 2;
                }
            }
            if (parts.Count > 0)
            {
                g.From = Clock.NextDayStartMinute(DateTime.Now);
                if (!Goal.Clamp(g).SameValues(cur)) g = ledger.AppendGoal(g);
            }
            else g = cur;
            Console.WriteLine(string.Format("하루 {0}, 주 {1}일, 달 {2}, 해 {3}", Goal.Minutes(g.Daily), g.Weekly,
                g.Monthly == 0 ? "자동" : g.Monthly + "시간", g.Yearly == 0 ? "자동" : g.Yearly + "시간"));
            return 0;
        }
    }
}
