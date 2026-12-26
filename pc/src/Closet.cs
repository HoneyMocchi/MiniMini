using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace MiniMini
{
    // 점수로 산 물건의 목록입니다. 원장(Ledger)처럼 줄마다 앞 줄의 해시를 이어 받아서, 고치면 그 줄부터 어긋납니다.
    // 원장과 파일을 나눈 까닭: 업데이트를 되돌리면 이전 버전이 새 종류의 줄을 기록 오류로 읽기 때문입니다.
    // 무엇이 얼마인지는 web/lib/closet.js가 정하고, 여기서는 산 때의 값만 적습니다.
    sealed class Closet
    {
        static readonly Regex Rx = new Regex("^\\{\"t\":(\\d+),\"id\":\"([a-z0-9-]{1,24})\",\"p\":(\\d{1,7}),\"h\":\"([0-9a-f]{64})\"\\}$");
        static readonly Regex IdRx = new Regex("^[a-z0-9-]{1,24}$");
        public static readonly string[] Slots = { "hat", "face", "neck", "ink" };

        public sealed class Row { public long Minute; public string Id; public int Price; }

        readonly string path;
        string last = Ledger.Zero;
        public readonly List<Row> Rows = new List<Row>();
        public bool Broken { get; private set; }

        public Closet(string path)
        {
            this.path = path;
            if (!File.Exists(path)) return;
            foreach (var line in File.ReadAllLines(path))
            {
                if (line.Length == 0) continue;
                var m = Rx.Match(line);
                var r = m.Success ? new Row { Minute = long.Parse(m.Groups[1].Value), Id = m.Groups[2].Value, Price = int.Parse(m.Groups[3].Value) } : null;
                if (r == null || Hash(last, r) != m.Groups[4].Value) { Broken = true; return; }   // 어긋난 줄부터는 쓰지 않습니다
                last = m.Groups[4].Value;
                Rows.Add(r);
            }
        }

        static string Hash(string prev, Row r)
        {
            using (var sha = SHA256.Create())
            {
                var sb = new StringBuilder(64);
                foreach (byte b in sha.ComputeHash(Encoding.ASCII.GetBytes(prev + "|c|" + r.Minute + "|" + r.Id + "|" + r.Price))) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        public static bool ValidId(string id) { return id != null && IdRx.IsMatch(id); }
        public bool Has(string id) { return Rows.Exists(r => r.Id == id); }

        // 이미 가진 것이면 아무것도 쓰지 않고 true입니다(두 번 눌러도 한 번만 삼).
        public bool Buy(string id, int price, long minute)
        {
            if (Broken || !ValidId(id) || price < 0 || price > 1000000) return false;
            if (Has(id)) return true;
            var r = new Row { Minute = minute, Id = id, Price = price };
            string h = Hash(last, r);
            File.AppendAllText(path, "{\"t\":" + r.Minute + ",\"id\":\"" + r.Id + "\",\"p\":" + r.Price + ",\"h\":\"" + h + "\"}\n", new UTF8Encoding(false));
            last = h;
            Rows.Add(r);
            return true;
        }

        public string Json(Dictionary<string, string> wear)
        {
            var sb = new StringBuilder("{\"owned\":[");
            for (int i = 0; i < Rows.Count; i++) sb.Append(i > 0 ? "," : "").Append("[\"").Append(Rows[i].Id).Append("\",").Append(Rows[i].Price).Append(',').Append(Rows[i].Minute).Append(']');
            sb.Append("],\"wear\":{");
            int n = 0;
            foreach (string slot in Slots)
            {
                string id;
                if (wear == null || !wear.TryGetValue(slot, out id)) continue;
                sb.Append(n++ > 0 ? "," : "").Append('"').Append(slot).Append("\":").Append(ValidId(id) ? "\"" + id + "\"" : "null");
            }
            return sb.Append("}}").ToString();
        }
    }
}
