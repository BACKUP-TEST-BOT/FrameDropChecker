using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace FrameDropChecker
{
    /// <summary>첫 화면의 선. 왼쪽은 끊기고, 사용 순서를 따라갈수록 고르게 이어진다. 측정값이 아닌 그림이다.</summary>
    sealed class Wave : Control
    {
        const string Caption = "예시 그림";
        // 순서 한 칸 안에서의 위치와, 높이에 대한 깊이.
        static readonly (int Step, float X, float Depth)[] Dips = { (0, .28f, .50f), (0, .49f, .26f), (0, .65f, .59f), (1, .22f, .41f), (1, .53f, .22f), (2, .28f, .17f) };
        readonly Font small = Theme.Font(13);
        int steps;
        /// <summary>선 위에 찍을 순서의 수. 0이면 점 없이 선만 그린다.</summary>
        public int Steps { get => steps; set { steps = value; Invalidate(); } }

        public Wave() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); TabStop = false; AccessibleRole = AccessibleRole.Graphic; AccessibleName = Caption; }
        protected override void Dispose(bool disposing) { if (disposing) small.Dispose(); base.Dispose(disposing); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Paper);
            if (Width < 10 || Height < Theme.Px(40)) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int count = steps == 0 ? 4 : steps;
            float left = Theme.Px(MainForm.Side), column = (Width - left * 2) / count, y0 = Math.Max(Theme.Px(12), Height * .2f), dip = Theme.Px(4.2f);
            var random = new Random(7);
            var points = new List<PointF>();
            for (float x = 0; x <= Width + 2; x += Theme.Px(3))
            {
                float y = y0 + (float)(random.NextDouble() - .5) * Theme.Px(5) * Math.Max(0, 1 - x / (Width * .75f));
                foreach (var d in Dips) if (d.Step < count - 1) y += d.Depth * Height * (float)Math.Exp(-Math.Pow((x - left - column * (d.Step + d.X)) / dip, 2));
                points.Add(new PointF(x, y));
            }
            using (var pen = new Pen(Theme.Accent, Theme.Px(2.5f)) { LineJoin = LineJoin.Round }) g.DrawLines(pen, points.ToArray());
            var size = WordWrap.Measure(Caption, small);
            WordWrap.Draw(g, Caption, small, new Rectangle(new Point(Width - Theme.Px(MainForm.Side) - size.Width, (int)y0 + Theme.Px(8)), size), Theme.Other);
            float r = Theme.Px(6), ring = Theme.Px(9);
            for (int i = 0; i < steps; i++)
            {
                float x = left + column * i + r;
                using (var pen = new Pen(Theme.Border, Math.Max(1, Theme.Px(1)))) g.DrawLine(pen, x, y0 + ring, x, Height);
                using (var paper = new SolidBrush(Theme.Paper)) g.FillEllipse(paper, x - ring, y0 - ring, ring * 2, ring * 2);
                using (var accent = new SolidBrush(Theme.Accent)) g.FillEllipse(accent, x - r, y0 - r, r * 2, r * 2);
            }
        }
    }

    /// <summary>경기 동안의 프레임과 급락한 순간. 로비와 불러오는 화면은 빠져 있으므로 가로축은 경기한 시간이다.</summary>
    sealed class FrameChart : Control
    {
        const int MaximumMarks = 12, MaximumLabels = 8;
        readonly Font small = Theme.Font(13), bold = Theme.Font(14, true), big = Theme.Font(19, true);
        readonly ToolTip tip = new ToolTip();
        readonly List<(PointF At, DipEvent Event)> marks = new List<(PointF, DipEvent)>();
        SessionResult session;
        DipEvent pointed;

        public FrameChart() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); TabStop = false; AccessibleRole = AccessibleRole.Graphic; }

        public void Show(SessionResult result)
        {
            session = result; pointed = null; tip.SetToolTip(this, "");
            AccessibleName = $"평소 {result.NormalFps:0} 프레임. " + (result.Events.Count == 0 ? "급락 없음." : $"급락 {result.Events.Count}번. 심한 것부터 " + string.Join(", ", result.Events.OrderByDescending(e => e.Effect(result.NormalFps.Value)).Take(3).Select(e => $"{e.Start:HH:mm:ss} {Label(e)}{(e.Froze ? "" : " 프레임")} {DipAnalyzer.CauseName(e.Cause)}")) + ".");
            Invalidate();
        }

        /// <summary>프레임이 떨어졌으면 최저 프레임을, 프레임은 그대로인데 화면이 멈췄으면 멈춘 시간을 적는다.</summary>
        internal static string Label(DipEvent e) => e.Froze ? $"{e.WorstMs / 1000:0.0}초 멈춤" : $"{e.LowestFps:0}";

        internal static List<int> GridLines(double normal)
        {
            int step = new[] { 10, 20, 30, 60, 100, 200, 500 }.FirstOrDefault(s => normal / s <= 3.5);
            var lines = new List<int>();
            for (int v = step; step > 0 && v < normal * .85; v += step) lines.Add(v);
            return lines;
        }

        internal static int MinuteStep(int seconds) => new[] { 1, 2, 5, 10, 20, 30 }.FirstOrDefault(m => seconds / 60 / m <= 6) is int step && step > 0 ? step : 60;

        /// <summary>기록이 화면 폭보다 길어도 짧은 급락이 사라지지 않게, 가로 한 칸마다 최고와 최저를 함께 남긴다.</summary>
        internal static List<PointF> Line(IReadOnlyList<Sample> play, int first, int last, double top, RectangleF area)
        {
            var points = new List<PointF>();
            float scale = play.Count < 2 ? 0 : area.Width / (play.Count - 1);
            float Y(double fps) => area.Bottom - area.Height * (float)(Math.Max(0, Math.Min(fps, top)) / top);
            for (int i = first; i <= last;)
            {
                float x = area.X + i * scale;
                double low = play[i].Fps.Value, high = low;
                int next = i + 1;
                while (next <= last && (int)(next * scale) == (int)(i * scale)) { low = Math.Min(low, play[next].Fps.Value); high = Math.Max(high, play[next].Fps.Value); next++; }
                if (next > last) x = area.X + last * scale;
                if (high > low) points.Add(new PointF(x, Y(high)));
                points.Add(new PointF(x, Y(low)));
                i = next;
            }
            return points;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Paper);
            marks.Clear();
            if (!(session?.NormalFps > 0) || session.Play.Count == 0 || Height < Theme.Px(90)) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var play = session.Play;
            double normal = session.NormalFps.Value;
            int side = Theme.Px(MainForm.Side), text = small.Height;
            var area = new RectangleF(0, Theme.Px(30), Width, Height - Theme.Px(30) - text - Theme.Px(6));
            // 순간적으로 튄 최고값에 맞추면 급락이 납작해지므로, 위쪽 1%는 자른다.
            double top = Math.Max(normal * 1.12, play.Select(s => s.Fps.Value).OrderBy(x => x).ElementAt((int)(play.Count * .99)) * 1.04);
            float Y(double fps) => area.Bottom - area.Height * (float)(Math.Min(fps, top) / top);

            using (var rule = new Pen(Theme.Rule, Math.Max(1, Theme.Px(1))))
            {
                g.DrawLine(rule, 0, area.Bottom, Width, area.Bottom);
                foreach (int v in GridLines(normal)) g.DrawLine(rule, 0, Y(v), Width, Y(v));
            }
            Stroke(g, Line(play, 0, play.Count - 1, top, area), Theme.Accent, 2);

            var index = new Dictionary<DateTime, int>();
            for (int i = 0; i < play.Count; i++) index[play[i].Time] = i;
            string main = session.MainCause;
            // 급락이 아주 많으면 점이 선을 덮으므로, 영향이 큰 것에만 점을 찍는다.
            var worst = new HashSet<DipEvent>(session.Events.OrderByDescending(d => d.Effect(normal)).Take(MaximumMarks));
            foreach (var dip in session.Events)
            {
                if (!index.TryGetValue(dip.Start, out int from) || !index.TryGetValue(dip.End, out int to) || to < from) continue;
                int lowest = Enumerable.Range(from, to - from + 1).OrderBy(i => play[i].Fps).First();
                Stroke(g, Line(play, Math.Max(0, from - 1), Math.Min(play.Count - 1, to + 1), top, area), dip.Cause == main ? Theme.Drop : Theme.Other, 3);
                if (worst.Contains(dip)) marks.Add((new PointF(play.Count < 2 ? 0 : area.Width * lowest / (play.Count - 1), Y(play[lowest].Fps.Value)), dip));
            }

            var used = new List<Rectangle>();
            foreach (int v in GridLines(normal))
            {
                int y = (int)Y(v) - text - Theme.Px(2);
                // 그래프가 낮으면 눈금 숫자가 프레임 선이나 다른 숫자를 덮으므로 적지 않는다.
                if (y < Y(normal * .85) || used.Any(u => y < u.Bottom && y + text > u.Top)) continue;
                used.Add(Plate(g, v.ToString(), small, Theme.Other, side, y));
            }
            float r = Theme.Px(5);
            foreach (var (at, dip) in marks)
            {
                using (var ring = new SolidBrush(Theme.Paper)) g.FillEllipse(ring, at.X - r - 2, at.Y - r - 2, r * 2 + 4, r * 2 + 4);
                using (var dot = new SolidBrush(dip.Cause == main ? Theme.Drop : Theme.Other)) g.FillEllipse(dot, at.X - r, at.Y - r, r * 2, r * 2);
            }
            bool first = true; int shown = 0;
            foreach (var (at, dip) in marks.OrderByDescending(m => m.Event.Effect(normal)))
            {
                if (shown == MaximumLabels) break;
                var font = first ? big : bold; string label = Label(dip); var size = WordWrap.Measure(label, font);
                int x = (int)Math.Max(Theme.Px(4), Math.Min(Width - size.Width - Theme.Px(4), at.X - size.Width / 2f)), y = (int)(at.Y + r + Theme.Px(3));
                if (y + size.Height > area.Bottom) { y = (int)area.Bottom - size.Height; x = (int)(at.X + r + Theme.Px(5)); if (x + size.Width > Width - 4) x = (int)(at.X - r - Theme.Px(5)) - size.Width; }
                var box = Rectangle.Inflate(new Rectangle(x, y, size.Width, size.Height), Theme.Px(3), 0);
                if (used.Any(box.IntersectsWith) || marks.Any(m => m.Event != dip && Rectangle.Inflate(box, (int)r + 2, (int)r + 2).Contains(Point.Round(m.At)))) continue;
                used.Add(Plate(g, label, font, Theme.Ink, x, y)); first = false; shown++;
            }

            WordWrap.Draw(g, $"평소 {normal:0} 프레임", bold, new Rectangle(side, 0, Width, bold.Height), Theme.Ink);
            if (session.Events.Count > 0)
            {
                int right = Width - side;
                if (session.Causes.Count > 1) right = Legend(g, "다른 원인", Theme.Other, right);
                Legend(g, DipAnalyzer.CauseName(main), Theme.Drop, right);
            }
            int minutes = MinuteStep(play.Count);
            for (int m = minutes; m * 60 < play.Count; m += minutes)
            {
                string label = m + "분"; int width = WordWrap.Measure(label, small).Width, x = (int)(area.Width * m * 60 / (play.Count - 1)) - width / 2;
                if (x + width < Width - Theme.Px(4)) WordWrap.Draw(g, label, small, new Rectangle(x, (int)area.Bottom + Theme.Px(5), width, text), Theme.Other);
            }
        }

        static void Stroke(Graphics g, List<PointF> points, Color color, float width)
        {
            if (points.Count < 2) return;
            using (var pen = new Pen(color, Theme.Px(width)) { LineJoin = LineJoin.Round }) g.DrawLines(pen, points.ToArray());
        }

        // 선 위에서도 읽히도록 글자 뒤를 바탕색으로 비운다.
        static Rectangle Plate(Graphics g, string text, Font font, Color color, int x, int y)
        {
            var area = new Rectangle(new Point(x, y), WordWrap.Measure(text, font));
            using (var paper = new SolidBrush(Theme.Paper)) g.FillRectangle(paper, Rectangle.Inflate(area, Theme.Px(2), 0));
            WordWrap.Draw(g, text, font, area, color);
            return area;
        }

        int Legend(Graphics g, string text, Color color, int right)
        {
            int width = WordWrap.Measure(text, small).Width, x = right - width; float r = Theme.Px(4.5f);
            WordWrap.Draw(g, text, small, new Rectangle(x, 0, width, small.Height), Theme.Muted);
            using (var brush = new SolidBrush(color)) g.FillEllipse(brush, x - r * 2 - Theme.Px(6), small.Height / 2f - r, r * 2, r * 2);
            return (int)(x - r * 2) - Theme.Px(20);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var near = marks.Where(m => Math.Abs(m.At.X - e.X) <= Theme.Px(10)).OrderBy(m => Math.Abs(m.At.X - e.X)).Select(m => m.Event).FirstOrDefault();
            if (near == pointed) return;
            pointed = near;
            tip.SetToolTip(this, near == null ? "" : $"{near.Start:HH:mm:ss}부터 {near.Seconds}초, {(near.Froze ? Label(near) : $"최저 {near.LowestFps:0} 프레임")}\n{DipAnalyzer.CauseName(near.Cause)}{(near.Program == null ? "" : " (" + near.Program + ")")}");
        }

        protected override void Dispose(bool disposing) { if (disposing) { small.Dispose(); bold.Dispose(); big.Dispose(); tip.Dispose(); } base.Dispose(disposing); }
    }
}
