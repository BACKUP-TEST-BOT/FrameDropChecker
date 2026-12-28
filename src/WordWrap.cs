using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace FrameDropChecker
{
    /// <summary>Windows는 한글을 글자 사이 아무 데서나 줄을 바꾸므로, 띄어쓰기에서만 바뀌게 한다.</summary>
    static class WordWrap
    {
        const TextFormatFlags Flags = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

        /// <summary>폭에 맞춰 띄어쓰기 자리에 줄바꿈을 넣는다. 폭보다 긴 단어(경로, 프로그램 이름)만 단어 안에서 나눈다.</summary>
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
                    while (line.Length > 1 && !(line.Length == 2 && char.IsSurrogatePair(line, 0)) && line.IndexOf(' ') < 0 && Measure(line, font).Width > width)
                    {
                        int cut = Cut(line, font, width);
                        lines.Add(line.Substring(0, cut)); line = line.Substring(cut);
                    }
                }
                lines.Add(line);
            }
            return string.Join("\n", lines);
        }

        // 폭에 들어가는 만큼 자르되, 그 안에 구분 기호가 있으면 그 뒤에서 자른다.
        static int Cut(string word, Font font, int width)
        {
            int cut = 1, over = word.Length;
            while (over - cut > 1) { int middle = (cut + over) / 2; if (Measure(word.Substring(0, middle), font).Width > width) over = middle; else cut = middle; }
            int mark = word.LastIndexOfAny(new[] { '.', '\\', '/', '-', '_' }, cut - 1) + 1;
            if (mark > cut / 2) return mark;
            // 그림 문자는 두 칸이 한 글자이므로 그 사이를 자르지 않는다.
            return !char.IsLowSurrogate(word[cut]) ? cut : cut > 1 ? cut - 1 : 2;
        }

        // Graphics 없이 재면 NoPadding이 무시되어 실제로 그리는 폭보다 넓게 나온다.
        [ThreadStatic] static Graphics screen;
        public static Size Measure(string text, Font font) => TextRenderer.MeasureText(screen ?? (screen = Graphics.FromHwnd(IntPtr.Zero)), text, font, new Size(int.MaxValue, int.MaxValue), Flags);
        public static void Draw(Graphics g, string text, Font font, Rectangle area, Color color) => TextRenderer.DrawText(g, text, font, area, color, Flags);
    }

    /// <summary>띄어쓰기에서만 줄이 바뀌는 글.</summary>
    sealed class WordLabel : Label
    {
        /// <summary>글꼴 높이에 대한 줄 간격.</summary>
        public float Leading = 1;
        int LineHeight => (int)Math.Round(Font.Height * Leading);

        public WordLabel() { UseMnemonic = false; }

        public override Size GetPreferredSize(Size proposed)
        {
            int width = proposed.Width > 1 ? proposed.Width : int.MaxValue;
            var lines = WordWrap.Fit(Text, Font, width).Split('\n');
            return new Size(lines.Max(x => WordWrap.Measure(x, Font).Width), LineHeight * lines.Length) + Padding.Size;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            int y = (LineHeight - Font.Height) / 2;
            foreach (string line in WordWrap.Fit(Text, Font, ClientSize.Width).Split('\n')) { WordWrap.Draw(e.Graphics, line, Font, new Rectangle(0, y, ClientSize.Width, Font.Height), ForeColor); y += LineHeight; }
        }

        protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); Invalidate(); }
    }
}
