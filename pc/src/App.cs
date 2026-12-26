using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace MiniMini
{
    // 트레이에 사는 본체입니다. 1초마다 포토샵 · 펜 · 캔버스 신호를 보고 그림 시간을 분 단위로 원장에 남기며,
    // 화면(기록 · 통계 · 업적 · 설정)은 로컬 웹 서버 + Edge 앱 창으로 보여 줍니다.
    sealed class App : ApplicationContext
    {
        public const int WM_APP_EXIT = 0x8002, WM_APP_OPEN = 0x8003;   // OPEN의 wParam: 0 = 처음 화면, 1 = 설정
        const long CheckEverySec = 6 * 3600, RemindAfterSec = 24 * 3600;

        sealed class Host : Form
        {
            readonly App app;
            public Host(App app) { this.app = app; Text = Program.HostTitle; ShowInTaskbar = false; FormBorderStyle = FormBorderStyle.None; Opacity = 0; }
            protected override void SetVisibleCore(bool value) { base.SetVisibleCore(false); }
            protected override void WndProc(ref Message m)
            {
                if (m.Msg == WM_APP_EXIT) { app.ExitApp(); return; }
                if (m.Msg == WM_APP_OPEN) { app.OpenHub(m.WParam.ToInt32() == 1 ? "settings" : null); return; }
                base.WndProc(ref m);
            }
        }

        readonly Options opt;
        readonly Settings cfg = Settings.Load();
        readonly Host host;
        readonly NotifyIcon tray;
        readonly System.Windows.Forms.Timer tick;
        readonly DateTime started = DateTime.UtcNow;
        readonly object ledgerGate = new object();   // 화면 요청(웹 서버 스레드)과 원장 쓰기가 겹치지 않게
        readonly List<Goal> demoGoals = new List<Goal>();
        readonly Stopwatch mono = Stopwatch.StartNew();   // 시계를 바꿔도 흔들리지 않는 경과 시간
        readonly Meter meter = new Meter();
        readonly HistoryLog history = new HistoryLog();
        Sensor sensor;
        long lastSecond, todayKey = -1, todaySec;
        string lastTip;
        Ledger ledger;
        WebServer server;
        UpdateForm updateForm;
        bool checking, updating, exiting, startedUp;
        long nextCheckUnix;

        // 업데이트 재시작 중 상태
        EventWaitHandle readyEvent;
        Process child;
        DateTime deadline;
        System.Windows.Forms.Timer waitTimer;
        Action<string> updateFailed;

        public static string CurrentVersion { get { return Updater.Format(Updater.Current); } }

        public App(Options opt)
        {
            this.opt = opt;
            host = new Host(this);
            var unused = host.Handle;
            ledger = new Ledger(Paths.Ledger);
            if (ledger.BrokenAt >= 0) Log.Write("원장 " + (ledger.BrokenAt + 1) + "번째 줄부터 사슬이 맞지 않습니다");
            if (!opt.Demo)
            {
                sensor = new Sensor(OnPen);
                try
                {
                    // 처음 켰을 때는 윈도우 시작 시 실행을 켜 둡니다. 설정에서 끄면 그 뒤로는 건드리지 않습니다.
                    if (!cfg.AutostartChosen || (cfg.AutostartOn == true && !Autostart.Enabled))
                    {
                        Autostart.Enabled = true;
                        cfg.AutostartOn = true;
                        cfg.AutostartChosen = true;
                        cfg.Save();
                        Log.Write("윈도우 시작 시 실행을 등록했습니다");
                    }
                }
                catch (Exception ex) { Log.Write("시작 시 실행을 켜지 못했습니다: " + ex.Message); }
                if (Settings.CleanNick(cfg.Nick) == null) { cfg.Nick = Settings.NewNick(); cfg.Save(); }
                history.SetPath(cfg.HistoryLog, 0);
                CountToday();
            }
            // 처음에 원장 전체를 확인하며 생긴 임시 문자열을 한 번 치워서 상주 메모리를 줄입니다.
            System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect();

            StartServer();
            ThreadPool.QueueUserWorkItem(_ => Hub.TrimProfile());

            tray = new NotifyIcon { Icon = Icons.App(SystemInformation.SmallIconSize.Width), Text = "MiniMini " + CurrentVersion, Visible = true, ContextMenuStrip = BuildMenu() };
            tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) OpenHub(null); };

            if (!opt.Demo && !cfg.SharingChosen)
            {
                // 처음 켰을 때는 기록 공유를 켭니다(애플 피트니스처럼 기본은 켬). 설정에서 끄면 그 뒤로는 건드리지 않습니다.
                cfg.SharingChosen = true;
                cfg.Save();
                if (!cfg.ShareOn)
                {
                    ThreadPool.QueueUserWorkItem(_ => { try { SetShare(true); } catch (Exception ex) { Log.Write("기록 공유를 켜지 못했습니다: " + ex.Message); } });
                    Balloon("기록 공유 켜짐 · 친구는 요약만");
                }
            }

            nextCheckUnix = Clock.NowUnix + 30;   // 시작하고 30초 뒤 처음 확인
            tick = new System.Windows.Forms.Timer { Interval = 250 };   // 초가 바뀔 때만 일합니다(1초 타이머는 조금씩 밀려 초를 놓칩니다)
            tick.Tick += (s, e) => OnTick();
            tick.Start();
            Log.Write("시작 " + CurrentVersion);
        }

        ContextMenuStrip BuildMenu()
        {
            var m = new ContextMenuStrip { Renderer = new DarkMenu(), ShowImageMargin = false, Font = Theme.Font(9.5f) };
            m.Items.Add(new ToolStripMenuItem("MiniMini 열기", null, (s, e) => OpenHub(null)) { Font = Theme.Font(9.5f, FontStyle.Bold) });
            m.Items.Add("설정", null, (s, e) => OpenHub("settings"));
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("종료", null, (s, e) => ExitApp());
            foreach (ToolStripItem it in m.Items) it.ForeColor = Theme.Text;
            return m;
        }

        void OnTick()
        {
            long sec = Clock.NowUnix;
            if (sec == lastSecond) return;
            lastSecond = sec;
            if (!opt.Demo && !updating) { Measure(sec); MaybeShare(); }
            if (!startedUp && (DateTime.UtcNow - started).TotalSeconds >= 2) { startedUp = true; OnStartedUp(); }
            if (opt.ExitAfter > 0 && (DateTime.UtcNow - started).TotalSeconds >= opt.ExitAfter && !updating) { ExitApp(); return; }
            if (opt.TestUpdateZip == null && Clock.NowUnix >= nextCheckUnix) { nextCheckUnix = Clock.NowUnix + CheckEverySec; CheckUpdate(false); }
        }

        // 메시지 루프가 도는 것을 확인한 뒤(시작 2초 뒤) 불립니다.
        void OnStartedUp()
        {
            if (opt.OpenGoals) OpenHub("settings");
            else if (opt.Open) OpenHub(null);
            if (opt.AfterUpdatePid > 0)
            {
                // 시험용: MINIMINI_TEST_NO_READY가 있으면 신호를 보내지 않아 되돌리기 경로를 시험합니다.
                if (Environment.GetEnvironmentVariable("MINIMINI_TEST_NO_READY") == null)
                {
                    try { using (var ev = EventWaitHandle.OpenExisting(Updater.ReadyEventName)) ev.Set(); } catch { }
                    Log.Write("업데이트 후 시작: " + CurrentVersion);
                    int pid = opt.AfterUpdatePid;
                    ThreadPool.QueueUserWorkItem(_ => Updater.CleanupAfter(pid));
                    Balloon(CurrentVersion + " 업데이트 완료");
                }
            }
            if (opt.TestUpdateZip != null)
            {
                // 시험용: 로컬 zip을 릴리스로 보고 실제 업데이트 과정을 그대로 밟습니다.
                string zip = System.IO.Path.GetFullPath(opt.TestUpdateZip);
                var v = Updater.ParseVersion(System.IO.Path.GetFileNameWithoutExtension(zip).Replace("MiniMini-", ""));
                var r = new ReleaseInfo
                {
                    Version = v, VersionText = Updater.Format(v), ZipName = System.IO.Path.GetFileName(zip),
                    ZipUrl = new Uri(zip).AbsoluteUri, ShaUrl = System.IO.File.Exists(zip + ".sha256") ? new Uri(zip + ".sha256").AbsoluteUri : null,
                };
                if (opt.Yes) StartUpdate(r, p => { }, msg => Log.Write("시험 업데이트 결과: " + msg));
                else ShowUpdate(r);
            }
        }

        void Balloon(string text)
        {
            try { tray.ShowBalloonTip(4000, "MiniMini", text, ToolTipIcon.None); } catch { }
        }

        // ── 측정 ──
        string firstKinds = "", newKinds = "";
        // Raw Input(UI 스레드)과 마우스 훅(훅 전용 스레드) 양쪽에서 불립니다. 짧게 잠그고, 로그는 Measure에서 씁니다.
        void OnPen(string kind, int down)
        {
            lock (meter)
            {
                if (!firstKinds.Contains(kind)) { firstKinds += kind + " "; newKinds += kind + " "; }
                meter.Pen(mono.ElapsedMilliseconds, kind, down);
            }
        }

        void Measure(long sec)
        {
            long now = mono.ElapsedMilliseconds;
            bool front = false;
            try { front = Foreground.IsPhotoshop(); } catch { }
            try { sensor.SetActive(front); } catch (Exception ex) { Log.Write("펜 듣기 설정 실패: " + ex.Message); }
            int lines = history.Poll(now);
            Beat beat;
            string kinds;
            lock (meter)
            {
                meter.History(now, lines);
                meter.HistoryActive = history.IsOpen;
                beat = meter.Second(sec, now, front);
                kinds = newKinds;
                newKinds = "";
            }
            if (kinds.Length > 0) Log.Write("펜 신호를 받았습니다: " + kinds.Trim());
            if (beat != null) SaveBeat(beat);
            UpdateTip();
        }

        void SaveBeat(Beat b)
        {
            try
            {
                lock (ledgerGate)
                {
                    if (b.Minute <= ledger.LastMinute) { Log.Write("이미 남긴 분이라 건너뜁니다: " + b.Minute); return; }
                    ledger.Append(b);
                }
                if (DayKey(b.Minute) == todayKey) todaySec += b.Seconds;
                else if (DayKey(b.Minute) > todayKey) { todayKey = DayKey(b.Minute); todaySec = b.Seconds; }
            }
            catch (Exception ex) { Log.Write("기록을 남기지 못했습니다: " + ex.Message); }
        }

        void FlushBeat()
        {
            if (opt.Demo) return;
            Beat b;
            lock (meter) b = meter.Flush();
            if (b != null) SaveBeat(b);
        }

        // 하루는 현지 새벽 4시에 바뀝니다(web/lib의 계산과 같음).
        static long DayKey(long minute)
        {
            var local = Clock.Epoch.AddMinutes(minute).ToLocalTime().AddHours(-Rules.DayStartHour);
            return (long)(local.Date - new DateTime(1970, 1, 1)).TotalDays;
        }

        void CountToday()
        {
            todayKey = DayKey(Clock.ToMinute(DateTime.UtcNow));
            todaySec = 0;
            lock (ledgerGate)
            {
                var beats = ledger.Beats;
                long from = (todayKey - 2) * 1440;   // 이틀 전부터만 봅니다(현지 시차 여유)
                for (int i = beats.Count - 1; i >= 0 && beats[i].Minute >= from; i--)
                    if (DayKey(beats[i].Minute) == todayKey) todaySec += beats[i].Seconds;
            }
        }

        void UpdateTip()
        {
            long key = DayKey(Clock.ToMinute(DateTime.UtcNow));
            if (key != todayKey) { todayKey = key; todaySec = 0; }
            long s = todaySec + (meter.LiveMinute > 0 && DayKey(meter.LiveMinute) == todayKey ? meter.LiveSeconds : 0);
            string tip = "MiniMini · 오늘 " + Goal.Minutes((int)(s / 60)) + (meter.Counting ? " · 재는 중" : "");
            if (tip == lastTip) return;
            lastTip = tip;
            try { tray.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip; } catch { }
        }

        // 설정 화면의 "고르기": 파일 고르는 창은 UI 스레드에서, 화면(Edge)보다 앞에 띄웁니다.
        string PickHistoryLog()
        {
            using (var owner = new Form { TopMost = true, ShowInTaskbar = false, FormBorderStyle = FormBorderStyle.None, Opacity = 0, StartPosition = FormStartPosition.CenterScreen, Size = new Size(1, 1) })
            using (var d = new OpenFileDialog { Title = "포토샵 작업 내역 로그", Filter = "텍스트 파일|*.txt;*.log|모든 파일|*.*", CheckFileExists = false })
            {
                if (!string.IsNullOrEmpty(cfg.HistoryLog)) { try { d.InitialDirectory = System.IO.Path.GetDirectoryName(cfg.HistoryLog); d.FileName = System.IO.Path.GetFileName(cfg.HistoryLog); } catch { } }
                owner.Show();
                owner.Activate();
                return d.ShowDialog(owner) == DialogResult.OK ? d.FileName : null;
            }
        }

        // ── 화면 ──
        void StartServer()
        {
            server = new WebServer(Api);
            try { server.Start(WebServer.DefaultPort); Log.Write("화면 서버: " + server.Url); }
            catch (Exception ex) { Log.Write("화면 서버를 열지 못했습니다: " + ex.Message); server = null; }
        }

        public void OpenHub(string view)
        {
            if (server == null) StartServer();
            if (server == null) return;
            try { Hub.Open(server.Url + "app.html" + (view != null ? "#" + view : "")); }
            catch (Exception ex) { Log.Write("화면을 열지 못했습니다: " + ex.Message); }
        }

        // 웹 서버 스레드에서 불립니다. UI를 건드리는 일은 host.BeginInvoke로 넘깁니다.
        ApiReply Api(string method, string name, string body)
        {
            var req = method == "POST" && body.Length > 0 ? Json.Parse(body) : null;
            switch (method + " " + name)
            {
                // 오늘 화면이 보일 때만 호출합니다. 드로잉 내용이나 다른 센서 값은 반환하지 않습니다.
                case "POST weatherInfo": return StudioWeather.Get(false);
                case "POST weather": return StudioWeather.Get(true);
                case "POST weatherCity": return StudioWeather.SelectCity(Json.Str(req,"city"));
                case "GET counting":
                    if (Hub.IsMinimized) return ApiReply.Ok("{\"paused\":true}");
                    lock (meter) return ApiReply.Ok(meter.Counting ? "{\"counting\":true}" : "{\"counting\":false}");
                case "GET state": return State(Query(body, "rev"));
                case "POST goal":
                    {
                        var g = new Goal { Daily = Num(req, "daily", 360), Weekly = Num(req, "weekly", 5), Monthly = Num(req, "monthly", 0), Yearly = Num(req, "yearly", 0) };
                        if (opt.Demo) { g.From = Clock.NextDayStartMinute(DateTime.Now); lock (ledgerGate) demoGoals.Add(Goal.Clamp(g)); }
                        else SaveGoal(g);
                        return ApiReply.Ok("{\"goals\":" + GoalsJson(CurrentGoals()) + "}");
                    }
                case "POST autostart":
                    if (opt.Demo) return ApiReply.Fail(409, "demo");
                    {
                        bool on = req != null && req.ContainsKey("on") && true.Equals(req["on"]);
                        // 설정 저장은 다른 곳(작업 내역 로그 고르기)처럼 UI 스레드에서 합니다.
                        host.Invoke((Action)(() => { Autostart.Enabled = on; cfg.AutostartChosen = true; cfg.AutostartOn = on; cfg.Save(); }));
                    }
                    return ApiReply.Ok("{\"on\":" + (Autostart.Enabled ? "true" : "false") + "}");
                case "POST closet":
                    {
                        if (opt.Demo) return ApiReply.Fail(409, "demo");
                        string id = Json.Str(req, "id"), slot = Json.Str(req, "slot"), what = Json.Str(req, "action");
                        if (Array.IndexOf(Closet.Slots, slot) < 0 || (id != null && !Closet.ValidId(id))) return ApiReply.Fail(400, "id");
                        lock (closetGate)
                        {
                            if (what == "buy" && !closet.Buy(id, Num(req, "price", -1), Clock.ToMinute(DateTime.UtcNow))) return ApiReply.Fail(409, "closet");
                            var wear = cfg.Wear == null ? new Dictionary<string, string>() : new Dictionary<string, string>(cfg.Wear);
                            wear[slot] = id;
                            host.Invoke((Action)(() => { cfg.Wear = wear; cfg.Save(); }));
                            closetRev++;
                        }
                        if (what == "buy") { Log.Write("옷장: " + id); ResendNow(); }   // 갈아입은 것은 다음 전송 때 함께 올립니다
                        return ApiReply.Ok("{\"closet\":" + ClosetJson() + "}");
                    }
                case "POST theme":
                    {
                        string theme = Json.Str(req, "theme");
                        if (Array.IndexOf(Settings.Themes, theme) < 0) return ApiReply.Fail(400, "theme");
                        if (opt.Demo) return ApiReply.Ok("{\"theme\":" + Json.Write(theme) + "}");
                        host.Invoke((Action)(() => { cfg.Theme = theme; cfg.Save(); }));
                        return ApiReply.Ok("{\"theme\":" + Json.Write(cfg.ThemeOrDefault) + "}");
                    }
                case "POST update": return ApiReply.Ok(UpdateJson());
                case "POST share":
                    if (opt.Demo) return ApiReply.Fail(409, "demo");
                    if (!cfg.SharingChosen) host.Invoke((Action)(() => { cfg.SharingChosen = true; cfg.Save(); }));
                    return ApiReply.Ok(SetShare(req != null && req.ContainsKey("on") && true.Equals(req["on"])));
                case "POST nick":
                    {
                        if (opt.Demo) return ApiReply.Fail(409, "demo");
                        string nick = Settings.CleanNick(Json.Str(req, "nick"));
                        if (nick == null) return ApiReply.Fail(400, "nick");
                        host.Invoke((Action)(() => { cfg.Nick = nick; cfg.Save(); }));
                        Log.Write("별명: " + nick);
                        ResendNow();   // 친구 화면에 바로 보이도록 다시 올립니다
                        return ApiReply.Ok(ShareJson());
                    }
                case "POST account":
                case "GET friends":
                case "POST friends":
                    {
                        if (opt.Demo) return ApiReply.Fail(409, "demo");
                        string key = cfg.ShareKey;
                        if (!cfg.ShareOn || key == null) return method == "GET" ? ApiReply.Ok("{\"on\":false,\"friends\":[]}") : ApiReply.Fail(409, "share off");
                        try
                        {
                            bool account = name == "account";
                            string action = account && req != null ? Json.Str(req, "action") : null;
                            if (action == "join" || action == "invite" || action == "send")
                            {
                                if (ledger.BrokenAt >= 0) return ApiReply.Fail(409, "ledger");
                                // 연결 직전 원장 전체를 보내므로 오래된 서버 사본으로 시작하지 않습니다.
                                lock (shareGate)
                                {
                                    if (shareBusy) return ApiReply.Fail(409, "busy");
                                    shareBusy = true;
                                }
                                ShareNow();
                                if (shareError != null || key != cfg.ShareKey) return ApiReply.Fail(502, "upload");
                                if (action == "send") return ApiReply.Ok("{}");
                            }
                            var r = Share.RequestJson(Share.Server(cfg), key, method == "POST" ? (body.Length > 0 ? body : "{}") : null, account);
                            return new ApiReply { Status = r.Key, Json = r.Value.Length > 0 ? r.Value : "{}" };
                        }
                        catch (Exception ex) { Log.Write("친구 목록을 가져오지 못했습니다: " + ex.Message); return ApiReply.Fail(502, "network"); }
                    }
                case "POST history":
                    {
                        if (opt.Demo) return ApiReply.Fail(409, "demo");
                        string action = Json.Str(req, "action");
                        host.Invoke((Action)(() =>
                        {
                            string path = action == "pick" ? PickHistoryLog() : action == "clear" ? "" : null;
                            if (path == null) return;
                            cfg.HistoryLog = path.Length == 0 ? null : path;
                            cfg.Save();
                            history.SetPath(cfg.HistoryLog, mono.ElapsedMilliseconds);
                            Log.Write("작업 내역 로그: " + (cfg.HistoryLog ?? "없음"));
                        }));
                        return ApiReply.Ok(SenseJson());
                    }
                case "POST open":
                    {
                        string what = Json.Str(req, "what"), repo = "https://github.com/" + Updater.Repo;
                        if (what == "repo") Hub.OpenUrl(repo);
                        else if (what == "releases") Hub.OpenUrl(repo + "/releases");
                        else if (what == "issues") Hub.OpenUrl(repo + "/issues/new");
                        else if (what == "data") using (Process.Start("explorer.exe", "\"" + Paths.Dir + "\"")) { }
                        else return ApiReply.Fail(404, "what");
                        return ApiReply.Ok("{}");
                    }
            }
            return null;
        }

        static int Num(Dictionary<string, object> d, string k, int fallback)
        {
            object v;
            if (d == null || !d.TryGetValue(k, out v) || v == null) return fallback;
            try { return Convert.ToInt32(v); } catch { return fallback; }
        }

        static string Query(string query, string key)
        {
            foreach (var part in (query ?? "").Split('&'))
                if (part.StartsWith(key + "=")) return Uri.UnescapeDataString(part.Substring(key.Length + 1));
            return null;
        }

        List<Goal> CurrentGoals()
        {
            lock (ledgerGate)
            {
                if (opt.Demo) return new List<Goal>(demoGoals);
                ledger.Refresh();
                return new List<Goal>(ledger.Goals);
            }
        }

        static string GoalsJson(List<Goal> goals)
        {
            var sb = new StringBuilder("[");
            for (int i = 0; i < goals.Count; i++)
            {
                var g = goals[i];
                if (i > 0) sb.Append(',');
                sb.Append("{\"from\":").Append(g.From).Append(",\"daily\":").Append(g.Daily).Append(",\"weekly\":").Append(g.Weekly)
                  .Append(",\"monthly\":").Append(g.Monthly).Append(",\"yearly\":").Append(g.Yearly).Append('}');
            }
            return sb.Append(']').ToString();
        }

        // 화면이 쓰는 모든 것을 한 번에 줍니다. 업적 · 포인트 · 통계는 화면이 원장에서 직접 계산합니다(웹과 같은 코드).
        // 분 기록 JSON은 바이트로 한 번 만들어 두고 새로 붙은 분만 이어 붙입니다(10년치면 수 MB라 요청마다 새로 만들지 않음).
        // 화면이 가진 판(rev)과 같으면 {"same":true}만 돌려줍니다.
        System.IO.MemoryStream beatsBytes = new System.IO.MemoryStream();
        int beatsCount, beatsGen = -1;

        // ledgerGate 안에서 부릅니다. 새로 붙은 분만 바이트로 이어 붙입니다.
        void UpdateBeatsBytes()
        {
            var beats = ledger.Beats;
            if (beatsGen != ledger.Generation || beatsCount > beats.Count) { beatsBytes = new System.IO.MemoryStream(); beatsCount = 0; beatsGen = ledger.Generation; }
            if (beatsCount >= beats.Count) return;
            var sb = new StringBuilder((beats.Count - beatsCount) * 22);
            for (int i = beatsCount; i < beats.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append('[').Append(beats[i].Minute).Append(',').Append(beats[i].Seconds).Append(',').Append(beats[i].Strokes).Append(']');
            }
            var add = Encoding.ASCII.GetBytes(sb.ToString());
            beatsBytes.Write(add, 0, add.Length);
            beatsCount = beats.Count;
        }

        readonly object closetGate = new object();
        readonly Closet closet = new Closet(Paths.Closet);
        int closetRev;
        string ClosetJson() { lock (closetGate) return closet.Json(cfg.Wear); }

        ApiReply State(string haveRev)
        {
            var goals = new List<Goal>();
            int broken = -1;
            string rev;
            byte[] beatsBuf;
            int beatsLen;
            long lastSaved = -1;
            lock (ledgerGate)
            {
                if (opt.Demo) goals.AddRange(demoGoals);
                else
                {
                    ledger.Refresh();
                    goals.AddRange(ledger.Goals);
                    broken = ledger.BrokenAt;
                    UpdateBeatsBytes();
                    if (ledger.Beats.Count > 0) lastSaved = ledger.Beats[ledger.Beats.Count - 1].Minute;
                }
                rev = (opt.Demo ? demoGoals.Count : ledger.Generation) + "." + (opt.Demo ? 0 : ledger.Length) + "." + meter.LiveMinute + "." + meter.LiveSeconds + "." + (meter.Counting ? 1 : 0) + "." + closetRev;
                if (haveRev == rev) return ApiReply.Ok("{\"same\":true}");
                beatsBuf = beatsBytes.GetBuffer();   // 뒤에 덧붙여도 앞의 beatsLen 바이트는 그대로입니다(커지면 새 배열로 옮겨 감)
                beatsLen = (int)beatsBytes.Length;
            }
            bool auto = false;
            try { auto = Autostart.Enabled; } catch { }
            var head = new StringBuilder(1024);
            head.Append("{\"version\":").Append(Json.Write(CurrentVersion))
                .Append(",\"rev\":").Append(Json.Write(rev))
                .Append(",\"repo\":").Append(Json.Write(Updater.Repo))
                .Append(",\"demo\":").Append(opt.Demo ? "true" : "false")
                .Append(",\"tzMin\":").Append((int)TimeZoneInfo.Local.GetUtcOffset(DateTime.UtcNow).TotalMinutes)
                .Append(",\"autostart\":").Append(auto ? "true" : "false")
                .Append(",\"theme\":").Append(Json.Write(opt.Demo ? "peach" : cfg.ThemeOrDefault))
                .Append(",\"ledger\":{\"ok\":").Append(broken < 0 ? "true" : "false").Append(",\"brokenAt\":").Append(broken).Append('}')
                .Append(",\"goals\":").Append(GoalsJson(goals))
                .Append(",\"sense\":").Append(SenseJson())
                .Append(",\"share\":").Append(ShareJson())
                .Append(",\"closet\":").Append(opt.Demo ? "null" : ClosetJson())
                .Append(",\"beats\":[");
            var tail = new StringBuilder("]");
            // 아직 원장에 남지 않은 이번 분(화면의 오늘 링이 바로 따라오게)
            long lm = meter.LiveMinute;
            int ls = meter.LiveSeconds;
            if (!opt.Demo && ls > 0 && lm > lastSaved) tail.Append(",\"live\":[").Append(lm).Append(',').Append(ls).Append(",0]");
            tail.Append('}');
            return new ApiReply { Parts = new[] {
                new ArraySegment<byte>(Encoding.UTF8.GetBytes(head.ToString())),
                new ArraySegment<byte>(beatsBuf, 0, beatsLen),
                new ArraySegment<byte>(Encoding.UTF8.GetBytes(tail.ToString())) } };
        }

        // ── 아이폰에서 보기 ──
        // 기록이 바뀌었으면 10분에 한 번까지 사본을 올립니다. 켜는 순간에는 바로 올려서 결과를 화면에 돌려줍니다.
        readonly object shareGate = new object();
        long shareSentLen = -1, shareTry, shareAt;
        int shareSentGen = -1, shareSentCloset;
        string shareError;
        bool shareBusy;

        string ShareJson()
        {
            if (opt.Demo) return "{\"on\":false}";
            lock (shareGate)
            {
                if (!cfg.ShareOn || cfg.ShareKey == null) return "{\"on\":false}";
                return "{\"on\":true,\"link\":" + Json.Write(Share.Link(Share.Server(cfg), cfg.ShareKey)) + ",\"nick\":" + Json.Write(cfg.Nick) + ",\"at\":" + shareAt + ",\"error\":" + (shareError != null ? "true" : "false") + "}";
            }
        }

        // 1초마다 UI 스레드에서 봅니다. 올리는 일은 스레드 풀에서 합니다.
        void MaybeShare()
        {
            if (opt.Demo || !cfg.ShareOn || cfg.ShareKey == null || updating) return;
            long len; int gen;
            lock (ledgerGate) { len = ledger.Length; gen = ledger.Generation; }
            lock (shareGate)
            {
                if (shareBusy || (len == shareSentLen && gen == shareSentGen && closetRev == shareSentCloset) || Clock.NowUnix - shareTry < Share.EverySec) return;
                shareBusy = true;
                shareTry = Clock.NowUnix;
            }
            ThreadPool.QueueUserWorkItem(_ => ShareNow());
        }

        // shareBusy를 잡은 쪽에서 부릅니다.
        void ShareNow()
        {
            string key = cfg.ShareKey, server = Share.Server(cfg), error = null;
            long len = -1; int gen = -1, worn = closetRev;
            try
            {
                byte[] buf; int blen;
                var goals = new List<Goal>();
                lock (ledgerGate)
                {
                    ledger.Refresh();
                    goals.AddRange(ledger.Goals);
                    UpdateBeatsBytes();
                    buf = beatsBytes.GetBuffer();
                    blen = (int)beatsBytes.Length;
                    len = ledger.Length;
                    gen = ledger.Generation;
                }
                string head = "{\"v\":1,\"at\":" + Clock.NowUnix + ",\"version\":" + Json.Write(CurrentVersion) + ",\"theme\":" + Json.Write(cfg.ThemeOrDefault) + ",\"nick\":" + Json.Write(cfg.Nick) + ",\"closet\":" + ClosetJson()
                    + ",\"tzMin\":" + (int)TimeZoneInfo.Local.GetUtcOffset(DateTime.UtcNow).TotalMinutes + ",\"goals\":" + GoalsJson(goals) + ",\"beats\":[";
                var gz = Share.Gzip(new ArraySegment<byte>(Encoding.UTF8.GetBytes(head)), new ArraySegment<byte>(buf, 0, blen), new ArraySegment<byte>(Encoding.ASCII.GetBytes("]}")));
                Share.Upload(server, key, gz);
            }
            catch (Exception ex) { error = ex.Message; }
            bool turnedOff;
            lock (shareGate)
            {
                shareBusy = false;
                turnedOff = key != cfg.ShareKey;
                if (!turnedOff)
                {
                    shareError = error;
                    if (error == null) { shareSentLen = len; shareSentGen = gen; shareSentCloset = worn; shareAt = Clock.NowUnix; }
                }
            }
            if (turnedOff)
            {
                // 올리는 사이에 공유를 껐습니다. 끌 때 보낸 삭제보다 이 업로드가 늦게 닿았을 수 있으니, 업로드가 끝난 지금 한 번 더 지웁니다.
                try { Share.Delete(server, key); } catch (Exception ex) { Log.Write("공유를 끈 뒤 남은 사본을 지우지 못했습니다: " + ex.Message); }
                return;
            }
            if (error != null) Log.Write("아이폰용 기록을 올리지 못했습니다: " + error);
        }

        // 설정 화면의 "아이폰에서 보기" 스위치입니다(웹 서버 스레드).
        string SetShare(bool on)
        {
            string oldKey = null;
            bool uploading = false;
            lock (shareGate)
            {
                uploading = shareBusy;
                if (on && !cfg.ShareOn)
                {
                    if (cfg.ShareKey == null) cfg.ShareKey = Share.NewKey();
                    cfg.ShareOn = true;
                    shareSentLen = -1; shareAt = 0; shareError = null;
                }
                else if (!on && cfg.ShareOn)
                {
                    oldKey = cfg.ShareKey;
                    cfg.ShareOn = false;
                    cfg.ShareKey = null;   // 다시 켜면 새 링크가 됩니다
                }
                else return ShareJson();
            }
            host.Invoke((Action)(() => cfg.Save()));
            if (on)
            {
                // 켜자마자 한 번 올려서, 화면이 링크와 함께 성공 여부를 바로 보여 주게 합니다.
                ResendNow();
                Log.Write("기록 공유를 켰습니다");
            }
            else
            {
                // 올리는 중이면 그 업로드가 끝난 뒤 ShareNow가 지웁니다(먼저 지우면 늦게 닿은 업로드가 사본을 되살림).
                string server = Share.Server(cfg);
                if (!uploading) ThreadPool.QueueUserWorkItem(_ => { try { Share.Delete(server, oldKey); } catch (Exception ex) { Log.Write("아이폰용 사본을 지우지 못했습니다: " + ex.Message); } });
                Log.Write("기록 공유를 껐습니다");
            }
            return ShareJson();
        }

        // 지금 바로 올립니다. 이미 올리는 중이면 다음 MaybeShare가 다시 올리도록 표시만 합니다(웹 서버 · 스레드 풀에서 부름).
        void ResendNow()
        {
            if (opt.Demo || !cfg.ShareOn || cfg.ShareKey == null) return;
            bool mine;
            lock (shareGate) { shareSentLen = -1; mine = !shareBusy; if (mine) { shareBusy = true; shareTry = Clock.NowUnix; } else shareTry = 0; }
            if (mine) ShareNow();
        }

        string SenseJson()
        {
            if (opt.Demo) return "null";
            long now = mono.ElapsedMilliseconds, pen = meter.LastPenMs, hist = meter.LastHistoryMs;
            return "{\"counting\":" + (meter.Counting ? "true" : "false")
                + ",\"pen\":" + (meter.LastKind == null ? "null" : Json.Write(meter.LastKind))
                + ",\"penAgo\":" + (pen < 0 ? -1 : (now - pen) / 1000)
                + ",\"history\":" + (history.Path == null ? "null" : Json.Write(history.Path))
                + ",\"historyOpen\":" + (history.IsOpen ? "true" : "false")
                + ",\"historyAgo\":" + (hist < 0 ? -1 : (now - hist) / 1000) + "}";
        }

        // 설정 화면의 "업데이트 확인"입니다. 새 버전이면 허락 창을 띄웁니다(건너뛴 버전이어도 직접 누른 확인이므로 보여 줌).
        string UpdateJson()
        {
            if (opt.Demo) return "{\"latest\":null,\"newer\":false}";
            ReleaseInfo r = null;
            string error = null;
            try { r = Updater.Latest(); } catch (Exception ex) { error = ex.Message; }
            bool newer = r != null && r.Version > Updater.Current;
            try
            {
                host.BeginInvoke((Action)(() =>
                {
                    cfg.LastCheckUnix = Clock.NowUnix;
                    cfg.Save();
                    if (error != null) Log.Write("업데이트 확인 실패: " + error);
                    if (newer && !updating)
                    {
                        if (updateForm != null && !updateForm.IsDisposed) updateForm.Activate();
                        else ShowUpdate(r);
                    }
                }));
            }
            catch { }
            return "{\"latest\":" + (r == null ? "null" : Json.Write(r.VersionText)) + ",\"newer\":" + (newer ? "true" : "false") + (error != null ? ",\"error\":" + Json.Write(error) : "") + "}";
        }

        void SaveGoal(Goal g)
        {
            long now = Clock.ToMinute(DateTime.UtcNow);
            g.From = Clock.NextDayStartMinute(DateTime.Now);
            Goal saved;
            try
            {
                lock (ledgerGate)
                {
                    ledger.Refresh();
                    if (Goal.Clamp(g).SameValues(ledger.Upcoming(now))) return;
                    saved = ledger.AppendGoal(g);
                }
                Log.Write(string.Format("목표: 하루 {0}분, 주 {1}일, 달 {2}, 해 {3} (분 {4}부터)", saved.Daily, saved.Weekly,
                    saved.Monthly == 0 ? "자동" : saved.Monthly + "시간", saved.Yearly == 0 ? "자동" : saved.Yearly + "시간", saved.From));
            }
            catch (Exception ex) { Log.Write("목표를 저장하지 못했습니다: " + ex.Message); }
        }

        // ── 업데이트 ──
        void CheckUpdate(bool manual)
        {
            if (checking || updating) return;
            if (updateForm != null && !updateForm.IsDisposed) { updateForm.Activate(); return; }
            checking = true;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                ReleaseInfo r = null;
                string error = null;
                try { r = Updater.Latest(); } catch (Exception ex) { error = ex.Message; }
                try { host.BeginInvoke((Action)(() => { checking = false; OnChecked(r, error, manual); })); } catch { }
            });
        }

        void OnChecked(ReleaseInfo r, string error, bool manual)
        {
            cfg.LastCheckUnix = Clock.NowUnix;
            cfg.Save();
            if (error != null) Log.Write("업데이트 확인 실패: " + error);
            bool newer = r != null && r.Version > Updater.Current;
            if (!newer)
            {
                if (manual) Balloon(error != null ? "업데이트 확인 실패" : "최신 버전");
                return;
            }
            // 자동 확인은 건너뛴 버전과 "나중에"를 존중하고, 직접 누른 확인은 언제나 보여 줍니다.
            if (!manual && (r.VersionText == cfg.SkipVersion || Clock.NowUnix < cfg.RemindAfterUnix)) return;
            ShowUpdate(r);
        }

        void ShowUpdate(ReleaseInfo r)
        {
            if (!Updater.CanWrite()) { Log.Write("exe 폴더에 쓸 수 없어 업데이트를 건너뜁니다"); Balloon(r.VersionText + " 업데이트 불가 · 폴더 쓰기 권한 필요"); return; }
            updateForm = new UpdateForm(r, Updater.Current);
            var form = updateForm;
            form.Accept += () => StartUpdate(r, p => form.ShowProgress(p), reason => form.ShowError(reason));
            form.Later += () => { cfg.RemindAfterUnix = Clock.NowUnix + RemindAfterSec; cfg.Save(); };
            form.Skip += () => { cfg.SkipVersion = r.VersionText; cfg.Save(); };
            form.FormClosed += (s, e) => { if (updateForm == form) updateForm = null; };
            form.Show();
            form.Activate();
        }

        void StartUpdate(ReleaseInfo r, Action<int> progress, Action<string> failed)
        {
            if (updating) return;
            updating = true;
            updateFailed = failed;
            progress(0);
            Log.Write("업데이트 시작: " + CurrentVersion + " → " + r.VersionText);
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string exe = null, error = null;
                Action<int> report = p => { try { host.BeginInvoke(progress, Math.Min(99, p)); } catch { } };
                try { exe = Updater.Download(r, report); } catch (Exception ex) { error = ex.Message; }
                try
                {
                    host.BeginInvoke((Action)(() =>
                    {
                        if (error != null) { FailUpdate(error, false); return; }
                        try { Updater.Swap(exe); }
                        catch (Exception ex) { FailUpdate("exe를 바꾸지 못했습니다: " + ex.Message, false); return; }
                        progress(100);
                        Restart();
                    }));
                }
                catch { }
            });
        }

        // 바뀐 exe로 새 버전을 띄운 뒤, 새 버전이 "정상 시작" 신호를 보낼 때까지 기다립니다.
        void Restart()
        {
            FlushBeat();   // 이번 분을 남기고 측정을 멈춥니다(updating 동안 Measure를 건너뜀). 새 버전이 이어서 잽니다
            if (sensor != null) sensor.SetActive(false);
            readyEvent = new EventWaitHandle(false, EventResetMode.ManualReset, Updater.ReadyEventName);
            readyEvent.Reset();
            Program.ReleaseInstance();
            if (server != null) { server.Dispose(); server = null; }   // 새 버전이 같은 포트를 받도록
            string args = (Program.RestartArgs() + " --after-update " + Process.GetCurrentProcess().Id).Trim();
            try
            {
                child = Process.Start(new ProcessStartInfo(Application.ExecutablePath, args)
                {
                    UseShellExecute = false,
                    WorkingDirectory = System.IO.Path.GetDirectoryName(Application.ExecutablePath),
                });
            }
            catch (Exception ex) { FailUpdate("새 버전을 실행하지 못했습니다: " + ex.Message, true); return; }

            deadline = DateTime.UtcNow.AddSeconds(20);
            waitTimer = new System.Windows.Forms.Timer { Interval = 200 };
            waitTimer.Tick += (o, e) =>
            {
                if (readyEvent.WaitOne(0))
                {
                    waitTimer.Stop();
                    Log.Write("업데이트 완료: 새 버전이 정상으로 시작했습니다");
                    ExitApp();
                }
                else if (child.HasExited || DateTime.UtcNow > deadline)
                {
                    waitTimer.Stop();
                    FailUpdate(child.HasExited ? "새 버전이 바로 종료되었습니다" : "새 버전이 제때 시작하지 않았습니다", true);
                }
            };
            waitTimer.Start();
        }

        // 실패하면 이전 exe로 되돌리고, 잠금을 다시 잡아 쓰던 상태 그대로 계속 실행합니다.
        void FailUpdate(string reason, bool swapped)
        {
            if (swapped)
            {
                try { if (child != null && !child.HasExited) { child.Kill(); child.WaitForExit(5000); } } catch { }
                Updater.Restore();
                Program.ReacquireInstance();
                if (server == null) StartServer();
                reason += " — 이전 버전으로 되돌렸습니다";
            }
            if (readyEvent != null) { readyEvent.Dispose(); readyEvent = null; }
            updating = false;
            Log.Write("업데이트 실패: " + reason);
            if (updateFailed != null) updateFailed(swapped ? "업데이트 실패 · 이전 버전으로 복귀" : "업데이트 실패 · 다시 시도하세요");
        }

        public void ExitApp()
        {
            if (exiting) return;
            exiting = true;
            tick.Stop();
            if (!updating) FlushBeat();
            if (sensor != null) { sensor.Dispose(); sensor = null; }
            history.Dispose();
            if (updateForm != null && !updateForm.IsDisposed) updateForm.Dispose();
            if (server != null) { server.Dispose(); server = null; }
            if (!updating) Hub.Close();   // 업데이트로 끝날 때는 창을 두어 새 버전이 이어받게 합니다
            tray.Visible = false;
            tray.Dispose();
            Log.Write("종료");
            host.Dispose();
            ExitThread();
        }

        sealed class DarkMenu : ToolStripProfessionalRenderer
        {
            public DarkMenu() : base(new Colors()) { RoundedEdges = false; }
            protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
            {
                var g = e.Graphics;
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                var r = e.ImageRectangle;
                using (var p = new Pen(Theme.Warm, 2f)) g.DrawLines(p, new[] { new PointF(r.Left + 3, r.Top + r.Height / 2f), new PointF(r.Left + r.Width / 2f - 1, r.Bottom - 4), new PointF(r.Right - 3, r.Top + 4) });
            }
            sealed class Colors : ProfessionalColorTable
            {
                public override Color ToolStripDropDownBackground { get { return Theme.Panel; } }
                public override Color MenuBorder { get { return Theme.Line; } }
                public override Color MenuItemBorder { get { return Theme.Line; } }
                public override Color MenuItemSelected { get { return Color.FromArgb(52, 53, 60); } }
                public override Color SeparatorDark { get { return Theme.Line; } }
                public override Color SeparatorLight { get { return Theme.Panel; } }
                public override Color CheckBackground { get { return Theme.Panel; } }
                public override Color CheckSelectedBackground { get { return Theme.Panel; } }
                public override Color CheckPressedBackground { get { return Theme.Panel; } }
            }
        }
    }
}
