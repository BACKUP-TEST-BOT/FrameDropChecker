using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace FrameDropChecker
{
    /// <summary>Windows는 한글을 글자 사이 아무 데서나 줄을 바꾸므로, 띄어쓰기에서만 바뀌게 한다.</summary>
    static class WordWrap
    {
        const TextFormatFlags Flags = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

        /// <summary>폭에 맞춰 띄어쓰기 자리에 줄바꿈을 넣는다. 폭보다 긴 단어는 그대로 둔다.</summary>
        public static string Fit(string text, Font font, int width)
        {
            var lines = new List<string>();
            foreach (string paragraph in text.Replace("\r\n", "\n").Split('\n'))
            {
                string line = null;
                foreach (string word in paragraph.Split(' '))
                {
                    string longer = line == null ? word : line + " " + word;
                    if (string.IsNullOrWhiteSpace(line) || Measure(longer, font).Width <= width) line = longer;
                    else { lines.Add(line); line = word; }
                }
                lines.Add(line);
            }
            return string.Join("\n", lines);
        }

        public static Size Measure(string text, Font font) => TextRenderer.MeasureText(text, font, Size.Empty, Flags);
        public static void Draw(Graphics g, string text, Font font, Rectangle area, Color color) => TextRenderer.DrawText(g, text, font, area, color, Flags);
    }

    /// <summary>띄어쓰기에서만 줄이 바뀌는, 굵기를 섞어 쓸 수 있는 긴 글. 폭이 바뀌면 처음 글부터 다시 나눈다.</summary>
    sealed class WordBox : RichTextBox
    {
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr w, IntPtr l);
        const int SetRedraw = 0x0B;
        readonly List<(string Text, FontStyle Style)> parts = new List<(string, FontStyle)>();
        int renderedWidth;

        public void Reset(string text = "") { parts.Clear(); Put(text); }
        public void Put(string text, FontStyle style = FontStyle.Regular) => parts.Add((text, style));

        public void Render()
        {
            renderedWidth = Width;
            // 스크롤 막대가 생기고 사라져도 줄이 바뀌지 않게 그 자리를 늘 비워 둔다.
            RightMargin = Math.Max(1, Width - SystemInformation.VerticalScrollBarWidth - 4);
            SendMessage(Handle, SetRedraw, IntPtr.Zero, IntPtr.Zero);
            try
            {
                Clear();
                foreach (var (text, style) in parts) using (var font = new Font(Font, style)) { Select(TextLength, 0); SelectionFont = font; AppendText(text); }
                for (int line = 1, first; (first = GetFirstCharIndexFromLine(line)) > 0; line++)
                {
                    string all = Text;
                    int word = first;
                    while (word > 0 && !char.IsWhiteSpace(all[word - 1])) word--;
                    // 줄 맨 앞에서 시작한 단어는 폭보다 길어 어쩔 수 없이 나뉜 것이다.
                    if (word == first || first >= all.Length || char.IsWhiteSpace(all[first]) || word <= GetFirstCharIndexFromLine(line - 1)) continue;
                    Select(word, 0); SelectedText = "\n";
                }
                Select(0, 0); ScrollToCaret();
            }
            finally { SendMessage(Handle, SetRedraw, new IntPtr(1), IntPtr.Zero); Invalidate(); }
        }

        protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); if (IsHandleCreated && Width != renderedWidth) Render(); }
    }

    /// <summary>띄어쓰기에서만 줄이 바뀌는 글.</summary>
    sealed class WordLabel : Label
    {
        public override Size GetPreferredSize(Size proposed)
        {
            int width = proposed.Width > 1 ? proposed.Width : int.MaxValue;
            return WordWrap.Measure(WordWrap.Fit(Text, Font, width), Font) + Padding.Size;
        }
        protected override void OnPaint(PaintEventArgs e) => WordWrap.Draw(e.Graphics, WordWrap.Fit(Text, Font, ClientSize.Width), Font, ClientRectangle, ForeColor);
        protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); Invalidate(); }
    }
}
