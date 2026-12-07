using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MiniMini
{
    // 펜 신호의 출처입니다. 와콤 설정(Windows Ink 켬 · 끔)에 따라 들어오는 길이 달라서 네 길을 모두 봅니다.
    static class PenKind
    {
        public const string Digitizer = "digitizer";   // HID 디지타이저(페이지 0x0D): Windows Ink · 기본 펜 드라이버
        public const string Wacom = "wacom";           // 와콤 전용 HID 보고
        public const string WacomMouse = "wacomMouse"; // 와콤 드라이버가 마우스로 보내는 입력(Wintab 쪽)
        public const string Ink = "ink";               // 펜에서 만들어진 마우스 메시지(Windows 서명이 붙음)
    }

    // 1초마다 받는 신호를 그림 시간으로 바꾸는 판단입니다. 시각은 단조 증가하는 밀리초(nowMs)로만 받아서 시험할 수 있습니다.
    // 펜 = 손이 움직임(입력), 캔버스 = 작업 내역 로그 한 줄(로그를 쓰지 않으면 펜을 대고 그은 획)입니다.
    sealed class Meter
    {
        const int StrokeDebounceMs = 80;   // 같은 획이 여러 길로 들어와도 한 번만 셉니다
        // 와콤 전용 보고는 펜이 멀리 있어도 2초에 1건쯤 상태 보고가 옵니다(인튜어스 프로 실측). 펜을 쓰는 동안은 초당 200건쯤이라
        // 50ms 안쪽 간격으로 3건 넘게 이어질 때만 펜 입력으로 봅니다. 이걸 빼면 펜을 내려놓아도 "손이 움직임"이 끝나지 않습니다.
        const int VendorBurstGapMs = 50, VendorBurstMin = 3;

        readonly Tracker tracker = new Tracker();
        long lastPen = -1, lastStroke = -1, lastUp = -1, lastHistory = -1, lastVendor = -1;
        int vendorBurst;
        int pendingStrokes, pendingLines;
        bool tipDown;

        public bool HistoryActive;           // 작업 내역 로그를 읽고 있으면 캔버스 증거는 로그 줄만 받습니다
        public string LastKind { get; private set; }
        public long LastPenMs { get { return lastPen; } }
        public long LastHistoryMs { get { return lastHistory; } }
        public bool Counting { get; private set; }
        public long LiveMinute { get; private set; }
        public int LiveSeconds { get { return tracker.SecondsThisMinute; } }

        // down: 1 = 펜촉이 닿음, 0 = 뗌, -1 = 모름(움직임만)
        public void Pen(long nowMs, string kind, int down)
        {
            if (kind == PenKind.Wacom)
            {
                vendorBurst = lastVendor >= 0 && nowMs - lastVendor <= VendorBurstGapMs ? vendorBurst + 1 : 1;
                lastVendor = nowMs;
                if (vendorBurst < VendorBurstMin) return;
            }
            lastPen = nowMs;
            LastKind = kind;
            if (down == 1 && !tipDown)
            {
                tipDown = true;
                if (lastUp < 0 || nowMs - lastUp >= StrokeDebounceMs) pendingStrokes++;
                lastStroke = nowMs;
            }
            else if (down == 0 && tipDown) { tipDown = false; lastUp = nowMs; }
        }

        public void History(long nowMs, int lines)
        {
            if (lines <= 0) return;
            lastHistory = nowMs;
            pendingLines += lines;
        }

        static long Age(long now, long at) { return at < 0 ? -1 : now - at; }

        // 1초에 한 번 부릅니다. 분이 넘어가면 끝난 분의 기록을 돌려줍니다.
        public Beat Second(long unixSeconds, long nowMs, bool photoshopFront)
        {
            long penAge = Age(nowMs, lastPen);
            long canvasAge = HistoryActive ? Age(nowMs, lastHistory) : Age(nowMs, lastStroke);
            int events = photoshopFront ? (HistoryActive ? pendingLines : pendingStrokes) : 0;
            pendingLines = pendingStrokes = 0;
            Counting = Rules.Counts(photoshopFront, penAge, canvasAge);
            LiveMinute = unixSeconds / 60;
            return tracker.Tick(unixSeconds, photoshopFront, penAge, canvasAge, events);
        }

        public Beat Flush() { Counting = false; return tracker.Flush(); }
    }

    // 포토샵 작업 내역 로그(텍스트 파일)를 끝에서부터 따라 읽고 새 줄 수만 셉니다. 내용은 보지 않습니다.
    sealed class HistoryLog : IDisposable
    {
        FileStream fs;
        long retryAt;
        readonly byte[] buf = new byte[16 * 1024];

        public string Path { get; private set; }
        public bool IsOpen { get { return fs != null; } }

        public void SetPath(string path, long nowMs)
        {
            if (path == Path) return;
            Close();
            Path = string.IsNullOrWhiteSpace(path) ? null : path;
            retryAt = nowMs;
        }

        void Close() { if (fs != null) { try { fs.Dispose(); } catch { } fs = null; } }
        public void Dispose() { Close(); }

        public int Poll(long nowMs)
        {
            if (Path == null) return 0;
            if (fs == null)
            {
                if (nowMs < retryAt) return 0;
                retryAt = nowMs + 5000;
                try
                {
                    if (!File.Exists(Path)) return 0;
                    fs = new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    fs.Seek(0, SeekOrigin.End);   // 켜기 전에 쌓인 줄은 세지 않습니다
                }
                catch { Close(); }
                return 0;
            }
            try
            {
                if (!File.Exists(Path)) { Close(); return 0; }   // 지워지거나 옮겨지면 다시 엽니다
                long len = fs.Length;
                if (len < fs.Position) fs.Position = len;        // 비워졌으면 그 끝부터
                int lines = 0, n;
                while (fs.Position < len && (n = fs.Read(buf, 0, (int)Math.Min(buf.Length, len - fs.Position))) > 0)
                    for (int i = 0; i < n; i++) if (buf[i] == (byte)'\n') lines++;   // UTF-8 · UTF-16 모두 0x0A로 셉니다
                return lines;
            }
            catch { Close(); return 0; }
        }
    }

    // 맨 앞 창이 포토샵인지 봅니다. 프로세스 이름은 pid마다 한 번만 찾습니다.
    static class Foreground
    {
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        static readonly Dictionary<uint, bool> cache = new Dictionary<uint, bool>();

        public static bool IsPhotoshop()
        {
            uint pid;
            var h = GetForegroundWindow();
            if (h == IntPtr.Zero) return false;
            GetWindowThreadProcessId(h, out pid);
            bool ps;
            if (cache.TryGetValue(pid, out ps)) return ps;
            try { using (var p = Process.GetProcessById((int)pid)) ps = string.Equals(p.ProcessName, "Photoshop", StringComparison.OrdinalIgnoreCase); }
            catch { ps = false; }
            if (cache.Count > 256) cache.Clear();
            cache[pid] = ps;
            return ps;
        }
    }

    // 저수준 마우스 훅은 모든 마우스 입력이 이 훅을 거친 뒤에야 커서로 가므로, 훅이 붙은 스레드가 잠깐이라도 막히면 포토샵의 커서가 끊깁니다.
    // 그래서 훅만 하는 전용 스레드(메시지 루프 하나, 다른 일 없음)에 붙이고, 콜백은 구조체 복사 없이 숫자 하나만 읽습니다.
    sealed class PenHook
    {
        [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr Hwnd; public int Message; public IntPtr W, L; public uint Time; public int X, Y; }
        delegate IntPtr HookProc(int code, IntPtr w, IntPtr l);
        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr mod, uint thread);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern int GetMessage(out MSG m, IntPtr h, uint min, uint max);
        [DllImport("user32.dll")] static extern bool PostThreadMessage(uint tid, int msg, IntPtr w, IntPtr l);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);

        // MSLLHOOKSTRUCT { POINT pt; DWORD mouseData, flags, time; ULONG_PTR dwExtraInfo; } 에서 dwExtraInfo의 자리
        static readonly int ExtraOffset = IntPtr.Size == 8 ? 24 : 20;
        readonly Action<string, int> onPen;
        readonly HookProc proc;
        System.Threading.Thread thread;
        uint tid;
        IntPtr hook;

        public PenHook(Action<string, int> onPen) { this.onPen = onPen; proc = OnHook; }
        public bool Running { get { return thread != null; } }

        public void Start()
        {
            if (thread != null) return;
            var ready = new System.Threading.ManualResetEvent(false);
            thread = new System.Threading.Thread(() =>
            {
                tid = GetCurrentThreadId();
                hook = SetWindowsHookEx(14, proc, GetModuleHandle(null), 0);   // WH_MOUSE_LL
                ready.Set();
                MSG m;
                while (GetMessage(out m, IntPtr.Zero, 0, 0) > 0) { }   // 훅을 부르기 위한 루프일 뿐 창은 없습니다
                if (hook != IntPtr.Zero) UnhookWindowsHookEx(hook);
                hook = IntPtr.Zero;
            }) { IsBackground = true, Name = "MiniMini.PenHook", Priority = System.Threading.ThreadPriority.AboveNormal };
            thread.Start();
            ready.WaitOne(2000);
        }

        public void Stop()
        {
            if (thread == null) return;
            PostThreadMessage(tid, 0x12, IntPtr.Zero, IntPtr.Zero);   // WM_QUIT
            thread.Join(1000);
            thread = null;
        }

        // 펜이나 터치에서 만들어진 마우스 메시지에는 Windows가 서명(0xFF5157xx)을 붙입니다. 0x80 비트가 서 있으면 터치라서 뺍니다.
        IntPtr OnHook(int code, IntPtr w, IntPtr l)
        {
            if (code >= 0)
            {
                long x = Marshal.ReadIntPtr(l, ExtraOffset).ToInt64();
                if ((x & 0xFFFFFF00L) == 0xFF515700L && (x & 0x80) == 0)
                {
                    int msg = w.ToInt32();
                    try { onPen(PenKind.Ink, msg == 0x201 ? 1 : msg == 0x202 ? 0 : -1); } catch { }
                }
            }
            return CallNextHookEx(hook, code, w, l);
        }
    }

    // 펜 입력을 받는 메시지 전용 창입니다. 포토샵이 앞에 있을 때만 듣고(Raw Input 백그라운드 수신 + 훅 전용 스레드의 저수준 마우스 훅), 그 밖에는 모두 내려놓습니다.
    // Raw Input은 비동기라서 이 창이 늦게 처리해도 다른 프로그램의 입력은 기다리지 않습니다.
    sealed class Sensor : NativeWindow, IDisposable
    {
        const int WM_INPUT = 0xFF, WM_INPUT_DEVICE_CHANGE = 0xFE;
        const uint RID_INPUT = 0x10000003, RIDI_PREPARSEDDATA = 0x20000005, RIDI_DEVICENAME = 0x20000007, RIDI_DEVICEINFO = 0x2000000B;
        const uint RIDEV_REMOVE = 0x1, RIDEV_INPUTSINK = 0x100, RIDEV_DEVNOTIFY = 0x2000;
        const int HIDP_OK = 0x00110000;

        [StructLayout(LayoutKind.Sequential)] struct RAWINPUTDEVICELIST { public IntPtr Device; public uint Type; }
        [StructLayout(LayoutKind.Sequential)] struct RAWINPUTDEVICE { public ushort UsagePage, Usage; public uint Flags; public IntPtr Target; }

        [DllImport("user32.dll", SetLastError = true)] static extern uint GetRawInputDeviceList([Out] RAWINPUTDEVICELIST[] list, ref uint count, uint size);
        [DllImport("user32.dll", EntryPoint = "GetRawInputDeviceInfoW", SetLastError = true)] static extern uint GetRawInputDeviceInfo(IntPtr device, uint cmd, IntPtr data, ref uint size);
        [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterRawInputDevices([In] RAWINPUTDEVICE[] devs, uint n, uint size);
        [DllImport("user32.dll")] static extern uint GetRawInputData(IntPtr raw, uint cmd, IntPtr data, ref uint size, uint headerSize);
        [DllImport("hid.dll")] static extern int HidP_GetUsages(int type, ushort page, ushort link, [Out] ushort[] usages, ref uint len, IntPtr preparsed, IntPtr report, uint reportLen);
        [DllImport("hid.dll")] static extern int HidP_GetUsageValue(int type, ushort page, ushort link, ushort usage, out uint value, IntPtr preparsed, IntPtr report, uint reportLen);

        sealed class Dev
        {
            public uint Type;                 // 0 마우스, 1 키보드, 2 HID
            public int Page, Usage;
            public bool Wacom;
            public IntPtr Preparsed;
        }

        static readonly int Hdr = 8 + 2 * IntPtr.Size;
        readonly Dictionary<IntPtr, Dev> devs = new Dictionary<IntPtr, Dev>();
        readonly List<RAWINPUTDEVICE> registered = new List<RAWINPUTDEVICE>();
        readonly ushort[] usages = new ushort[32];
        readonly Action<string, int> onPen;
        readonly PenHook hook;
        IntPtr buf = Marshal.AllocHGlobal(4096);
        int bufSize = 4096;
        bool active, devicesChanged = true;
        int maxPressure;   // 디지타이저 길의 필압(Tip Pressure) 최댓값. 판단에는 쓰지 않고 진단(--pentest)에서 읽습니다.

        // 지난번에 읽은 뒤로 가장 센 필압을 돌려주고 0으로 되돌립니다.
        public int TakeMaxPressure() { return System.Threading.Interlocked.Exchange(ref maxPressure, 0); }

        public Sensor(Action<string, int> onPen)
        {
            this.onPen = onPen;
            hook = new PenHook(onPen);
            CreateHandle(new CreateParams { Parent = new IntPtr(-3) });   // HWND_MESSAGE
        }

        public void SetActive(bool on)
        {
            if (on == active && !(on && devicesChanged)) return;
            if (on)
            {
                Register();
                hook.Start();
            }
            else
            {
                Unregister();
                hook.Stop();
            }
            active = on;
        }

        public void Dispose()
        {
            SetActive(false);
            foreach (var d in devs.Values) if (d.Preparsed != IntPtr.Zero) Marshal.FreeHGlobal(d.Preparsed);
            devs.Clear();
            if (buf != IntPtr.Zero) { Marshal.FreeHGlobal(buf); buf = IntPtr.Zero; }
            DestroyHandle();
        }

        // 디지타이저 페이지 전체, 와콤 장치가 내놓는 컬렉션, 마우스를 등록합니다. 타블렛을 나중에 꽂아도 장치 변경 알림으로 다시 등록합니다.
        void Register()
        {
            devicesChanged = false;
            uint count = 0, size = (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICELIST));
            GetRawInputDeviceList(null, ref count, size);
            var list = new RAWINPUTDEVICELIST[count];
            if (count > 0) GetRawInputDeviceList(list, ref count, size);
            var want = new HashSet<int> { (1 << 16) | 2, (0x0D << 16) | 1, (0x0D << 16) | 2 };
            foreach (var e in list)
            {
                var d = Lookup(e.Device);
                if (d.Type == 2 && (d.Page == 0x0D || d.Wacom) && d.Usage != 0) want.Add((d.Page << 16) | d.Usage);
            }
            Unregister();
            foreach (int key in want)
            {
                var r = new RAWINPUTDEVICE { UsagePage = (ushort)(key >> 16), Usage = (ushort)(key & 0xFFFF), Flags = RIDEV_INPUTSINK | RIDEV_DEVNOTIFY, Target = Handle };
                if (RegisterRawInputDevices(new[] { r }, 1, (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICE)))) registered.Add(r);
            }
        }

        void Unregister()
        {
            foreach (var r in registered)
            {
                var x = new RAWINPUTDEVICE { UsagePage = r.UsagePage, Usage = r.Usage, Flags = RIDEV_REMOVE, Target = IntPtr.Zero };
                RegisterRawInputDevices(new[] { x }, 1, (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICE)));
            }
            registered.Clear();
        }

        Dev Lookup(IntPtr h)
        {
            Dev d;
            if (devs.TryGetValue(h, out d)) return d;
            d = new Dev();
            devs[h] = d;
            if (h == IntPtr.Zero) return d;
            string name = "";
            uint n = 0;
            GetRawInputDeviceInfo(h, RIDI_DEVICENAME, IntPtr.Zero, ref n);
            if (n > 0)
            {
                IntPtr p = Marshal.AllocHGlobal((int)(n + 1) * 2);
                if ((int)GetRawInputDeviceInfo(h, RIDI_DEVICENAME, p, ref n) > 0) name = Marshal.PtrToStringUni(p) ?? "";
                Marshal.FreeHGlobal(p);
            }
            int vendor = 0;
            IntPtr info = Marshal.AllocHGlobal(32);
            Marshal.WriteInt32(info, 0, 32);
            n = 32;
            if ((int)GetRawInputDeviceInfo(h, RIDI_DEVICEINFO, info, ref n) > 0)
            {
                d.Type = (uint)Marshal.ReadInt32(info, 4);
                if (d.Type == 2)
                {
                    vendor = Marshal.ReadInt32(info, 8);
                    d.Page = (ushort)Marshal.ReadInt16(info, 20);
                    d.Usage = (ushort)Marshal.ReadInt16(info, 22);
                }
            }
            Marshal.FreeHGlobal(info);
            string up = name.ToUpperInvariant();
            d.Wacom = vendor == 0x056A || up.Contains("VID_056A") || up.Contains("WACOM") || up.Contains("WACF");
            if (d.Type == 2 && d.Page == 0x0D)
            {
                n = 0;
                GetRawInputDeviceInfo(h, RIDI_PREPARSEDDATA, IntPtr.Zero, ref n);
                if (n > 0)
                {
                    d.Preparsed = Marshal.AllocHGlobal((int)n);
                    if ((int)GetRawInputDeviceInfo(h, RIDI_PREPARSEDDATA, d.Preparsed, ref n) <= 0) { Marshal.FreeHGlobal(d.Preparsed); d.Preparsed = IntPtr.Zero; }
                }
            }
            return d;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_INPUT && active) { try { OnInput(m.LParam); } catch { } }
            else if (m.Msg == WM_INPUT_DEVICE_CHANGE)
            {
                // RIDEV_DEVNOTIFY로 등록하면 이미 꽂혀 있는 장치마다 "도착" 알림이 옵니다. 여기서 바로 다시 등록하면
                // 그 등록이 또 도착 알림을 불러 끝없이 돌고(타이머가 멈춰 측정이 서 버림), 그래서 처음 보는 장치일 때만
                // 표시해 두고 다음 SetActive(true)에서 다시 등록합니다.
                int what = m.WParam.ToInt32();
                if (what == 1 && !devs.ContainsKey(m.LParam)) { Lookup(m.LParam); devicesChanged = true; }
                else if (what == 2)   // 뺀 장치(핸들은 다시 쓰일 수 있음)
                {
                    Dev d;
                    if (devs.TryGetValue(m.LParam, out d) && d.Preparsed != IntPtr.Zero) Marshal.FreeHGlobal(d.Preparsed);
                    devs.Remove(m.LParam);
                }
            }
            base.WndProc(ref m);
        }

        void OnInput(IntPtr hRaw)
        {
            uint size = 0;
            GetRawInputData(hRaw, RID_INPUT, IntPtr.Zero, ref size, (uint)Hdr);
            if (size == 0) return;
            if (size > bufSize) { Marshal.FreeHGlobal(buf); bufSize = (int)size * 2; buf = Marshal.AllocHGlobal(bufSize); }
            if (GetRawInputData(hRaw, RID_INPUT, buf, ref size, (uint)Hdr) != size) return;
            int type = Marshal.ReadInt32(buf, 0);
            var d = Lookup(Marshal.ReadIntPtr(buf, 8));
            if (type == 0)
            {
                if (!d.Wacom) return;   // 보통 마우스는 세지 않습니다
                int flags = (ushort)Marshal.ReadInt16(buf, Hdr + 4);
                onPen(PenKind.WacomMouse, (flags & 0x1) != 0 ? 1 : (flags & 0x2) != 0 ? 0 : -1);
            }
            else if (type == 2)
            {
                int sizeHid = Marshal.ReadInt32(buf, Hdr), count = Marshal.ReadInt32(buf, Hdr + 4);
                for (int i = 0; i < count; i++) OnReport(d, IntPtr.Add(buf, Hdr + 8 + i * sizeHid), sizeHid);
            }
        }

        void OnReport(Dev d, IntPtr rep, int len)
        {
            if (d.Page != 0x0D) { if (d.Wacom) onPen(PenKind.Wacom, -1); return; }
            int down = -1;
            if (d.Preparsed != IntPtr.Zero)
            {
                uint n = (uint)usages.Length;
                if (HidP_GetUsages(0, 0x0D, 0, usages, ref n, d.Preparsed, rep, (uint)len) == HIDP_OK)
                {
                    down = 0;
                    for (int i = 0; i < n; i++) if (usages[i] == 0x42 || usages[i] == 0x45) down = 1;   // 펜촉, 지우개
                    uint p;
                    if (HidP_GetUsageValue(0, 0x0D, 0, 0x30, out p, d.Preparsed, rep, (uint)len) == HIDP_OK && (int)p > maxPressure) maxPressure = (int)p;
                }
            }
            onPen(PenKind.Digitizer, down);
        }
    }
}
