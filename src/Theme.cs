using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace FrameDropChecker
{
    /// <summary>화면의 색, 글꼴, 치수. 글꼴은 설치하지 않고 이 프로그램 안에서만 쓴다.</summary>
    static class Theme
    {
        public static readonly Color Paper = Color.FromArgb(251, 252, 254), Ink = Color.FromArgb(15, 26, 46), Muted = Color.FromArgb(74, 86, 112), Accent = Color.FromArgb(31, 61, 255),
            Rule = Color.FromArgb(220, 226, 236), Border = Color.FromArgb(185, 195, 214), Drop = Color.FromArgb(217, 43, 43), Other = Color.FromArgb(90, 102, 127);

        static readonly float Scale = ReadScale();
        static readonly PrivateFontCollection Fonts = new PrivateFontCollection();
        static readonly FontFamily Family = Load();
        internal static bool FontLoaded { get; private set; }

        /// <summary>100% 배율 기준 치수를 지금 배율의 픽셀로 바꾼다.</summary>
        public static int Px(float value) => (int)Math.Round(value * Scale);
        public static Font Font(float size, bool bold = false) => new Font(Family, size * Scale, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);

        static float ReadScale() { using (var g = Graphics.FromHwnd(IntPtr.Zero)) return g.DpiX / 96f; }

        static FontFamily Load()
        {
            try
            {
                foreach (string name in new[] { "Pretendard-Regular.ttf", "Pretendard-Bold.ttf" })
                    using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
                    using (var copy = new MemoryStream())
                    {
                        stream.CopyTo(copy);
                        byte[] bytes = copy.ToArray();
                        // GDI+가 글꼴을 쓰는 동안 이 메모리를 계속 읽으므로 풀지 않는다.
                        IntPtr memory = Marshal.AllocHGlobal(bytes.Length);
                        Marshal.Copy(bytes, 0, memory, bytes.Length);
                        uint count = 0;
                        // TextRenderer(GDI)와 Font(GDI+)에 따로 알려야 한다.
                        if (AddFontMemResourceEx(memory, (uint)bytes.Length, IntPtr.Zero, ref count) == IntPtr.Zero) throw new InvalidOperationException(name);
                        Fonts.AddMemoryFont(memory, bytes.Length);
                    }
                FontLoaded = true;
                return Fonts.Families[0];
            }
            catch (Exception e) when (!(e is OutOfMemoryException)) { System.Diagnostics.Trace.WriteLine(e); return new FontFamily("Malgun Gothic"); }
        }

        public static GraphicsPath Round(RectangleF area, float radius)
        {
            float d = radius * 2;
            var path = new GraphicsPath();
            path.AddArc(area.X, area.Y, d, d, 180, 90); path.AddArc(area.Right - d, area.Y, d, d, 270, 90);
            path.AddArc(area.Right - d, area.Bottom - d, d, d, 0, 90); path.AddArc(area.X, area.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        /// <summary>Windows 11에서 제목 표시줄을 바탕과 같은 색으로 맞춘다. 이전 Windows에서는 아무 일도 하지 않는다.</summary>
        public static void PaintCaption(IntPtr window)
        {
            const int captionColor = 35, textColor = 36;
            int paper = ColorTranslator.ToWin32(Paper), ink = ColorTranslator.ToWin32(Ink);
            DwmSetWindowAttribute(window, captionColor, ref paper, sizeof(int));
            DwmSetWindowAttribute(window, textColor, ref ink, sizeof(int));
        }

        [DllImport("gdi32.dll")] static extern IntPtr AddFontMemResourceEx(IntPtr font, uint size, IntPtr reserved, ref uint count);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    }

    /// <summary>제목과 짧은 설명을 함께 담는 버튼.</summary>
    sealed class CardButton : Button
    {
        string note = "";
        bool hover, pressed;
        readonly Font noteFont = Theme.Font(14.5f);
        public bool Primary;
        public string Note { get => note; set { note = value; AccessibleDescription = value; PerformLayout(); Invalidate(); Parent?.PerformLayout(); } }

        public CardButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink; Cursor = Cursors.Hand; BackColor = Theme.Paper;
        }

        static int PadX => Theme.Px(22);
        static int PadY => Theme.Px(18);
        static int Gap => Theme.Px(5);

        public override Size GetPreferredSize(Size proposed)
        {
            int width = proposed.Width > 1 && proposed.Width < short.MaxValue ? Math.Max(1, proposed.Width - PadX * 2) : int.MaxValue;
            var head = WordWrap.Measure(WordWrap.Fit(Text, Font, width), Font);
            var body = note == "" ? Size.Empty : WordWrap.Measure(WordWrap.Fit(note, noteFont, width), noteFont);
            return new Size(Math.Max(head.Width, body.Width) + PadX * 2, head.Height + (note == "" ? 0 : Gap + body.Height) + PadY * 2);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Paper); g.SmoothingMode = SmoothingMode.AntiAlias;
            float line = Math.Max(1, Theme.Px(1.5f));
            var area = new RectangleF(line / 2, line / 2, Width - line - 1, Height - line - 1);
            Color back = !Enabled ? Color.FromArgb(232, 236, 243) : Primary ? pressed ? Color.FromArgb(18, 40, 190) : hover ? Color.FromArgb(24, 50, 224) : Theme.Accent : pressed ? Color.FromArgb(226, 232, 243) : hover ? Color.FromArgb(240, 244, 250) : Theme.Paper;
            using (var path = Theme.Round(area, Theme.Px(10)))
            {
                using (var brush = new SolidBrush(back)) g.FillPath(brush, path);
                if (Enabled && !Primary) using (var pen = new Pen(Theme.Border, line)) g.DrawPath(pen, path);
            }
            if (Focused && ShowFocusCues)
                using (var path = Theme.Round(RectangleF.Inflate(area, -Theme.Px(4), -Theme.Px(4)), Theme.Px(7)))
                using (var pen = new Pen(Primary ? Color.White : Theme.Accent, line)) g.DrawPath(pen, path);

            Color head = !Enabled ? Theme.Other : Primary ? Color.White : Theme.Ink, body = !Enabled ? Theme.Other : Primary ? Color.White : Theme.Muted;
            int width = Math.Max(1, Width - PadX * 2);
            string text = WordWrap.Fit(Text, Font, width);
            var size = WordWrap.Measure(text, Font);
            if (note == "") { WordWrap.Draw(g, text, Font, new Rectangle((Width - size.Width) / 2, (Height - size.Height) / 2, size.Width, size.Height), head); return; }
            WordWrap.Draw(g, text, Font, new Rectangle(PadX, PadY, width, size.Height), head);
            WordWrap.Draw(g, WordWrap.Fit(note, noteFont, width), noteFont, new Rectangle(PadX, PadY + size.Height + Gap, width, Height), body);
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; base.OnMouseEnter(e); Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { hover = pressed = false; base.OnMouseLeave(e); Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { pressed = e.Button == MouseButtons.Left; base.OnMouseDown(e); Invalidate(); }
        protected override void OnMouseUp(MouseEventArgs e) { pressed = false; base.OnMouseUp(e); Invalidate(); }
        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }
        protected override void Dispose(bool disposing) { if (disposing) noteFont.Dispose(); base.Dispose(disposing); }
    }

    /// <summary>글이 줄바꿈된 뒤의 높이에 딱 맞는 표. 기본 표는 칸을 가장 좁게 잡고 재서 아래에 빈 자리를 남긴다.</summary>
    sealed class Grid : TableLayoutPanel
    {
        public override Size GetPreferredSize(Size proposed)
        {
            if (proposed.Width <= 1 || proposed.Width >= short.MaxValue || ColumnStyles.Count != ColumnCount) return base.GetPreferredSize(proposed);
            // 표에 막 넣어 아직 자리가 정해지지 않은 것은 자리가 정해질 때 다시 잰다.
            var shown = Controls.Cast<Control>().Where(c => (c.Visible || !IsHandleCreated) && GetRow(c) >= 0 && GetColumn(c) >= 0).ToList();
            var widths = new float[ColumnCount];
            for (int i = 0; i < ColumnCount; i++)
                if (ColumnStyles[i].SizeType == SizeType.Absolute) widths[i] = ColumnStyles[i].Width;
                else if (ColumnStyles[i].SizeType == SizeType.AutoSize) widths[i] = shown.Where(c => GetColumn(c) == i && GetColumnSpan(c) == 1).Select(c => c.GetPreferredSize(Size.Empty).Width + c.Margin.Horizontal).DefaultIfEmpty().Max();
            float left = Math.Max(0, proposed.Width - widths.Sum()), shares = ColumnStyles.Cast<ColumnStyle>().Where(s => s.SizeType == SizeType.Percent).Sum(s => s.Width);
            for (int i = 0; i < ColumnCount; i++) if (ColumnStyles[i].SizeType == SizeType.Percent) widths[i] = left * ColumnStyles[i].Width / shares;

            var heights = new int[shown.Select(c => GetRow(c) + GetRowSpan(c)).DefaultIfEmpty(1).Max()];
            foreach (var c in shown.OrderBy(GetRowSpan))
            {
                int row = GetRow(c), rows = GetRowSpan(c);
                int width = (int)widths.Skip(GetColumn(c)).Take(GetColumnSpan(c)).Sum() - c.Margin.Horizontal;
                int more = c.GetPreferredSize(new Size(Math.Max(2, width), 0)).Height + c.Margin.Vertical - heights.Skip(row).Take(rows).Sum();
                if (more > 0) heights[row + rows - 1] += more;
            }
            return new Size(proposed.Width, heights.Sum());
        }
    }

    /// <summary>길면 마우스 휠과 방향키로 넘겨 보는 영역.</summary>
    sealed class ScrollArea : Panel
    {
        public const int Frame = 2;
        // 안쪽 표가 초점 테두리를 덮지 않게 양옆을 조금 비운다.
        public ScrollArea() { Padding = new Padding(Theme.Px(Frame), 0, Theme.Px(Frame), 0); AutoScroll = true; DoubleBuffered = true; SetStyle(ControlStyles.Selectable, true); }

        protected override void OnLayout(LayoutEventArgs e) { base.OnLayout(e); TabStop = VerticalScroll.Visible; }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (TabStop) Focus(); }
        protected override bool IsInputKey(Keys key) => key == Keys.Up || key == Keys.Down || base.IsInputKey(key);

        protected override void OnKeyDown(KeyEventArgs e)
        {
            int step = e.KeyCode == Keys.Down ? Theme.Px(40) : e.KeyCode == Keys.Up ? -Theme.Px(40) : e.KeyCode == Keys.PageDown ? ClientSize.Height : e.KeyCode == Keys.PageUp ? -ClientSize.Height : e.KeyCode == Keys.Home ? -AutoScrollMinSize.Height - DisplayRectangle.Height : e.KeyCode == Keys.End ? DisplayRectangle.Height : 0;
            if (step == 0) { base.OnKeyDown(e); return; }
            AutoScrollPosition = new Point(0, Math.Max(0, -AutoScrollPosition.Y + step));
            Invalidate();
            e.Handled = true;
        }

        protected override void OnScroll(ScrollEventArgs e) { base.OnScroll(e); Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnPaint(PaintEventArgs e) { base.OnPaint(e); if (Focused && ShowFocusCues) using (var pen = new Pen(Theme.Accent, Theme.Px(Frame) * 2)) e.Graphics.DrawRectangle(pen, ClientRectangle); }
    }
}
