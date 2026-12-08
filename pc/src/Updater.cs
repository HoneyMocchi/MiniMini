using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace MiniMini
{
    sealed class ReleaseInfo
    {
        public Version Version;
        public string VersionText, ZipName, ZipUrl, ShaUrl, Notes;
    }

    // GitHub 릴리스에서 새 버전을 받아 지금 exe를 교체합니다(Ongi와 같은 방식).
    //   최신 릴리스 조회 → (사용자 허락) → zip · .sha256 받기 → 해시 · exe 버전 검증 → 실행 중인 exe를 .old로 비키고 새 exe 넣기
    //   → 새 exe 실행 → 새 exe가 "정상 시작" 신호를 보내면 끝, 아니면 되돌리고 원래 버전으로 계속 실행
    static class Updater
    {
        public const string DefaultRepo = "HoneyMocchi/MiniMini";
        public const string ReadyEventName = @"Local\MiniMini.UpdateReady";

        public static string Repo
        {
            get { string e = Environment.GetEnvironmentVariable("MINIMINI_UPDATE_REPO"); return string.IsNullOrEmpty(e) ? DefaultRepo : e; }
        }
        public static string Folder { get { return Path.Combine(Paths.Dir, "update"); } }
        static string ExePath { get { return Application.ExecutablePath; } }
        public static string OldExePath { get { return ExePath + ".old"; } }
        public static Version Current { get { return ParseVersion(Application.ProductVersion) ?? new Version(0, 0, 0); } }

        // "v1.2.0", "1.2" → 1.2.0 (세 자리로 맞춰 비교합니다)
        public static Version ParseVersion(string s)
        {
            var m = Regex.Match(s ?? "", @"^\s*[vV]?(\d+)\.(\d+)(?:\.(\d+))?");
            if (!m.Success) return null;
            return new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0);
        }
        public static string Format(Version v) { return v.Major + "." + v.Minor + "." + Math.Max(0, v.Build); }

        // 정식 릴리스 중 최신 것(초안 · 사전 릴리스는 GitHub가 latest에서 뺍니다). 릴리스가 하나도 없으면 null입니다.
        public static ReleaseInfo Latest()
        {
            try { return ParseRelease(DownloadText("https://api.github.com/repos/" + Repo + "/releases/latest")); }
            catch (WebException ex)
            {
                var r = ex.Response as HttpWebResponse;
                if (r != null && r.StatusCode == HttpStatusCode.NotFound) return null;
                throw;
            }
        }

        // 첨부 파일 규칙: MiniMini-x.y.z.zip, MiniMini-x.y.z.zip.sha256
        public static ReleaseInfo ParseRelease(string json)
        {
            var r = Json.Parse(json);
            var v = ParseVersion(Json.Str(r, "tag_name"));
            if (v == null) return null;
            var info = new ReleaseInfo { Version = v, VersionText = Format(v), Notes = Json.Str(r, "body") ?? "" };
            info.ZipName = "MiniMini-" + info.VersionText + ".zip";
            object assets;
            if (r.TryGetValue("assets", out assets) && assets is System.Collections.IEnumerable)
                foreach (var a in (System.Collections.IEnumerable)assets)
                {
                    var d = a as Dictionary<string, object>;
                    string name = Json.Str(d, "name"), url = Json.Str(d, "browser_download_url");
                    if (string.Equals(name, info.ZipName, StringComparison.OrdinalIgnoreCase)) info.ZipUrl = url;
                    else if (string.Equals(name, info.ZipName + ".sha256", StringComparison.OrdinalIgnoreCase)) info.ShaUrl = url;
                }
            return info;
        }

        public static bool CanWrite()
        {
            try
            {
                string probe = Path.Combine(Path.GetDirectoryName(ExePath), ".minimini-write-test");
                File.WriteAllText(probe, "");
                File.Delete(probe);
                return true;
            }
            catch { return false; }
        }

        // 받아서 검증까지 마친 새 exe의 경로를 돌려줍니다. 하나라도 어긋나면 예외를 던지고 아무것도 바꾸지 않습니다.
        public static string Download(ReleaseInfo r, Action<int> progress)
        {
            if (r.ZipUrl == null) throw new InvalidOperationException("릴리스에 " + r.ZipName + "이 없습니다");
            if (r.ShaUrl == null) throw new InvalidOperationException("릴리스에 해시 파일(.sha256)이 없습니다");
            Directory.CreateDirectory(Folder);

            string expected = Regex.Match(DownloadText(r.ShaUrl), "[0-9a-fA-F]{64}").Value.ToLowerInvariant();
            if (expected.Length != 64) throw new InvalidOperationException("해시 파일 형식이 맞지 않습니다");

            string zip = Path.Combine(Folder, r.ZipName);
            DownloadFile(r.ZipUrl, zip, progress);
            if (Sha256(zip) != expected) throw new InvalidOperationException("받은 파일의 해시가 맞지 않습니다");

            string outDir = Path.Combine(Folder, r.VersionText);
            if (Directory.Exists(outDir)) Directory.Delete(outDir, true);
            Directory.CreateDirectory(outDir);
            string exe = Path.Combine(outDir, "MiniMini.exe");
            using (var archive = ZipFile.OpenRead(zip))
            {
                var entry = archive.Entries.FirstOrDefault(e => string.Equals(e.Name, "MiniMini.exe", StringComparison.OrdinalIgnoreCase));
                if (entry == null) throw new InvalidOperationException("압축 파일에 MiniMini.exe가 없습니다");
                entry.ExtractToFile(exe, true);
            }
            var got = ParseVersion(FileVersionInfo.GetVersionInfo(exe).ProductVersion);
            if (got == null || got != r.Version) throw new InvalidOperationException("받은 exe의 버전이 릴리스와 다릅니다");
            return exe;
        }

        static WebResponse Open(string url)
        {
            var req = WebRequest.Create(url);
            var http = req as HttpWebRequest;
            if (http != null)
            {
                http.UserAgent = "MiniMini/" + Format(Current) + " (Windows)";
                http.Accept = "application/vnd.github+json";
                http.Timeout = 30000;
                http.ReadWriteTimeout = 30000;
            }
            return req.GetResponse();
        }

        static string DownloadText(string url)
        {
            using (var resp = Open(url))
            using (var sr = new StreamReader(resp.GetResponseStream())) return sr.ReadToEnd();
        }

        static void DownloadFile(string url, string path, Action<int> progress)
        {
            using (var resp = Open(url))
            using (var src = resp.GetResponseStream())
            using (var dst = File.Create(path))
            {
                long total = resp.ContentLength, done = 0;
                var buf = new byte[81920];
                int n, last = -1;
                while ((n = src.Read(buf, 0, buf.Length)) > 0)
                {
                    dst.Write(buf, 0, n);
                    done += n;
                    int pct = total > 0 ? (int)(done * 100 / total) : 0;
                    if (pct != last && progress != null) { last = pct; progress(pct); }
                }
            }
        }

        public static string Sha256(string path)
        {
            using (var sha = SHA256.Create())
            using (var fs = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "").ToLowerInvariant();
        }

        // 실행 중인 exe는 지울 수 없지만 이름은 바꿀 수 있습니다. 지금 exe를 .old로 비키고 새 exe를 그 자리에 둡니다.
        public static void Swap(string newExe)
        {
            if (File.Exists(OldExePath)) File.Delete(OldExePath);
            File.Move(ExePath, OldExePath);
            try { File.Copy(newExe, ExePath, true); }
            catch { Restore(); throw; }
        }

        // 새 exe를 지우고 .old를 원래 이름으로 되돌립니다.
        public static void Restore()
        {
            try
            {
                if (!File.Exists(OldExePath)) return;
                if (File.Exists(ExePath)) File.Delete(ExePath);
                File.Move(OldExePath, ExePath);
            }
            catch (Exception ex) { Log.Write("업데이트 되돌리기 실패: " + ex.Message); }
        }

        // 새 버전이 정상으로 뜬 뒤, 이전 프로세스가 끝나기를 기다렸다가 .old와 받은 파일을 지웁니다.
        public static void CleanupAfter(int oldPid)
        {
            try { using (var p = Process.GetProcessById(oldPid)) p.WaitForExit(30000); } catch { }
            try { if (File.Exists(OldExePath)) File.Delete(OldExePath); } catch (Exception ex) { Log.Write("이전 exe 정리 실패: " + ex.Message); }
            try { if (Directory.Exists(Folder)) Directory.Delete(Folder, true); } catch { }
        }

        // 릴리스 설명(마크다운)을 창에 넣을 평문으로 줄입니다.
        public static string PlainNotes(string md, int max)
        {
            var lines = new List<string>();
            foreach (var raw in (md ?? "").Replace("\r", "").Split('\n'))
            {
                string l = raw.Trim();
                if (l.Length == 0 || l.StartsWith("<!--") || l.StartsWith("**Full Changelog**")) continue;
                l = Regex.Replace(l, @"^#+\s*", "");
                l = Regex.Replace(l, @"^[-*]\s+", "· ");
                l = Regex.Replace(l, @"\*\*(.+?)\*\*|`(.+?)`", "$1$2");
                l = Regex.Replace(l, @"\[(.+?)\]\(.+?\)", "$1");
                l = Regex.Replace(l, @"\s+by @\S+ in https?://\S+$", "");
                lines.Add(l);
            }
            string s = string.Join("\n", lines);
            return s.Length > max ? s.Substring(0, max).TrimEnd() + "…" : s;
        }
    }
}
