using System;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using Xunit;

namespace FrameDropChecker.Tests
{
    public sealed class WordWrapTests
    {
        const string Text = "배그를 하는 동안 이 프로그램은 꺼져 있고, Windows에 원래 있는 기능이 기록합니다. 배그를 끈 뒤 다시 열면 원인과 해결 방법이 나옵니다.\n\n• 다음 문단은 그대로 이어지지 않아야 합니다.";
        static readonly Font Font = new Font("Malgun Gothic", 10.5f);

        [Theory, InlineData(150), InlineData(300), InlineData(520)] public void 띄어쓰기에서만_줄을_바꾼다(int width)
        {
            var lines = WordWrap.Fit(Text, Font, width).Split('\n');
            Assert.Equal(Text.Split(' ', '\n'), lines.SelectMany(x => x.Split(' '))); Assert.All(lines, x => Assert.True(WordWrap.Measure(x, Font).Width <= width));
        }

        [Fact] public void 폭보다_긴_단어는_그대로_둔다() => Assert.Equal("가\nC:\\아주\\긴\\경로\\파일.csv\n나", WordWrap.Fit("가 C:\\아주\\긴\\경로\\파일.csv 나", Font, 40));

        [Fact] public void 결과_글도_폭이_바뀔_때마다_단어를_지킨다()
        {
            Exception error = null;
            var thread = new Thread(() =>
            {
                try
                {
                    using (var form = new Form())
                    using (var box = new WordBox { Font = Font, ReadOnly = true, BorderStyle = BorderStyle.None, Height = 400 })
                    {
                        form.Controls.Add(box); var handle = box.Handle; box.Reset(Text);
                        foreach (int width in new[] { 520, 170, 301, 230, 520 })
                        {
                            box.Width = width; box.Render();
                            string now = box.Text; Assert.Equal(Text.Split(' ', '\n').Where(x => x != ""), now.Split(' ', '\n').Where(x => x != ""));
                            for (int line = 1, first; (first = box.GetFirstCharIndexFromLine(line)) > 0; line++) Assert.True(first >= now.Length || char.IsWhiteSpace(now[first - 1]), $"{width}: {now.Substring(Math.Max(0, first - 5), 5)}|");
                        }
                    }
                }
                catch (Exception e) { error = e; }
            });
            thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
            Assert.Null(error);
        }
    }
}
