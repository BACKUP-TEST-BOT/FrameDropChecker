using System;
using System.Drawing;
using System.Linq;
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

        [Theory, InlineData("Lenovo.Modern.ImController.PluginHost.CompanionApp"), InlineData("HKEY_USERS\\S-1-5-21-0-0-0-1001\\System\\GameConfigStore"), InlineData("가나다라마바사아자차카타파하가나다라마바사아자차카타파하")] public void 폭보다_긴_단어만_나누고_글자를_잃지_않는다(string word)
        {
            var lines = WordWrap.Fit("프로그램: " + word + " 사용.", Font, 150).Split('\n');
            Assert.All(lines, x => Assert.True(WordWrap.Measure(x, Font).Width <= 150));
            Assert.Equal("프로그램:" + word + "사용.", string.Concat(lines).Replace(" ", ""));
            Assert.Equal("프로그램:", lines[0]);
        }

        [Fact] public void 긴_이름은_구분_기호_뒤에서_나눈다() => Assert.EndsWith(".", WordWrap.Fit("Lenovo.Modern.ImController.PluginHost", Font, 150).Split('\n')[0]);

        [Theory, InlineData(1), InlineData(30), InlineData(47), InlineData(150)] public void 그림_문자를_반으로_나누지_않는다(int width)
        {
            string word = "a" + string.Concat(Enumerable.Repeat("\U0001F3AE", 20));
            var lines = WordWrap.Fit(word, Font, width).Split('\n');
            Assert.Equal(word, string.Concat(lines));
            Assert.All(lines, x => Assert.False(char.IsLowSurrogate(x[0])));
        }

        [Theory, InlineData(1), InlineData(3)] public void 아주_좁아도_끝난다(int width) => Assert.Equal("가나다", WordWrap.Fit("가나다", Font, width).Replace("\n", ""));

        [Fact] public void 표는_줄바꿈된_글에_높이를_맞춘다()
        {
            using (var grid = new Grid { ColumnCount = 2, RowCount = 2 })
            {
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100)); grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                WordLabel Add(string text, int column, int row) { var x = new WordLabel { Font = Font, Text = text, AutoSize = true, Dock = DockStyle.Fill, Margin = Padding.Empty }; grid.Controls.Add(x, column, row); return x; }
                var name = Add("짧은 제목", 0, 0); var first = Add(Text, 1, 0); var second = Add("해결 방법", 1, 1);
                grid.SetRowSpan(name, 2);
                Assert.Equal(first.GetPreferredSize(new Size(200, 0)).Height + second.GetPreferredSize(new Size(200, 0)).Height, grid.GetPreferredSize(new Size(300, 0)).Height);
                name.Text = string.Join("\n", Enumerable.Repeat("줄", 40));
                Assert.Equal(name.GetPreferredSize(new Size(100, 0)).Height, grid.GetPreferredSize(new Size(300, 0)).Height);
            }
        }

        [Theory, InlineData(1f), InlineData(1.5f)] public void 줄_수만큼_높이를_잡는다(float leading)
        {
            using (var label = new WordLabel { Font = Font, Text = Text, Leading = leading })
            {
                int one = (int)Math.Round(Font.Height * leading), lines = WordWrap.Fit(Text, Font, 200).Split('\n').Length;
                var size = label.GetPreferredSize(new Size(200, 0));
                Assert.Equal(one * lines, size.Height); Assert.InRange(size.Width, 1, 200); Assert.True(lines > 3);
            }
        }
    }
}
