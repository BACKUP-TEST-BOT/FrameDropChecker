using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using Xunit;

namespace FrameDropChecker.Tests
{
    public sealed class FrameChartTests
    {
        static readonly DateTime Start = new DateTime(2026, 1, 1, 20, 0, 0);
        static List<Sample> Play(int seconds, Func<int, double> fps) => Enumerable.Range(0, seconds).Select(i => new Sample { Time = Start.AddSeconds(i), Game = true, Foreground = true, Fps = fps(i), WorstMs = 1000 / fps(i), Gpu = 50 }).ToList();

        [Fact] public void 분석한_경기_구간만_그래프에_넘긴다()
        {
            var all = Play(400, i => 200 + i % 5);
            for (int i = 0; i < 40; i++) all[i].Fps = 60;                  // 로비
            for (int i = 40; i < 52; i++) all[i].Fps = 1;                  // 불러오기
            for (int i = 200; i < 220; i++) all[i].Fps = 90;               // 급락
            var result = DipAnalyzer.Analyze(all, null);
            Assert.True(result.Usable);
            Assert.DoesNotContain(all[10], result.Play); Assert.DoesNotContain(all[45], result.Play); Assert.Contains(all[210], result.Play); Assert.Contains(all[399], result.Play);
            Assert.Equal(result.Play.OrderBy(s => s.Time), result.Play);
        }

        [Theory, InlineData(100, 700), InlineData(1300, 700), InlineData(10800, 300)] public void 선은_그림_안에_있고_최저값을_잃지_않는다(int seconds, int width)
        {
            var play = Play(seconds, i => i == seconds / 2 ? 20 : i == 3 ? 5000 : 200);
            var area = new RectangleF(0, 10, width, 100);
            var line = FrameChart.Line(play, 0, seconds - 1, 220, area);
            Assert.All(line, p => { Assert.InRange(p.X, 0, width); Assert.InRange(p.Y, 10, 110); });
            Assert.Equal(110 - 100 * 20 / 220f, line.Max(p => p.Y), 1);
            Assert.True(line.Count <= width * 2 + 2);
            Assert.Equal(0, line[0].X, 1); Assert.Equal(width, line.Last().X, 1);
        }

        [Fact] public void 한_점뿐이어도_죽지_않는다() => Assert.Single(FrameChart.Line(Play(1, i => 100), 0, 0, 200, new RectangleF(0, 0, 100, 100)));

        // 평소 값(중앙값)보다 급락 기준(상위 20% 지점의 70%)이 높아서, 얕은 급락이 둘 사이에 들 수 있다.
        [Fact] public void 얕은_급락도_멈춤이_아니라_프레임을_적는다()
        {
            var all = Play(600, i => i % 4 == 0 ? 220 : 180 + i % 7);
            for (int i = 300; i < 306; i++) { all[i].Fps = 140; all[i].WorstMs = 7.5; }
            var result = DipAnalyzer.Analyze(all, null);
            var dip = Assert.Single(result.Events);
            Assert.True(dip.LowestFps > result.NormalFps * 0.7);
            Assert.Equal("140", FrameChart.Label(dip));
        }

        [Fact] public void 프레임은_그대로인데_멈추면_멈춘_시간을_적는다()
        {
            var all = Play(600, i => 180 + i % 5);
            all[300].WorstMs = 440;
            var result = DipAnalyzer.Analyze(all, null);
            Assert.Equal("0.4초 멈춤", FrameChart.Label(Assert.Single(result.Events)));
            Assert.Contains("가장 긴 멈춤 0.4초.", DipAnalyzer.Describe(result, new List<Finding>())[0].Evidence);
            // 마우스를 쓰지 않아도 시각과 원인을 들을 수 있다.
            using (var chart = new FrameChart()) { chart.Show(result); Assert.Contains("20:05:00 0.4초 멈춤 " + DipAnalyzer.CauseName(result.Events[0].Cause), chart.AccessibleName); }
        }

        [Fact] public void 평소_프레임이_0이어도_그리다_죽지_않는다()
        {
            using (var chart = new FrameChart { Size = new Size(800, 300) })
            using (var image = new Bitmap(800, 300))
            using (var g = Graphics.FromImage(image))
            {
                chart.Show(new SessionResult { Usable = true, NormalFps = 0, Play = Play(100, i => 0) });
                // DrawToBitmap은 그리다 난 오류를 시험까지 넘기지 않으므로 직접 부른다.
                typeof(FrameChart).GetMethod("OnPaint", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(chart, new object[] { new PaintEventArgs(g, new Rectangle(0, 0, 800, 300)) });
            }
        }

        [Fact] public void 글꼴은_프로그램_안에서_불러온다() { using (Theme.Font(12)) Assert.True(Theme.FontLoaded); }

        [Theory, InlineData(182, new[] { 60, 120 }), InlineData(60, new[] { 20, 40 }), InlineData(300, new[] { 100, 200 }), InlineData(30, new[] { 10, 20 })] public void 눈금은_평소_프레임_아래에_몇_줄만_긋는다(double normal, int[] expected) =>
            Assert.Equal(expected, FrameChart.GridLines(normal));

        [Theory, InlineData(90, 1), InlineData(1320, 5), InlineData(10800, 30)] public void 시간_눈금은_여섯_개를_넘지_않는다(int seconds, int minutes)
        { Assert.Equal(minutes, FrameChart.MinuteStep(seconds)); Assert.True(seconds / 60 / minutes <= 6); }
    }
}
