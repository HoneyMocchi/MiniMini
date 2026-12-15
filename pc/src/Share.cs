using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace MiniMini
{
    // 아이폰에서 보기: 기록 사본(분 기록 + 목표)을 gzip으로 묶어 Vercel(web/api/data.js)에 올립니다. 아이폰은 그것을 보기만 합니다.
    // 쓰기 열쇠는 이 PC의 settings.json에만 있고, 아이폰 링크에는 거기서 만든 읽기 열쇠만 들어갑니다.
    static class Share
    {
        public const string DefaultServer = "https://minimini-view.vercel.app";
        public const int EverySec = 600;   // 바뀐 기록은 10분에 한 번까지만 올립니다(무료 저장소 쓰기 횟수를 아끼려고)

        public static string Server(Settings cfg)
        {
            string s = cfg.ShareServer;
            return (string.IsNullOrWhiteSpace(s) ? DefaultServer : s.Trim()).TrimEnd('/');
        }

        // 쓰기 열쇠: 무작위 32바이트, base64url 43글자
        public static string NewKey()
        {
            var b = new byte[32];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(b);
            return Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        // 읽기 열쇠: sha256(쓰기 열쇠) 앞 20바이트를 소문자 base32 32글자로(web/api/_key.js와 같은 계산)
        public static string ReadKey(string key)
        {
            byte[] h;
            using (var sha = SHA256.Create()) h = sha.ComputeHash(Encoding.UTF8.GetBytes(key));
            const string B32 = "abcdefghijklmnopqrstuvwxyz234567";
            var sb = new StringBuilder(32);
            int acc = 0, bits = 0;
            for (int i = 0; i < 20; i++)
            {
                acc = ((acc << 8) | h[i]) & 0xffff;
                bits += 8;
                while (bits >= 5) { sb.Append(B32[(acc >> (bits - 5)) & 31]); bits -= 5; }
            }
            return sb.ToString();
        }

        public static string Link(string server, string key) { return server + "/?k=" + ReadKey(key); }

        public static byte[] Gzip(params ArraySegment<byte>[] parts)
        {
            using (var ms = new MemoryStream())
            {
                using (var gz = new GZipStream(ms, CompressionLevel.Optimal, true))
                    foreach (var p in parts) gz.Write(p.Array, p.Offset, p.Count);
                return ms.ToArray();
            }
        }

        public static void Upload(string server, string key, byte[] gz) { Send("PUT", server, key, gz); }
        public static void Delete(string server, string key) { Send("DELETE", server, key, null); }

        // 친구와 기기 연결 요청을 중계합니다. 통합 기록은 압축을 풀어 로컬 화면에 줍니다.
        public static KeyValuePair<int, string> RequestJson(string server, string key, string jsonBody, bool account = false)
        {
            var req = (HttpWebRequest)WebRequest.Create(server + (account ? "/api/account" : "/api/friends"));
            req.Method = jsonBody == null ? "GET" : "POST";
            req.UserAgent = "MiniMini/" + App.CurrentVersion + " (Windows)";
            req.Headers["X-MiniMini-Key"] = key;
            req.Timeout = 20000;
            req.ReadWriteTimeout = 20000;
            if (jsonBody != null)
            {
                var body = Encoding.UTF8.GetBytes(jsonBody);
                req.ContentType = "application/json";
                req.ContentLength = body.Length;
                using (var s = req.GetRequestStream()) s.Write(body, 0, body.Length);
            }
            HttpWebResponse r;
            try { r = (HttpWebResponse)req.GetResponse(); }
            catch (WebException ex) { r = ex.Response as HttpWebResponse; if (r == null) throw; }
            using (r)
            using (var stream = r.GetResponseStream())
            using (var sr = new StreamReader(account && r.ContentType.StartsWith("application/octet-stream")
                ? new GZipStream(stream, CompressionMode.Decompress) : stream, Encoding.UTF8))
                return new KeyValuePair<int, string>((int)r.StatusCode, sr.ReadToEnd());
        }

        static void Send(string method, string server, string key, byte[] body)
        {
            var req = (HttpWebRequest)WebRequest.Create(server + "/api/data");
            req.Method = method;
            req.UserAgent = "MiniMini/" + App.CurrentVersion + " (Windows)";
            req.Headers["X-MiniMini-Key"] = key;
            req.Timeout = 30000;
            req.ReadWriteTimeout = 30000;
            if (body != null)
            {
                req.ContentType = "application/octet-stream";
                req.ContentLength = body.Length;
                using (var s = req.GetRequestStream()) s.Write(body, 0, body.Length);
            }
            try { using (req.GetResponse()) { } }
            catch (WebException ex)
            {
                var r = ex.Response as HttpWebResponse;
                if (r == null) throw;
                using (r) throw new InvalidOperationException("서버가 " + (int)r.StatusCode + "을(를) 돌려주었습니다");
            }
        }
    }
}
