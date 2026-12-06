using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace MiniMini
{
    // 앱 아이콘입니다: 어두운 판 위에 여섯 색이 이어지는 열린 링, 끝에 흰 붓끝 점, 큰 크기에서는 위에 작은 반짝임.
    // web/app.html의 logo()와 같은 그림입니다. build.ps1이 Add-Type으로 이 파일만 따로 읽어 ico를 만들므로 C# 5 문법만 씁니다.
    public static class Icons
    {
        static readonly Color[] Ring = {
            Color.FromArgb(0xFF, 0x8A, 0x65), Color.FromArgb(0xFF, 0xC8, 0x57), Color.FromArgb(0x6E, 0xE7, 0xB7),
            Color.FromArgb(0x60, 0xC5, 0xFA), Color.FromArgb(0xA7, 0x8B, 0xFA), Color.FromArgb(0xF4, 0x72, 0xB6),
        };
        public static readonly int[] IcoSizes = { 16, 20, 24, 32, 40, 48, 64, 256 };

        // 링 위 위치 t(0 ~ 1)의 색입니다. 여섯 색 사이를 곧게 섞습니다.
        public static Color ColorAt(double t)
        {
            t = ((t % 1) + 1) % 1;
            double x = t * Ring.Length;
            int i = (int)Math.Floor(x);
            double f = x - i;
            Color a = Ring[i % Ring.Length], b = Ring[(i + 1) % Ring.Length];
            return Color.FromArgb((int)Math.Round(a.R + (b.R - a.R) * f), (int)Math.Round(a.G + (b.G - a.G) * f), (int)Math.Round(a.B + (b.B - a.B) * f));
        }

        static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = rad * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        static void Dot(Graphics g, Color c, double cx, double cy, float r)
        {
            using (var b = new SolidBrush(c)) g.FillEllipse(b, (float)cx - r, (float)cy - r, r * 2, r * 2);
        }

        // 16 단위 격자에 그리고 size에 맞춰 늘립니다. 작은 크기에서는 선이 뭉개지지 않게 굵기의 바닥을 둡니다.
        public static Bitmap Draw(int size)
        {
            var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                float k = size / 16f;
                var plate = new RectangleF(0, 0, size, size);
                using (var bg = Round(plate, 3.6f * k))
                using (var b = new LinearGradientBrush(new PointF(0, 0), new PointF(0, size), Color.FromArgb(0x2E, 0x2F, 0x38), Color.FromArgb(0x16, 0x17, 0x1C)))
                    g.FillPath(b, bg);

                float c = 8 * k, r = 4.6f * k, w = Math.Max(1.7f, 2.3f * k);
                const float a0 = -60, sweep = 300;
                int n = Math.Max(24, Math.Min(96, size * 2));
                for (int i = 0; i < n; i++)
                {
                    // 조각을 조금씩 겹쳐 그려서 이음매가 보이지 않게 합니다. 뒤 조각이 앞 조각의 끝을 덮습니다.
                    float s = a0 + sweep * i / n, len = sweep * 1.2f / n;
                    using (var p = new Pen(ColorAt(i / (double)n * sweep / 360), w)) g.DrawArc(p, c - r, c - r, r * 2, r * 2, s, Math.Min(len, a0 + sweep - s));
                }
                double sa = a0 * Math.PI / 180, ea = (a0 + sweep) * Math.PI / 180;
                Dot(g, Ring[0], c + r * Math.Cos(sa), c + r * Math.Sin(sa), w / 2);
                Dot(g, Color.FromArgb(0x16, 0x17, 0x1C), c + r * Math.Cos(ea), c + r * Math.Sin(ea), Math.Max(1.4f, 1.45f * k) + Math.Max(0.6f, 0.45f * k));
                Dot(g, Color.White, c + r * Math.Cos(ea), c + r * Math.Sin(ea), Math.Max(1.4f, 1.45f * k));

                if (size >= 24)
                {
                    // 오른쪽 위 반짝임(네 갈래 별)
                    float sx = 12.6f * k, sy = 3.5f * k, L = 1.6f * k, q = 0.45f * k;
                    var star = new[] {
                        new PointF(sx, sy - L), new PointF(sx + q, sy - q), new PointF(sx + L, sy), new PointF(sx + q, sy + q),
                        new PointF(sx, sy + L), new PointF(sx - q, sy + q), new PointF(sx - L, sy), new PointF(sx - q, sy - q),
                    };
                    using (var b = new SolidBrush(Ring[1])) g.FillPolygon(b, star);
                }
            }
            return bmp;
        }

        public static byte[] Png(int size)
        {
            using (var bmp = Draw(size))
            using (var ms = new MemoryStream())
            {
                bmp.Save(ms, ImageFormat.Png);
                return ms.ToArray();
            }
        }

        public static Icon App(int size)
        {
            using (var bmp = Draw(size)) return Icon.FromHandle(bmp.GetHicon());
        }

        // 여러 크기의 PNG를 담은 ico 파일을 씁니다(Vista 이후 형식).
        public static void WriteIco(string path)
        {
            var pngs = new List<byte[]>();
            foreach (int s in IcoSizes) pngs.Add(Png(s));
            string dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            using (var bw = new BinaryWriter(File.Create(path)))
            {
                bw.Write((ushort)0); bw.Write((ushort)1); bw.Write((ushort)IcoSizes.Length);
                int offset = 6 + 16 * IcoSizes.Length;
                for (int i = 0; i < IcoSizes.Length; i++)
                {
                    byte dim = (byte)(IcoSizes[i] >= 256 ? 0 : IcoSizes[i]);
                    bw.Write(dim); bw.Write(dim); bw.Write((byte)0); bw.Write((byte)0);
                    bw.Write((ushort)1); bw.Write((ushort)32); bw.Write((uint)pngs[i].Length); bw.Write((uint)offset);
                    offset += pngs[i].Length;
                }
                foreach (var p in pngs) bw.Write(p);
            }
        }
    }
}
