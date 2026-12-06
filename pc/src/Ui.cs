using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MiniMini
{
    // 색은 Ongi와 같은 결입니다: 라벨은 모래빛, 보조 글자는 회색, 강조는 따뜻한 산호색.
    static class Theme
    {
        public static readonly Color Bg = Color.FromArgb(30, 31, 36), Panel = Color.FromArgb(40, 41, 47), Line = Color.FromArgb(54, 55, 62);
        public static readonly Color Text = Color.FromArgb(236, 232, 225), Sand = Color.FromArgb(205, 183, 143), Mute = Color.FromArgb(133, 135, 142);
        public static readonly Color Warm = Color.FromArgb(236, 146, 112), WarmHot = Color.FromArgb(244, 164, 132), Time = Color.FromArgb(143, 161, 181);
        public static Font Font(float size, FontStyle style = FontStyle.Regular) { return new Font("Malgun Gothic", size, style, GraphicsUnit.Point); }

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int size);
        public static void DarkTitle(IntPtr h) { try { int v = 1; DwmSetWindowAttribute(h, 20, ref v, 4); } catch { } }

        public static GraphicsPath Round(RectangleF r, float rad)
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
    }

    class DarkForm : Form
    {
        public DarkForm()
        {
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            Font = Theme.Font(9.5f);
            Icon = Icons.App(32);
        }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme.DarkTitle(Handle); }

        protected Label AddLabel(string text, int x, int y, Color color, float size = 9.5f, FontStyle style = FontStyle.Regular, int width = 0)
        {
            var l = new Label { Text = text, Left = x, Top = y, ForeColor = color, Font = Theme.Font(size, style), BackColor = Color.Transparent, AutoSize = width == 0 };
            if (width > 0) { l.Width = width; l.AutoSize = false; l.MaximumSize = new Size(width, 0); l.AutoSize = true; }
            Controls.Add(l);
            return l;
        }
    }

    // 둥근 납작 버튼입니다. Primary는 산호색으로 칠하고, 나머지는 테두리만 그립니다.
    sealed class FlatButton : Control
    {
        public bool Primary;
        bool hot, down;
        public FlatButton(string text, bool primary = false)
        {
            Text = text; Primary = primary;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            Font = Theme.Font(9.5f, primary ? FontStyle.Bold : FontStyle.Regular);
            Cursor = Cursors.Hand;
            Height = 32;
            Width = TextRenderer.MeasureText(text, Font).Width + 30;
        }
        protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hot = down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Bg);
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (var path = Theme.Round(r, Height / 2f - 1))
            {
                Color fill = Primary ? (down ? Theme.Warm : hot ? Theme.WarmHot : Theme.Warm) : (hot ? Theme.Panel : Theme.Bg);
                using (var b = new SolidBrush(fill)) g.FillPath(b, path);
                if (!Primary) using (var p = new Pen(Theme.Line)) g.DrawPath(p, path);
            }
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, Primary ? Color.FromArgb(34, 24, 20) : (Enabled ? Theme.Text : Theme.Mute),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }

    sealed class ProgressLine : Control
    {
        int value;
        public int Value { get { return value; } set { this.value = Math.Max(0, Math.Min(100, value)); Invalidate(); } }
        public ProgressLine() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true); Height = 6; }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Bg);
            using (var p = Theme.Round(new RectangleF(0, 0, Width - 1, Height - 1), (Height - 1) / 2f)) using (var b = new SolidBrush(Theme.Panel)) g.FillPath(b, p);
            float w = Math.Max(Height - 1, (Width - 1) * value / 100f);
            using (var p = Theme.Round(new RectangleF(0, 0, w, Height - 1), (Height - 1) / 2f)) using (var b = new SolidBrush(Theme.Warm)) g.FillPath(b, p);
        }
    }

    // 새 버전을 알려 주고 허락을 받는 창입니다. 받는 동안 진행 상황, 실패하면 이유를 같은 창에 보여 줍니다.
    sealed class UpdateForm : DarkForm
    {
        public event Action Accept, Later, Skip;
        readonly FlatButton skip, later, ok, close;
        readonly ProgressLine bar;
        readonly Label status;
        bool busy, decided;

        public UpdateForm(ReleaseInfo r, Version current)
        {
            Text = "MiniMini 업데이트";
            const int W = 380, pad = 22;
            int y = pad;
            AddLabel("MiniMini " + r.VersionText, pad, y, Theme.Text, 15f, FontStyle.Bold);
            y += 34;
            AddLabel("지금 " + Updater.Format(current), pad, y, Theme.Time, 9f);
            y += 28;
            string notes = Updater.PlainNotes(r.Notes, 600);
            if (notes.Length > 0)
            {
                var l = AddLabel(notes, pad, y, Theme.Mute, 9f, FontStyle.Regular, W - pad * 2);
                y += l.PreferredHeight + 16;
            }
            bar = new ProgressLine { Left = pad, Top = y + 8, Width = W - pad * 2, Visible = false };
            status = AddLabel("", pad, y + 22, Theme.Mute, 9f, FontStyle.Regular, W - pad * 2);
            Controls.Add(bar);

            skip = new FlatButton("이 버전 건너뛰기") { Left = pad - 8, Top = y };
            ok = new FlatButton("업데이트", true) { Top = y };
            later = new FlatButton("나중에") { Top = y };
            close = new FlatButton("닫기") { Top = y, Visible = false };
            ok.Left = W - pad - ok.Width;
            later.Left = ok.Left - 8 - later.Width;
            close.Left = W - pad - close.Width;
            Controls.AddRange(new Control[] { skip, later, ok, close });
            ClientSize = new Size(W, y + 32 + pad + 22);

            ok.Click += (s, e) => { decided = true; if (Accept != null) Accept(); };
            later.Click += (s, e) => Close();
            skip.Click += (s, e) => { decided = true; if (Skip != null) Skip(); Close(); };
            close.Click += (s, e) => Close();
            AcceptButton = null;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (busy) { e.Cancel = true; return; }
            if (!decided) { decided = true; if (Later != null) Later(); }
            base.OnFormClosing(e);
        }

        public void ShowProgress(int pct)
        {
            busy = true;
            skip.Visible = later.Visible = ok.Visible = close.Visible = false;
            bar.Visible = true;
            bar.Value = pct;
            status.ForeColor = Theme.Mute;
            status.Text = pct >= 100 ? "다시 시작하는 중" : "받는 중 " + pct + "%";
        }

        public void ShowError(string reason)
        {
            busy = false;
            bar.Visible = false;
            status.ForeColor = Theme.Warm;
            status.Text = reason;
            close.Visible = true;
            close.Top = status.Bottom + 12;
            ClientSize = new Size(ClientSize.Width, close.Bottom + 22);
        }
    }
}
