using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace FrameDropChecker.Tests
{
    public class DipAnalyzerTests
    {
        static readonly DateTime Start = new DateTime(2026, 12, 28, 21, 0, 0);

        // 평소에는 290~300 사이를 오가는 정상 경기 기록
        static List<Sample> Match(int seconds) => Enumerable.Range(0, seconds).Select(i => new Sample
        {
            Time = Start.AddSeconds(i), Game = true, Foreground = true, Fps = 290 + i % 11, WorstMs = 8, Gpu = 70, CoreMax = 80, CpuTotal = 45, CpuPerformance = 130, CpuLimit = 100,
            OtherCpu = 4, TopProgram = "Discord", TopCpu = 2, DriverTime = 1, VideoMemoryMB = 6000, MemoryFreeMB = 8000, CommitPercent = 50, PagesIn = 5, DiskReadMs = 1, DiskReadMBs = 2
        }).ToList();

        static void Dip(List<Sample> all, int from, int count, Action<Sample> change = null, double fps = 90)
        { for (int i = from; i < from + count; i++) { all[i].Fps = fps + i % 7; all[i].WorstMs = 25; change?.Invoke(all[i]); } }

        static SessionResult Run(List<Sample> all) => DipAnalyzer.Analyze(all, 12000);

        [Fact] public void 정상_기록에서는_급락이_없다()
        {
            var r = Run(Match(300));
            Assert.True(r.Usable); Assert.Empty(r.Events); Assert.InRange(r.NormalFps.Value, 290, 300);
            Assert.Equal(Level.Good, DipAnalyzer.Describe(r, new Finding[0]).Single().Level);
        }

        [Theory, InlineData(144, true), InlineData(280, false), InlineData(0, false)]
        public void 기록한_프레임이_모니터보다_높을_때만_제한을_권한다(int hz, bool expected)
        {
            var f = DipAnalyzer.FrameLimit(Run(Match(300)), hz);
            Assert.Equal(expected, f != null);
            if (expected) { Assert.Equal(Level.Info, f.Level); Assert.Contains("144", f.Todo); }
        }

        [Fact] public void 경기_기록이_없으면_프레임_제한을_말하지_않는다() => Assert.Null(DipAnalyzer.FrameLimit(new SessionResult(), 144));

        // 다른 프로그램이 늘 27%를 쓰는 PC에서, 급락한 순간에 훨씬 더 쓰면 그것이 원인이다.
        [Theory, InlineData(68, "background"), InlineData(33, "cpu")] public void 평소에도_다른_프로그램이_바쁜_PC에서는_더_치솟았는지로_가린다(double other, string cause)
        {
            var all = Match(300); foreach (var s in all) { s.OtherCpu = 27; s.Gpu = 45; }
            Dip(all, 100, 8, s => { s.OtherCpu = other; s.TopProgram = "TestLoad"; s.TopCpu = 32; });
            var e = Assert.Single(Run(all).Events);
            Assert.Equal(cause, e.Cause); Assert.Equal(cause == "background" ? "TestLoad" : null, e.Program);
        }

        [Fact] public void 다른_프로그램이_평소에도_자주_치솟으면_원인으로_보지_않는다()
        {
            var all = Match(300); for (int i = 0; i < all.Count; i++) { all[i].OtherCpu = i % 20 < 11 ? 20 : 60; all[i].Gpu = 45; }
            Dip(all, 100, 4, s => s.OtherCpu = 60);
            Assert.Equal("cpu", Assert.Single(Run(all).Events).Cause);
        }

        // 실제로 PC를 쓰면서 잰 기록과 같은 모양: 평소에도 다섯 번에 한 번은 치솟지만 급락 때는 세 번에 두 번이다.
        [Fact] public void 평소에_가끔_치솟아도_급락_때_훨씬_잦으면_다른_프로그램이_원인이다()
        {
            var all = Match(300); for (int i = 0; i < all.Count; i++) { all[i].OtherCpu = i % 14 < 3 ? 60 : 24; all[i].Gpu = 45; }
            var load = new[] { 59, 45, 67, 76, 69, 94, 77, 46, 44 }; int k = 0;
            Dip(all, 100, load.Length, s => { s.OtherCpu = load[k++]; s.TopProgram = "TestLoad"; s.TopCpu = 32; });
            var e = Assert.Single(Run(all).Events);
            Assert.Equal("background", e.Cause); Assert.Equal("TestLoad", e.Program);
        }

        // 1~2초는 평소의 튐과 우연히 겹치기 쉽다. 112번째 초는 평소에도 튀는 때다.
        [Theory, InlineData(1), InlineData(2)] public void 짧은_급락이_평소의_튐과_겹친_것은_다른_프로그램_탓이_아니다(int seconds)
        {
            var all = Match(300); for (int i = 0; i < all.Count; i++) { all[i].OtherCpu = i % 14 < 3 ? 60 : 24; all[i].Gpu = 45; }
            Dip(all, 112, seconds);
            Assert.Equal("cpu", Assert.Single(Run(all).Events).Cause);
        }

        [Theory, InlineData("driver"), InlineData("video-memory")] public void 늘_바쁜_PC에서도_더_뚜렷한_원인을_먼저_본다(string cause)
        {
            var all = Match(300); foreach (var s in all) { s.OtherCpu = 27; s.Gpu = 45; }
            Dip(all, 100, 8, s => { s.OtherCpu = 63; if (cause == "driver") s.DriverTime = 20; else s.VideoMemoryMB = 11900; });
            Assert.Equal(cause, Assert.Single(Run(all).Events).Cause);
        }

        [Fact] public void 그래픽카드가_꽉_차서_배그가_덜_쓴_CPU는_다른_프로그램_탓이_아니다()
        {
            var all = Match(300); foreach (var s in all) s.OtherCpu = 27;
            Dip(all, 100, 8, s => { s.OtherCpu = 63; s.Gpu = 99; });
            Assert.Equal("gpu", Assert.Single(Run(all).Events).Cause);
        }

        [Fact] public void 그래픽카드가_놀면서_떨어지면_CPU_쪽이다()
        {
            var all = Match(300); Dip(all, 100, 20, s => s.Gpu = 45);
            var e = Assert.Single(Run(all).Events);
            Assert.Equal("cpu", e.Cause); Assert.Equal(20, e.Seconds); Assert.Equal(Start.AddSeconds(100), e.Start); Assert.InRange(e.LowestFps, 90, 97);
        }

        public static IEnumerable<object[]> CauseCases() => new (string, Action<Sample>)[]
        {
            ("gpu", s => s.Gpu = 99), ("mixed", s => s.Gpu = 90), ("unknown", s => s.Gpu = null), ("cpu-throttle", s => s.CpuLimit = 60), ("memory", s => s.MemoryFreeMB = 400),
            ("gpu-heat", s => s.GpuHot = true), ("gpu-power", s => s.GpuPowerCut = true), ("disk", s => s.DiskReadMs = 80), ("background", s => { s.OtherCpu = 40; s.TopProgram = "MsMpEng"; s.TopCpu = 35; }), ("driver", s => s.DriverTime = 12), ("video-memory", s => s.VideoMemoryMB = 11900)
        }.Select(x => new object[] { x.Item1, x.Item2 });

        [Theory, MemberData(nameof(CauseCases))] public void 급락_순간에만_나타난_변화를_원인으로_고른다(string expected, Action<Sample> change)
        { var all = Match(300); Dip(all, 100, 15, change); Assert.Equal(expected, Assert.Single(Run(all).Events).Cause); }

        [Fact] public void 평소에도_똑같은_현상은_원인으로_보지_않는다()
        { var all = Match(300); foreach (var s in all) s.VideoMemoryMB = 11900; Dip(all, 100, 15, s => s.Gpu = 40); Assert.Equal("cpu", Run(all).MainCause); }

        [Fact] public void 작은_읽기_한_번이_늦은_것은_저장장치_문제가_아니다()
        { var all = Match(300); Dip(all, 100, 3, s => { s.DiskReadMs = 90; s.DiskReadMBs = 0.01; s.Gpu = 45; }); Assert.Equal("cpu", Run(all).MainCause); }

        [Fact] public void 로딩_뒤에_이어지는_긴_급락을_놓치지_않는다()
        {
            // 로비 60초 → 불러오기 15초 → 대기 섬과 비행기에서 100대 200초 → 평소 600초 → 교전 급락 20초 → 바로 로비
            var all = Match(955); for (int i = 0; i < 60; i++) all[i].Fps = 60; for (int i = 60; i < 75; i++) { all[i].Fps = 0; all[i].WorstMs = null; } Dip(all, 75, 200, s => s.Gpu = 45, 105); Dip(all, 875, 20, s => s.Gpu = 45, 70); for (int i = 895; i < 955; i++) all[i].Fps = 60;
            var r = Run(all); Assert.Equal(2, r.Events.Count); Assert.InRange(r.Events[0].Seconds, 165, 175); Assert.InRange(r.Events[1].Seconds, 13, 20); Assert.Equal("cpu", r.MainCause);
        }

        [Fact] public void 로비_60프레임은_급락이_아니다()
        {
            var all = Match(400);
            for (int i = 0; i < 100; i++) { all[i].Fps = 60 + i % 2; all[i].WorstMs = 17; }
            Assert.Empty(Run(all).Events);
        }

        // 시작 화면부터 (길이, 프레임) 순서로 이어 붙인 기록. 첫 10초는 게임을 켜기 전이다.
        static List<Sample> Evening(params (int Seconds, double Fps)[] parts)
        {
            var all = Match(10 + parts.Sum(p => p.Seconds)); int at = 0;
            for (; at < 10; at++) { all[at].Game = all[at].Foreground = false; all[at].Fps = null; }
            foreach (var p in parts) for (int k = 0; k < p.Seconds; k++, at++) { all[at].Fps = p.Fps + (p.Fps < 5 ? 0 : p.Fps == 60 ? k % 2 : k % 9 - 4); if (p.Fps < 5) all[at].WorstMs = 900; }
            return all;
        }

        [Theory, InlineData(12), InlineData(25), InlineData(39), InlineData(90)] public void 시작_화면과_짧은_로비와_불러오기는_급락이_아니다(int lobby)
        {
            var all = Evening((20, 30), (15, 100), (60, 60), (6, 2), (25, 45), (400, 290), (5, 2), (lobby, 60), (6, 2), (25, 45), (400, 290), (8, 2), (15, 60));
            var r = Run(all); Assert.True(r.Usable); Assert.Empty(r.Events); Assert.InRange(r.NormalFps.Value, 285, 295);
        }

        [Fact] public void 고정된_로고_영상_뒤의_접속_화면도_급락이_아니다()
        {
            foreach (var boot in new[] { new[] { (40, 30.0), (40, 120.0) }, new[] { (10, 60.0), (80, 120.0) }, new[] { (25, 60.0), (30, 90.0) } })
                Assert.Empty(Run(Evening(boot.Concat(new[] { (60, 60.0), (10, 2.0), (400, 290.0) }).ToArray())).Events);
            // 1분이 되기 전에 로비를 떠나 경기로 들어간 경우
            Assert.Empty(Run(Evening((20, 120), (35, 60), (5, 2), (10, 40), (400, 290))).Events);
        }

        [Theory, InlineData(400, 220), InlineData(290, 100)] public void 빠른_화면이_일부뿐이면_급락으로_몰지_않고_알린다(double fast, double slow)
        {
            var all = Match(600); for (int i = 0; i < 600; i++) all[i].Fps = (i % 100 < 13 ? fast : slow) + i % 5;
            var r = Run(all); Assert.Empty(r.Events); var f = DipAnalyzer.Describe(r, new Finding[0]).Single(); Assert.Equal(Level.Info, f.Level); Assert.Contains("전체적으로 낮", f.Title);
        }

        [Fact] public void 시작_화면을_빼도_경기의_급락은_남는다()
        {
            var all = Evening((40, 40), (60, 60), (6, 2), (400, 290), (20, 95), (200, 290), (8, 2), (60, 60));
            Assert.Equal(20, Assert.Single(Run(all).Events).Seconds);
            // 로비를 보지 못한 기록에서도 켠 지 1분 뒤부터는 분석한다.
            Assert.Equal(20, Assert.Single(Run(Evening((40, 40), (400, 290), (20, 95), (200, 290))).Events).Seconds);
        }

        [Fact] public void 로비에_오래_있었어도_경기의_급락을_찾는다()
        { var r = Run(Evening((1500, 60), (6, 2), (120, 290), (10, 95), (60, 290))); Assert.Equal(10, Assert.Single(r.Events).Seconds); Assert.InRange(r.NormalFps.Value, 285, 295); }

        [Fact] public void 오래_고정된_구간은_뺐다고_알린다()
        { var all = Match(400); for (int i = 200; i < 245; i++) all[i].Fps = 60 + i % 2; var r = Run(all); Assert.Empty(r.Events); Assert.InRange(r.LobbySeconds, 44, 46); Assert.Contains("프레임 제한", ReportWriter.Build(new SystemFacts(), new Finding[0], all, r)); }

        [Fact] public void 경기_중_60_근처로_흔들리면_급락이다()
        {
            var all = Match(300); double[] fps = { 95, 60, 48, 71, 55, 82, 50, 66, 90, 58 };
            for (int i = 0; i < 10; i++) { all[100 + i].Fps = fps[i]; all[100 + i].WorstMs = 40; }
            var e = Assert.Single(Run(all).Events); Assert.Equal(48, e.LowestFps); Assert.Equal(10, e.Seconds);
        }

        [Fact] public void 화면이_멈춘_긴_구간은_로딩으로_뺀다()
        { var all = Match(300); for (int i = 0; i < 90; i++) all[i].Fps = 60; for (int i = 100; i < 108; i++) { all[i].Fps = 1; all[i].WorstMs = 900; } var r = Run(all); Assert.Empty(r.Events); Assert.Equal(1, r.LoadingSkipped); }

        [Fact] public void 다른_창으로_바꾼_구간은_뺀다()
        { var all = Match(300); for (int i = 100; i < 110; i++) { all[i].Foreground = false; all[i].Fps = 20; } all[110].Fps = 100; Assert.Empty(Run(all).Events); }

        [Theory, InlineData(0.55), InlineData(0.7)] public void 급락이_경기의_대부분이어도_놓치지_않는다(double share)
        {
            var all = Match(600); for (int m = 0; m < 600; m += 60) Dip(all, m, (int)(60 * share), s => s.Gpu = 45);
            var r = Run(all); Assert.InRange(r.NormalFps.Value, 285, 300); Assert.Equal(10, r.Events.Count); Assert.Equal("cpu", r.MainCause);
        }

        [Fact] public void 경기_한가운데의_긴_멈춤은_렉이다()
        { var all = Match(400); for (int i = 200; i < 206; i++) { all[i].Fps = 1; all[i].WorstMs = 900; } var r = Run(all); Assert.Equal(6, Assert.Single(r.Events).Seconds); Assert.Equal(0, r.LoadingSkipped); }

        [Theory, InlineData(60, 10), InlineData(60, 15), InlineData(30, 12)] public void 경기_중_낮은_값에_묶인_구간은_로비가_아니다(double fps, int seconds)
        { var all = Match(400); for (int i = 200; i < 200 + seconds; i++) all[i].Fps = fps + i % 2; Assert.Equal(seconds, Assert.Single(Run(all).Events).Seconds); }

        [Fact] public void 주사율_144_고정에서_100으로_떨어져도_잡는다()
        { var all = Match(300); foreach (var s in all) s.Fps = 144; for (int i = 100; i < 130; i++) all[i].Fps = 97 + i % 4; Assert.Equal(30, Assert.Single(Run(all).Events).Seconds); }

        [Fact] public void 시계가_뒤로_가도_길이가_음수가_되지_않는다()
        { var all = Match(500); Dip(all, 395, 5); Dip(all, 400, 5); for (int i = 400; i < 500; i++) all[i].Time = all[i].Time.AddHours(-1); Assert.All(Run(all).Events, e => Assert.InRange(e.Seconds, 1, 10)); }

        [Fact] public void 백신이_원인이면_끄라고_하지_않는다()
        { var all = Match(300); Dip(all, 100, 15, s => { s.OtherCpu = 40; s.TopProgram = "MsMpEng"; s.TopCpu = 35; }); Assert.Contains("끄지 말고", DipAnalyzer.Describe(Run(all), new Finding[0])[0].Todo); }

        static string Background(params string[] programs)
        {
            var all = Match(300 + programs.Length * 60);
            for (int i = 0; i < programs.Length; i++) { string p = programs[i]; Dip(all, 100 + i * 60, 15, s => { s.OtherCpu = 40; s.TopProgram = p; s.TopCpu = 35; }); }
            return DipAnalyzer.Describe(Run(all), new Finding[0]).Single(f => f.Id == "cause-background").Todo;
        }

        [Theory, InlineData("BEService"), InlineData("BEService_pubg"), InlineData("beservice_enlisted"), InlineData("EasyAntiCheat_EOS"), InlineData("zksvc"), InlineData("vgc")]
        public void 게임_보안_프로그램은_끄라고_하지_않는다(string program) => Assert.Contains("끄거나 지우지 마세요", Background(program));
        [Fact] public void 여러_프로그램에_섞여_있어도_게임_보안_프로그램을_지킨다() => Assert.Contains("끄거나 지우지 마세요", Background("chrome", "Discord", "OneDrive", "BEService"));
        [Theory, InlineData("ASDSvc"), InlineData("nosstarter.npe"), InlineData("touchennxkey")]
        public void 은행_보안_프로그램은_끄라고_하지_않는다(string program)
        {
            Assert.StartsWith("보안 프로그램은 끄지 마세요.", Background(program));
            Assert.StartsWith("보안 프로그램은 끄지 마세요.", Background("chrome", program));
            var facts = new SystemFacts(); facts.Programs.Add(program);
            Assert.Equal("끄지 마세요.", FactRules.Evaluate(facts).Single(x => x.Id == "programs").Todo);
        }

        [Fact] public void 모르는_프로그램은_끄지_말라고_한다() => Assert.Contains("모르는 프로그램이면 끄지 마세요", Background("System"));

        [Fact] public void 순간_멈춤도_잡는다()
        { var all = Match(300); all[150].WorstMs = 350; all[150].Fps = 200; var e = Assert.Single(Run(all).Events); Assert.Equal(350, e.WorstMs); Assert.Equal(1, e.Seconds); }

        [Fact] public void 육십으로_고정한_PC도_분석한다()
        { var all = Match(300); foreach (var s in all) s.Fps = 60; Dip(all, 100, 10, s => s.Gpu = 99, 20); var r = Run(all); Assert.True(r.Usable); Assert.Equal("gpu", r.MainCause); }

        [Fact] public void 기록이_없거나_짧으면_이유를_알린다()
        {
            Assert.Contains("켜지지", Run(new List<Sample>()).Problem);
            Assert.Contains("초뿐", Run(Match(30)).Problem);
            var none = Match(100); none.ForEach(s => s.Fps = null); Assert.Contains("읽지 못", Run(none).Problem);
            var zero = Match(100); zero.ForEach(s => s.Fps = 0); Assert.Contains("찾지 못", Run(zero).Problem);
            foreach (var bad in new[] { none, zero }) Assert.Equal(Level.Unknown, DipAnalyzer.Describe(Run(bad), new Finding[0]).Single().Level);
        }

        [Fact] public void 값이_모두_비어도_멈추지_않는다()
        { var all = Enumerable.Range(0, 200).Select(i => new Sample { Time = Start.AddSeconds(i), Game = true, Foreground = true, Fps = i > 100 && i < 110 ? 40 + i % 5 : 200 }).ToList(); Assert.Equal("unknown", Run(all).MainCause); }

        static List<Finding> Hardware(Action<Sample> all, Action<Sample> some = null) { var list = Match(300); foreach (var s in list) all(s); foreach (var s in list.Skip(100).Take(60)) some?.Invoke(s); return DipAnalyzer.DescribeHardware(list); }

        [Fact] public void 그래픽카드가_뜨거워_느려지면_급락이_없어도_알린다()
        { var x = Hardware(s => { s.GpuTemp = 70; s.GpuHot = false; }, s => { s.GpuTemp = 88; s.GpuHot = true; }).Single(f => f.Id == "gpu-heat"); Assert.Equal(Level.Critical, x.Level); Assert.Contains("88도", x.Evidence); }

        [Fact] public void 전력이_끊겨_느려지면_케이블과_파워를_알린다()
        { var x = Hardware(s => { s.GpuTemp = 60; s.GpuPowerCut = false; }, s => s.GpuPowerCut = true).Single(f => f.Id == "gpu-power"); Assert.Equal(Level.Critical, x.Level); Assert.Contains("파워", x.Todo); }

        [Fact] public void 온도와_전력이_정상이면_값을_보여_준다()
        { var x = Hardware(s => { s.GpuTemp = 65; s.GpuHot = false; s.GpuPowerCut = false; s.GpuPowerPercent = 80; }).Single(f => f.Id == "gpu-sensor"); Assert.Equal(Level.Good, x.Level); Assert.Contains("65도", x.Evidence); Assert.Contains("80%", x.Evidence); }

        [Fact] public void 온도_기록이_없으면_정상이라고_하지_않는다() => Assert.Equal(Level.Unknown, Hardware(s => { }).Single(f => f.Id == "gpu-sensor").Level);
        [Fact] public void 게임_중_CPU가_계속_느려져_있으면_알린다() => Assert.Equal(Level.Warning, Hardware(s => { }, s => s.CpuLimit = 70).Single(f => f.Id == "cpu-speed").Level);
        [Fact] public void 게임을_하지_않은_기록으로_부품을_판단하지_않는다() => Assert.Empty(DipAnalyzer.DescribeHardware(new List<Sample> { new Sample { GpuTemp = 95, GpuHot = true } }));

        static Finding Memory(Action<Sample> change, params Finding[] facts) { var all = Match(300); Dip(all, 100, 15, change); return DipAnalyzer.Describe(Run(all), facts)[0]; }

        [Fact] public void 메모리가_모자라면_남은_양과_많이_쓴_프로그램을_알린다()
        {
            var x = Memory(s => { s.MemoryFreeMB = 400; s.GameMemoryMB = 9216; s.TopMemoryProgram = "chrome"; s.TopMemoryMB = 5120; });
            Assert.Contains("400MB", x.Evidence); Assert.Contains("배그 9.0GB", x.Evidence); Assert.Contains("chrome 5.0GB", x.Evidence); Assert.Contains("32GB", x.Todo);
        }

        [Fact] public void 메모리가_넉넉한_PC에는_늘리라고_하지_않는다() => Assert.DoesNotContain("늘리", Memory(s => s.MemoryFreeMB = 400, new Finding(Level.Good, "memory-size", "", "")).Todo);
        [Fact] public void 가상_메모리_한도에_걸리면_그_설정을_알려_준다() => Assert.Contains("가상 메모리", Memory(s => s.CommitPercent = 97).Todo);
        [Fact] public void CPU_한계를_메모리_부족으로_오해하지_않게_쓴다() => Assert.Contains("메모리 용량 부족은 아님", DipAnalyzer.CauseName("cpu"));
        [Fact] public void 원인을_모르면_드라이버_재설치를_권하지_않는다() => Assert.DoesNotContain("드라이버", Memory(s => s.Gpu = null).Todo);

        [Fact] public void CPU_한계이면_메모리_속도_해결책을_앞세운다()
        {
            var all = Match(300); Dip(all, 100, 15, s => s.Gpu = 45);
            var fact = new Finding(Level.Critical, "memory-speed", "메모리", "", "XMP를 켜세요.");
            var top = DipAnalyzer.Describe(Run(all), new[] { fact })[0];
            Assert.Equal(Level.Critical, top.Level); Assert.Contains("XMP를 켜세요.", top.Todo);
        }
    }
}
