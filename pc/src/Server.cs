using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace MiniMini
{
    sealed class ApiReply
    {
        public int Status = 200;
        public string Json = "{}";
        public ArraySegment<byte>[] Parts;   // 큰 응답은 이미 만들어 둔 바이트 조각을 복사 없이 이어서 보냅니다(Json 대신)
        public static ApiReply Ok(string json) { return new ApiReply { Json = json }; }
        public static ApiReply Fail(int status, string message) { return new ApiReply { Status = status, Json = MiniMini.Json.Write(new Dictionary<string, object> { { "error", message } }) }; }
    }

    // 기록 · 통계 · 업적 · 설정 화면(web/app.html)을 이 PC 안에서만 보여 주는 작은 HTTP 서버입니다.
    // 127.0.0.1에만 열고, Host 머리글로 다른 이름을 거쳐 들어오는 요청(DNS 리바인딩)을 막고,
    // 쓰는 요청(POST)은 X-MiniMini 머리글을 요구해서 다른 웹 페이지가 몰래 보내지 못하게 합니다(사용자 정의 머리글은 사전 확인을 거쳐야 하고, 여기서는 허락하지 않습니다).
    sealed class WebServer : IDisposable
    {
        public const int DefaultPort = 47215;
        const int MaxHeader = 16 * 1024, MaxBody = 64 * 1024;

        readonly Func<string, string, string, ApiReply> api;   // (메서드, 경로, 본문)
        TcpListener listener;
        Thread thread;
        volatile bool stopping;

        public int Port { get; private set; }
        public string Url { get { return "http://127.0.0.1:" + Port + "/"; } }

        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool SetHandleInformation(IntPtr h, int mask, int flags);

        public WebServer(Func<string, string, string, ApiReply> api) { this.api = api; }

        // 정한 포트가 막 놓이는 중일 수 있어(업데이트 직후) 잠시 다시 해 보고, 끝내 안 되면 빈 포트를 받습니다.
        public void Start(int preferred, int retryMs = 1500)
        {
            var until = DateTime.UtcNow.AddMilliseconds(retryMs);
            while (true)
            {
                try { listener = new TcpListener(IPAddress.Loopback, preferred); listener.Start(); break; }
                catch (SocketException)
                {
                    if (preferred == 0) throw;
                    if (DateTime.UtcNow > until) { listener = new TcpListener(IPAddress.Loopback, 0); listener.Start(); break; }
                    Thread.Sleep(150);
                }
            }
            // 듣는 소켓이 자식 프로세스(Edge 창 · 업데이트로 띄운 새 버전)에 상속되면 그 프로세스가 포트를 붙잡습니다.
            SetHandleInformation(listener.Server.Handle, 1, 0);   // HANDLE_FLAG_INHERIT 끔
            Port = ((IPEndPoint)listener.LocalEndpoint).Port;
            thread = new Thread(Loop) { IsBackground = true, Name = "MiniMini.Web" };
            thread.Start();
        }

        public void Dispose()
        {
            stopping = true;
            try { if (listener != null) listener.Stop(); } catch { }
            listener = null;
        }

        void Loop()
        {
            var l = listener;
            while (!stopping)
            {
                TcpClient c;
                try { c = l.AcceptTcpClient(); }
                catch { if (stopping) return; continue; }
                ThreadPool.QueueUserWorkItem(_ => Serve(c));
            }
        }

        void Serve(TcpClient c)
        {
            using (c)
            {
                try
                {
                    c.ReceiveTimeout = c.SendTimeout = 5000;
                    var s = c.GetStream();
                    string method, target;
                    Dictionary<string, string> headers;
                    byte[] body;
                    if (!ReadRequest(s, out method, out target, out headers, out body)) { Send(s, 400, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("bad request")); return; }
                    Respond(s, method, target, headers, body);
                }
                catch (Exception ex) { if (!stopping && !(ex is IOException)) Log.Write("웹 서버 오류: " + ex.Message); }
            }
        }

        static bool ReadRequest(Stream s, out string method, out string target, out Dictionary<string, string> headers, out byte[] body)
        {
            method = target = null; headers = null; body = new byte[0];
            var buf = new byte[MaxHeader];
            int len = 0, end = -1;
            while (end < 0)
            {
                if (len >= buf.Length) return false;
                int n = s.Read(buf, len, buf.Length - len);
                if (n <= 0) return false;
                len += n;
                for (int i = Math.Max(0, len - n - 3); i + 3 < len; i++)
                    if (buf[i] == '\r' && buf[i + 1] == '\n' && buf[i + 2] == '\r' && buf[i + 3] == '\n') { end = i; break; }
            }
            var lines = Encoding.ASCII.GetString(buf, 0, end).Split(new[] { "\r\n" }, StringSplitOptions.None);
            var first = lines[0].Split(' ');
            if (first.Length != 3 || !first[2].StartsWith("HTTP/1.")) return false;
            method = first[0];
            target = first[1];
            headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 1; i < lines.Length; i++)
            {
                int k = lines[i].IndexOf(':');
                if (k > 0) headers[lines[i].Substring(0, k).Trim()] = lines[i].Substring(k + 1).Trim();
            }
            string cl;
            int want = 0;
            if (headers.TryGetValue("Content-Length", out cl) && (!int.TryParse(cl, out want) || want < 0 || want > MaxBody)) return false;
            body = new byte[want];
            int have = Math.Min(want, len - end - 4);
            Buffer.BlockCopy(buf, end + 4, body, 0, have);
            while (have < want)
            {
                int n = s.Read(body, have, want - have);
                if (n <= 0) return false;
                have += n;
            }
            return true;
        }

        void Respond(Stream s, string method, string target, Dictionary<string, string> headers, byte[] body)
        {
            string host;
            headers.TryGetValue("Host", out host);
            if (host != "127.0.0.1:" + Port && host != "localhost:" + Port) { Send(s, 403, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("forbidden")); return; }

            string path = target, query = "";
            int hash = path.IndexOf('#');
            if (hash >= 0) path = path.Substring(0, hash);
            int q = path.IndexOf('?');
            if (q >= 0) { query = path.Substring(q + 1); path = path.Substring(0, q); }
            path = Uri.UnescapeDataString(path);

            if (path.StartsWith("/api/"))
            {
                ApiReply r;
                if (method == "POST")
                {
                    string origin, mark;
                    headers.TryGetValue("Origin", out origin);
                    headers.TryGetValue("X-MiniMini", out mark);
                    bool sameOrigin = origin == null || origin == "http://" + host;
                    if (mark != "1" || !sameOrigin) r = ApiReply.Fail(403, "forbidden");
                    else r = Call(method, path.Substring(5), Encoding.UTF8.GetString(body));
                }
                else if (method == "GET") r = Call(method, path.Substring(5), query);   // GET은 본문 자리에 쿼리 문자열을 넘깁니다
                else r = ApiReply.Fail(405, "method");
                if (r.Parts != null) Send(s, r.Status, "application/json; charset=utf-8", r.Parts);
                else Send(s, r.Status, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(r.Json));
                return;
            }

            if (method != "GET" && method != "HEAD") { Send(s, 405, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("method")); return; }
            if (path == "/") path = "/app.html";
            byte[] data = path == "/icon.png" ? Icons.Png(192) : Asset(path.Substring(1));
            if (data == null) { Send(s, 404, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("not found")); return; }
            Send(s, 200, TypeOf(path), method == "HEAD" ? null : data);
        }

        ApiReply Call(string method, string name, string body)
        {
            try { return api(method, name, body) ?? ApiReply.Fail(404, "not found"); }
            catch (Exception ex) { Log.Write("API " + name + " 오류: " + ex.Message); return ApiReply.Fail(500, ex.Message); }
        }

        static string TypeOf(string path)
        {
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".html": return "text/html; charset=utf-8";
                case ".js": return "text/javascript; charset=utf-8";
                case ".webp": return "image/webp";
                case ".png": return "image/png";
                case ".json": return "application/json; charset=utf-8";
                default: return "application/octet-stream";
            }
        }

        // 웹 파일은 exe 안에 넣어 둔 것을 씁니다. 개발할 때는 MINIMINI_WEB에 web 폴더를 주면 디스크에서 바로 읽습니다.
        public static byte[] Asset(string rel)
        {
            if (rel.Length == 0 || rel.Contains("..") || rel.Contains("\\") || rel.Contains(":")) return null;
            string dev = Environment.GetEnvironmentVariable("MINIMINI_WEB");
            if (!string.IsNullOrEmpty(dev))
            {
                string f = Path.Combine(dev, rel.Replace('/', Path.DirectorySeparatorChar));
                return File.Exists(f) ? File.ReadAllBytes(f) : null;
            }
            using (var st = Assembly.GetExecutingAssembly().GetManifestResourceStream("web/" + rel))
            {
                if (st == null) return null;
                var ms = new MemoryStream();
                st.CopyTo(ms);
                return ms.ToArray();
            }
        }

        static readonly Dictionary<int, string> Reasons = new Dictionary<int, string> { { 200, "OK" }, { 400, "Bad Request" }, { 403, "Forbidden" }, { 404, "Not Found" }, { 405, "Method Not Allowed" }, { 409, "Conflict" }, { 500, "Internal Server Error" } };

        static void Send(Stream s, int status, string type, byte[] data)
        {
            Send(s, status, type, data == null ? new ArraySegment<byte>[0] : new[] { new ArraySegment<byte>(data) });
        }

        static void Send(Stream s, int status, string type, ArraySegment<byte>[] parts)
        {
            long total = 0;
            foreach (var p in parts) total += p.Count;
            string reason;
            if (!Reasons.TryGetValue(status, out reason)) reason = "Status";
            var h = new StringBuilder();
            h.Append("HTTP/1.1 ").Append(status).Append(' ').Append(reason).Append("\r\n");
            h.Append("Content-Type: ").Append(type).Append("\r\n");
            h.Append("Content-Length: ").Append(total).Append("\r\n");
            h.Append("Cache-Control: no-store\r\n");
            h.Append("X-Content-Type-Options: nosniff\r\n");
            h.Append("Content-Security-Policy: default-src 'self'; script-src 'self' 'unsafe-inline'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; frame-ancestors 'none'\r\n");
            h.Append("Connection: close\r\n\r\n");
            var head = Encoding.ASCII.GetBytes(h.ToString());
            s.Write(head, 0, head.Length);
            foreach (var p in parts) if (p.Count > 0) s.Write(p.Array, p.Offset, p.Count);
            s.Flush();
        }
    }

    // 화면 창입니다. Edge를 앱 모드(주소창 없는 창)로, MiniMini 전용 프로필로 띄웁니다. Edge가 없으면 기본 브라우저로 엽니다.
    static class Hub
    {
        static Process proc;

        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);

        static string Profile { get { return Path.Combine(Paths.Dir, "window"); } }

        // 창을 띄운 채 MiniMini가 다시 켜지면(업데이트 · 재빌드) 그 창의 프로세스를 잃어버려, 누를 때마다 새 창이 쌓였습니다.
        // Edge는 프로필마다 "Chrome_MessageWindow"라는 숨은 창을 두고 제목에 프로필 경로를 적으므로, 그것으로 이미 떠 있는 우리 창을 다시 찾습니다.
        static void Adopt()
        {
            try
            {
                if (proc != null && !proc.HasExited) return;
                var h = FindWindowEx(new IntPtr(-3), IntPtr.Zero, "Chrome_MessageWindow", Profile);   // -3 = HWND_MESSAGE
                int pid;
                if (h == IntPtr.Zero || GetWindowThreadProcessId(h, out pid) == 0) return;
                if (proc != null) proc.Dispose();
                proc = Process.GetProcessById(pid);
            }
            catch { proc = null; }
        }

        public static string EdgePath()
        {
            try
            {
                foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
                    using (var k = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\App Paths\msedge.exe"))
                    {
                        var v = k == null ? null : k.GetValue(null) as string;
                        if (!string.IsNullOrEmpty(v) && File.Exists(v.Trim('"'))) return v.Trim('"');
                    }
            }
            catch { }
            foreach (var pf in new[] { Environment.GetEnvironmentVariable("ProgramFiles(x86)"), Environment.GetEnvironmentVariable("ProgramFiles") })
            {
                if (string.IsNullOrEmpty(pf)) continue;
                string p = Path.Combine(pf, @"Microsoft\Edge\Application\msedge.exe");
                if (File.Exists(p)) return p;
            }
            return null;
        }

        // 일부 Edge 앱 창은 최소화되어도 document.hidden이 false로 남습니다.
        // 포토샵으로 초점만 옮긴 경우를 구별하기 위해 MiniMini가 띄운 창의 상태만 봅니다.
        public static bool IsMinimized
        {
            get
            {
                try
                {
                    Adopt();
                    var appWindow = proc;
                    if (appWindow == null || appWindow.HasExited) return false;
                    appWindow.Refresh();
                    var handle = appWindow.MainWindowHandle;
                    return handle != IntPtr.Zero && IsIconic(handle);
                }
                catch (InvalidOperationException) { return false; }
            }
        }

        public static bool IsOpen { get { Adopt(); try { return proc != null && !proc.HasExited; } catch { return false; } } }

        public static void Open(string url)
        {
            if (IsOpen)
            {
                try
                {
                    proc.Refresh();
                    var h = proc.MainWindowHandle;
                    if (h != IntPtr.Zero) { if (IsIconic(h)) ShowWindow(h, 9); SetForegroundWindow(h); return; }
                }
                catch { }
            }
            string edge = EdgePath();
            if (edge == null) { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); return; }
            string profile = Profile;
            // 이 창은 로컬 화면 하나만 띄우므로 Edge의 부품 업데이트(쇼핑 · 지갑 · 모델 등, 프로필이 수백 MB로 불어남) · 백그라운드 통신 · 확장을 끕니다.
            string args = "--app=\"" + url + "\" --user-data-dir=\"" + profile + "\" --window-size=1060,780 --no-first-run --no-default-browser-check --disable-sync"
                + " --disable-component-update --disable-background-networking --disable-extensions --disable-default-apps --no-pings --disable-features=Translate,msEdgeSidebar";
            if (proc != null) { try { proc.Dispose(); } catch { } }
            proc = Process.Start(new ProcessStartInfo(edge, args) { UseShellExecute = true });   // 핸들을 물려주지 않게 셸로 띄웁니다
        }

        public static void Close()
        {
            try { if (IsOpen) proc.CloseMainWindow(); } catch { }
            if (proc != null) { try { proc.Dispose(); } catch { } }
            proc = null;
        }

        public static void OpenUrl(string url)
        {
            try { using (Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })) { } } catch (Exception ex) { Log.Write("열지 못했습니다: " + url + " — " + ex.Message); }
        }

        // 예전 버전이 띄운 창이 쌓아 둔 Edge 부품 폴더를 지웁니다(이 창에는 필요 없음). 창이 열려 있으면(lockfile을 잡고 있으면) 건드리지 않습니다.
        static readonly string[] Bloat = { "component_crx_cache", "ProvenanceData", "ProvenanceDataTensors", "Edge Shopping", "Edge Wallet", "Edge Entity Extraction", "EdgeLanguageDetectionModel", "Speech Recognition", "OnDeviceHeadSuggestModel" };
        public static void TrimProfile()
        {
            try
            {
                string profile = Path.Combine(Paths.Dir, "window");
                if (!Directory.Exists(profile)) return;
                string lockFile = Path.Combine(profile, "lockfile");
                if (File.Exists(lockFile))
                {
                    try { using (new FileStream(lockFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { } }
                    catch (IOException) { return; }   // 창이 쓰는 중
                }
                long freed = 0;
                foreach (var name in Bloat)
                {
                    string d = Path.Combine(profile, name);
                    if (!Directory.Exists(d)) continue;
                    long size = 0;
                    try { foreach (var f in new DirectoryInfo(d).EnumerateFiles("*", SearchOption.AllDirectories)) size += f.Length; } catch { }
                    try { Directory.Delete(d, true); freed += size; } catch { }
                }
                if (freed > 1024 * 1024) Log.Write("화면 창의 쓰지 않는 Edge 부품을 정리했습니다: " + freed / (1024 * 1024) + "MB");
            }
            catch (Exception ex) { Log.Write("화면 창 정리 실패: " + ex.Message); }
        }
    }
}
