using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace MiniMini.Probe
{
    // 이 PC에서 와콤 펜 입력과 포토샵 작업 내역 로그가 어떤 경로로 들어오는지 확인하는 진단 도구입니다.
    // 좌표나 키 내용은 남기지 않고 건수만 셉니다.
    static class N
    {
        public const int WM_INPUT = 0xFF;
        public const uint RID_INPUT = 0x10000003, RIDI_PREPARSEDDATA = 0x20000005, RIDI_DEVICENAME = 0x20000007, RIDI_DEVICEINFO = 0x2000000B;
        public const uint RIDEV_INPUTSINK = 0x100;
        public const int HIDP_OK = 0x00110000;

        [StructLayout(LayoutKind.Sequential)] public struct RAWINPUTDEVICELIST { public IntPtr Device; public uint Type; }
        [StructLayout(LayoutKind.Sequential)] public struct RAWINPUTDEVICE { public ushort UsagePage, Usage; public uint Flags; public IntPtr Target; }
        [StructLayout(LayoutKind.Sequential)] public struct LASTINPUTINFO { public uint cbSize, dwTime; }
        [StructLayout(LayoutKind.Sequential)] public struct MSLLHOOKSTRUCT { public int X, Y; public uint MouseData, Flags, Time; public UIntPtr Extra; }
        public delegate IntPtr HookProc(int code, IntPtr w, IntPtr l);

        [DllImport("user32.dll", SetLastError = true)] public static extern uint GetRawInputDeviceList([Out] RAWINPUTDEVICELIST[] list, ref uint count, uint size);
        [DllImport("user32.dll", EntryPoint = "GetRawInputDeviceInfoW", SetLastError = true)] public static extern uint GetRawInputDeviceInfo(IntPtr device, uint cmd, IntPtr data, ref uint size);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterRawInputDevices([In] RAWINPUTDEVICE[] devs, uint n, uint size);
        [DllImport("user32.dll")] public static extern uint GetRawInputData(IntPtr raw, uint cmd, IntPtr data, ref uint size, uint headerSize);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] public static extern bool GetLastInputInfo(ref LASTINPUTINFO i);
        [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr mod, uint thread);
        [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(IntPtr h);
        [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr GetModuleHandle(string name);
        [DllImport("hid.dll")] public static extern int HidP_GetUsages(int type, ushort page, ushort link, [Out] ushort[] usages, ref uint len, IntPtr preparsed, IntPtr report, uint reportLen);
        [DllImport("hid.dll")] public static extern int HidP_GetUsageValue(int type, ushort page, ushort link, ushort usage, out uint value, IntPtr preparsed, IntPtr report, uint reportLen);
    }

    sealed class Dev
    {
        public string Name = "(합성 입력)";
        public uint Type;                 // 0 마우스, 1 키보드, 2 HID
        public int Vendor, Product, Page, Usage;
        public bool Wacom;
        public IntPtr Preparsed;
        public long Reports, Parsed, MouseEvents;
        public bool Tip;
        public uint MaxPressure;
        public string Sample;
        public string Label { get { return Type == 2 ? string.Format("HID {0:X4}:{1:X4} 페이지 {2:X4} 용도 {3:X2}", Vendor, Product, Page, Usage) : Type == 0 ? "마우스" : "키보드"; } }
    }

    sealed class Sink : NativeWindow
    {
        public Sink() { CreateHandle(new CreateParams { Parent = new IntPtr(-3) }); }   // 메시지 전용 창
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == N.WM_INPUT) Probe.OnInput(m.LParam);
            base.WndProc(ref m);
        }
    }

    static class Probe
    {
        static readonly Dictionary<IntPtr, Dev> devs = new Dictionary<IntPtr, Dev>();
        static readonly Stopwatch clock = Stopwatch.StartNew();
        static readonly ushort[] usages = new ushort[32];
        static readonly List<long> histDelays = new List<long>();
        static readonly int Hdr = 8 + 2 * IntPtr.Size;
        static IntPtr buf = Marshal.AllocHGlobal(8192);
        static int bufSize = 8192;
        static StreamWriter log;
        static N.HookProc hookProc;
        static IntPtr hook;
        static FileStream hist;
        static long lastUpMs = -1;
        static bool tipNow;
        // 1초 구간 값과 전체 합계입니다. 순서: 디지타이저, 와콤 전용, 와콤 마우스, 펜 서명 마우스, 기타 마우스, 히스토리 줄
        static readonly long[] sec = new long[6], total = new long[6];
        static long tipDowns, parsedTotal;
        static uint secPressure, maxPressure;

        static void Out(string s) { Console.WriteLine(s); if (log != null) log.WriteLine(s); }

        [STAThread]
        static int Main(string[] args)
        {
            int seconds = 60; string histPath = null;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--seconds" && i + 1 < args.Length) seconds = int.Parse(args[++i]);
                else if (args[i] == "--histlog" && i + 1 < args.Length) histPath = args[++i];
            }
            try { Console.OutputEncoding = Encoding.UTF8; } catch { }
            string dir = Path.GetDirectoryName(typeof(Probe).Assembly.Location);
            log = new StreamWriter(Path.Combine(dir, "probe.log"), false, new UTF8Encoding(true)) { AutoFlush = true };

            var sink = new Sink();
            Enumerate();
            Register(sink.Handle);
            hookProc = OnMouseHook;
            hook = N.SetWindowsHookEx(14, hookProc, N.GetModuleHandle(null), 0);   // WH_MOUSE_LL
            if (hook == IntPtr.Zero) Out("마우스 훅 실패: " + Marshal.GetLastWin32Error());

            if (histPath != null)
            {
                try { hist = new FileStream(histPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); hist.Seek(0, SeekOrigin.End); Out("작업 내역 로그: " + histPath); }
                catch (Exception e) { Out("작업 내역 로그를 열지 못했습니다: " + e.Message); }
            }
            Out(string.Format("{0}초 동안 봅니다. 포토샵에서 평소처럼 그려 주십시오.", seconds));

            var fast = new Timer { Interval = 100 };
            fast.Tick += delegate { PollHistory(); };
            fast.Start();
            int elapsed = 0;
            var tick = new Timer { Interval = 1000 };
            tick.Tick += delegate { PrintSecond(); if (++elapsed >= seconds) Application.ExitThread(); };
            tick.Start();
            Application.Run();

            if (hook != IntPtr.Zero) N.UnhookWindowsHookEx(hook);
            Summary();
            log.Dispose();
            return 0;
        }

        static void Enumerate()
        {
            uint count = 0, size = (uint)Marshal.SizeOf(typeof(N.RAWINPUTDEVICELIST));
            N.GetRawInputDeviceList(null, ref count, size);
            var list = new N.RAWINPUTDEVICELIST[count];
            N.GetRawInputDeviceList(list, ref count, size);
            Out("== 입력 장치 ==");
            foreach (var e in list)
            {
                var d = Lookup(e.Device);
                if (d.Type == 1) continue;
                Out(string.Format("  {0}{1} | {2}", d.Wacom ? "[와콤] " : "", d.Label, d.Name));
            }
        }

        static Dev Lookup(IntPtr h)
        {
            Dev d;
            if (devs.TryGetValue(h, out d)) return d;
            d = new Dev();
            devs[h] = d;
            if (h == IntPtr.Zero) return d;
            uint n = 0;
            N.GetRawInputDeviceInfo(h, N.RIDI_DEVICENAME, IntPtr.Zero, ref n);
            if (n > 0)
            {
                IntPtr p = Marshal.AllocHGlobal((int)(n + 1) * 2);
                if ((int)N.GetRawInputDeviceInfo(h, N.RIDI_DEVICENAME, p, ref n) > 0) d.Name = Marshal.PtrToStringUni(p);
                Marshal.FreeHGlobal(p);
            }
            IntPtr info = Marshal.AllocHGlobal(32);
            Marshal.WriteInt32(info, 0, 32);
            n = 32;
            if ((int)N.GetRawInputDeviceInfo(h, N.RIDI_DEVICEINFO, info, ref n) > 0)
            {
                d.Type = (uint)Marshal.ReadInt32(info, 4);
                if (d.Type == 2)
                {
                    d.Vendor = Marshal.ReadInt32(info, 8); d.Product = Marshal.ReadInt32(info, 12);
                    d.Page = (ushort)Marshal.ReadInt16(info, 20); d.Usage = (ushort)Marshal.ReadInt16(info, 22);
                }
            }
            Marshal.FreeHGlobal(info);
            string up = d.Name.ToUpperInvariant();
            d.Wacom = d.Vendor == 0x056A || up.Contains("VID_056A") || up.Contains("WACOM") || up.Contains("WACF");
            if (d.Type == 2)
            {
                n = 0;
                N.GetRawInputDeviceInfo(h, N.RIDI_PREPARSEDDATA, IntPtr.Zero, ref n);
                if (n > 0)
                {
                    d.Preparsed = Marshal.AllocHGlobal((int)n);
                    if ((int)N.GetRawInputDeviceInfo(h, N.RIDI_PREPARSEDDATA, d.Preparsed, ref n) <= 0) { Marshal.FreeHGlobal(d.Preparsed); d.Preparsed = IntPtr.Zero; }
                }
            }
            return d;
        }

        // 디지타이저 페이지와 와콤 장치가 내놓는 모든 최상위 컬렉션, 그리고 마우스를 백그라운드 수신으로 등록합니다.
        static void Register(IntPtr hwnd)
        {
            var seen = new HashSet<int> { (1 << 16) | 2 };
            foreach (var d in devs.Values)
                if (d.Type == 2 && (d.Page == 0x0D || d.Wacom) && d.Usage != 0) seen.Add((d.Page << 16) | d.Usage);
            foreach (int key in new[] { (0x0D << 16) | 1, (0x0D << 16) | 2 }) seen.Add(key);
            Out("== 등록 ==");
            foreach (int key in seen)
            {
                var r = new[] { new N.RAWINPUTDEVICE { UsagePage = (ushort)(key >> 16), Usage = (ushort)(key & 0xFFFF), Flags = N.RIDEV_INPUTSINK, Target = hwnd } };
                bool ok = N.RegisterRawInputDevices(r, 1, (uint)Marshal.SizeOf(typeof(N.RAWINPUTDEVICE)));
                Out(string.Format("  페이지 {0:X4} 용도 {1:X2}: {2}", (key >> 16) & 0xFFFF, key & 0xFFFF, ok ? "됨" : "실패 " + Marshal.GetLastWin32Error()));
            }
        }

        public static void OnInput(IntPtr hRaw)
        {
            uint size = 0;
            N.GetRawInputData(hRaw, N.RID_INPUT, IntPtr.Zero, ref size, (uint)Hdr);
            if (size == 0) return;
            if (size > bufSize) { Marshal.FreeHGlobal(buf); bufSize = (int)size * 2; buf = Marshal.AllocHGlobal(bufSize); }
            if (N.GetRawInputData(hRaw, N.RID_INPUT, buf, ref size, (uint)Hdr) != size) return;
            int type = Marshal.ReadInt32(buf, 0);
            var d = Lookup(Marshal.ReadIntPtr(buf, 8));
            if (type == 0)
            {
                d.MouseEvents++;
                int flags = (ushort)Marshal.ReadInt16(buf, Hdr + 4);
                if ((flags & 0x0002) != 0) lastUpMs = clock.ElapsedMilliseconds;   // 왼쪽 버튼 뗌
                Add(d.Wacom ? 2 : 4);
            }
            else if (type == 2)
            {
                int sizeHid = Marshal.ReadInt32(buf, Hdr), count = Marshal.ReadInt32(buf, Hdr + 4);
                for (int i = 0; i < count; i++) OnReport(d, IntPtr.Add(buf, Hdr + 8 + i * sizeHid), sizeHid);
            }
        }

        static void OnReport(Dev d, IntPtr rep, int len)
        {
            d.Reports++;
            if (d.Sample == null)
            {
                var sb = new StringBuilder();
                for (int i = 0; i < Math.Min(len, 16); i++) sb.Append(Marshal.ReadByte(rep, i).ToString("X2")).Append(' ');
                d.Sample = len + "바이트: " + sb;
            }
            bool parsed = false, tip = false;
            if (d.Preparsed != IntPtr.Zero)
            {
                uint n = (uint)usages.Length;
                if (N.HidP_GetUsages(0, 0x0D, 0, usages, ref n, d.Preparsed, rep, (uint)len) == N.HIDP_OK)
                {
                    parsed = true;
                    for (int i = 0; i < n; i++) if (usages[i] == 0x42 || usages[i] == 0x45) tip = true;   // 펜촉, 지우개
                    uint p;
                    if (N.HidP_GetUsageValue(0, 0x0D, 0, 0x30, out p, d.Preparsed, rep, (uint)len) == N.HIDP_OK)
                    {
                        if (p > d.MaxPressure) d.MaxPressure = p;
                        if (p > secPressure) secPressure = p;
                        if (p > maxPressure) maxPressure = p;
                    }
                }
            }
            if (parsed)
            {
                d.Parsed++; parsedTotal++;
                if (tip && !d.Tip) tipDowns++;
                if (!tip && d.Tip) lastUpMs = clock.ElapsedMilliseconds;
                d.Tip = tip; tipNow = tip;
            }
            Add(d.Page == 0x0D ? 0 : 1);
        }

        static void Add(int i) { sec[i]++; total[i]++; }

        // 펜이나 터치에서 만들어진 마우스 메시지에는 Windows가 서명(0xFF5157xx)을 붙입니다.
        static IntPtr OnMouseHook(int code, IntPtr w, IntPtr l)
        {
            if (code >= 0)
            {
                var m = (N.MSLLHOOKSTRUCT)Marshal.PtrToStructure(l, typeof(N.MSLLHOOKSTRUCT));
                ulong x = m.Extra.ToUInt64();
                if ((x & 0xFFFFFF00) == 0xFF515700 && (x & 0x80) == 0) Add(3);
            }
            return N.CallNextHookEx(hook, code, w, l);
        }

        static void PollHistory()
        {
            if (hist == null) return;
            long more = hist.Length - hist.Position;
            if (more <= 0) return;
            var bytes = new byte[more];
            int got = hist.Read(bytes, 0, bytes.Length);
            long now = clock.ElapsedMilliseconds;
            string text;
            try { text = new UTF8Encoding(false, true).GetString(bytes, 0, got); }
            catch { text = (got > 1 && bytes[1] == 0 ? Encoding.Unicode : Encoding.Default).GetString(bytes, 0, got); }
            foreach (string line in text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                Add(5);
                if (log != null) log.WriteLine(string.Format("    [히스토리 {0:0.0}s] {1}", now / 1000.0, line.Trim()));
            }
            if (lastUpMs >= 0 && now - lastUpMs < 10000) histDelays.Add(now - lastUpMs);
        }

        static string Foreground()
        {
            try
            {
                uint pid;
                N.GetWindowThreadProcessId(N.GetForegroundWindow(), out pid);
                return Process.GetProcessById((int)pid).ProcessName;
            }
            catch { return "?"; }
        }

        static void PrintSecond()
        {
            var li = new N.LASTINPUTINFO { cbSize = 8 };
            N.GetLastInputInfo(ref li);
            double idle = unchecked(Environment.TickCount - (int)li.dwTime) / 1000.0;
            Out(string.Format("{0:HH:mm:ss} 앞창={1,-12} 무입력={2,4:0.0}s | 디지타이저 {3,4} 펜촉={4} 압력={5,5} | 와콤전용 {6,4} | 와콤마우스 {7,4} | 펜서명 {8,4} | 기타마우스 {9,4} | 히스토리 +{10}",
                DateTime.Now, Foreground(), idle, sec[0], tipNow ? 1 : 0, secPressure, sec[1], sec[2], sec[3], sec[4], sec[5]));
            Array.Clear(sec, 0, sec.Length);
            secPressure = 0;
        }

        static void Summary()
        {
            Out("== 장치별 ==");
            foreach (var d in devs.Values)
            {
                if (d.Reports == 0 && d.MouseEvents == 0) continue;
                Out(string.Format("  {0}{1}: 보고 {2}건(판독 {3}건, 최대 압력 {4}), 마우스 {5}건 | {6}", d.Wacom ? "[와콤] " : "", d.Label, d.Reports, d.Parsed, d.MaxPressure, d.MouseEvents, d.Name));
                if (d.Sample != null) Out("      예: " + d.Sample);
            }
            Out("== 합계 ==");
            Out(string.Format("  디지타이저 보고 {0}건 (판독 {1}건, 펜촉 닿음 {2}번, 최대 압력 {3})", total[0], parsedTotal, tipDowns, maxPressure));
            Out(string.Format("  와콤 전용 보고 {0}건 / 와콤 마우스 {1}건 / 펜 서명 마우스 {2}건 / 기타 마우스 {3}건", total[1], total[2], total[3], total[4]));
            if (hist != null)
            {
                histDelays.Sort();
                string delay = histDelays.Count == 0 ? "잴 수 없음" : string.Format("중앙 {0}ms, 최대 {1}ms", histDelays[histDelays.Count / 2], histDelays[histDelays.Count - 1]);
                Out(string.Format("  작업 내역 로그 {0}줄, 펜을 뗀 뒤 기록까지 {1}", total[5], delay));
            }
        }
    }
}
