using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Xunit;

namespace FrameDropChecker.Tests
{
    public class SampleBuilderTests
    {
        static readonly DateTime Start = new DateTime(2026, 12, 28, 21, 0, 0, DateTimeKind.Local).AddMilliseconds(700);
        const int Game = 100, Other = 200;
        static long At(double seconds) => Start.AddSeconds(seconds).ToFileTimeUtc();
        static KeyValuePair<string, double> V(string name, double value) => new KeyValuePair<string, double>(name, value);

        static List<CounterRow> Rows(int count, Action<int, CounterRow> change = null) => Enumerable.Range(0, count).Select(i =>
        {
            var row = new CounterRow { Time = Start.AddSeconds(i) };
            row.Values["core"] = new List<KeyValuePair<string, double>> { V("0,0", 60), V("0,1", 30), V("0,_Total", 45), V("_Total", 45) };
            row.Values["process"] = new List<KeyValuePair<string, double>> { V("TslGame", 300), V("chrome", 20), V("chrome#1", 20), V("Idle", 400), V("_Total", 800) };
            row.Values["gpu"] = new List<KeyValuePair<string, double>> { V("pid_100_luid_0_eng_0_engtype_3D", 50), V("pid_7_luid_0_eng_0_engtype_3D", 5), V("pid_7_luid_0_eng_1_engtype_3D", 9) };
            row.Values["latency"] = new List<KeyValuePair<string, double>> { V("0 C:", 0.5), V("1 D:", 0.002) }; row.Values["read"] = new List<KeyValuePair<string, double>> { V("1 D:", 1048576 * 3) };
            change?.Invoke(i, row); return row;
        }).ToList();

        static TraceData Trace(params (double From, double To, int Fps)[] parts)
        {
            var list = new List<long>();
            foreach (var p in parts) for (int k = 0; k < (p.To - p.From) * p.Fps; k++) list.Add(At(p.From + (k + 0.5) / p.Fps));
            return new TraceData { Presents = { [Game] = list, [Game + 1] = new List<long>() }, Runs = { (At(-1), At(1000), Game) }, Focus = { (At(-1), Game) } };
        }
        static readonly SystemFacts Facts = new SystemFacts { LogicalCores = 8, GamePath = @"D:\TslGame.exe" };

        [Fact] public void 프레임과_부하를_같은_구간으로_맞춘다()
        {
            // 기록 시각이 정각이 아니어도(0.7초) 5~6초에 함께 변한 프레임과 저장장치 값이 한 줄에 있어야 한다.
            var s = SampleBuilder.Build(Rows(11, (i, r) => { if (i == 6) r.Values["latency"][1] = V("1 D:", 0.09); }), Trace((0, 5, 200), (5, 6, 40), (6, 10, 200)), Facts, "TslGame");
            var slow = Assert.Single(s, x => x.DiskReadMs > 50); Assert.InRange(slow.Fps.Value, 39, 41); Assert.All(s.Where(x => x != slow), x => Assert.InRange(x.Fps.Value, 198, 202));
        }

        [Fact] public void 부하_값을_바르게_합친다()
        {
            var s = SampleBuilder.Build(Rows(3), Trace((0, 2, 100)), Facts, "TslGame")[0];
            Assert.Equal(37.5, s.GameCpu); Assert.Equal(7.5, s.OtherCpu); Assert.Equal("chrome", s.TopProgram); Assert.Equal(5, s.TopCpu); Assert.Equal(60, s.CoreMax); Assert.Equal(55, s.Gpu); Assert.Equal(2, s.DiskReadMs); Assert.Equal(3, s.DiskReadMBs);
        }

        [Fact] public void 프로그램별_메모리를_이름으로_합친다()
        {
            var rows = Rows(3, (i, r) => r.Values["memory"] = new List<KeyValuePair<string, double>> { V("TslGame", 8.0 * (1 << 30)), V("chrome", 1 << 30), V("chrome#1", 1 << 30), V("Discord", 1.5 * (1 << 30)), V("_Total", 20.0 * (1 << 30)) });
            var s = SampleBuilder.Build(rows, Trace((0, 2, 100)), Facts, "TslGame")[0];
            Assert.Equal(8192, s.GameMemoryMB); Assert.Equal("chrome", s.TopMemoryProgram); Assert.Equal(2048, s.TopMemoryMB);
        }

        [Fact] public void 프로세스_번호가_바뀌며_튄_값은_믿지_않는다()
        { var s = SampleBuilder.Build(Rows(3, (i, r) => r.Values["process"][2] = V("chrome#1", 90000)), Trace((0, 2, 100)), Facts, "TslGame")[0]; Assert.Equal(7.5, s.OtherCpu); Assert.Null(s.TopProgram); }

        [Fact] public void 드라이버가_쓴_시간은_다른_프로그램으로_세지_않는다()
        { var s = SampleBuilder.Build(Rows(3, (i, r) => { r.Values["core"][3] = V("_Total", 54); r.Values["dpc"] = new List<KeyValuePair<string, double>> { V("_Total", 9) }; r.Values["interrupt"] = new List<KeyValuePair<string, double>> { V("_Total", 3) }; }), Trace((0, 2, 100)), Facts, "TslGame")[0]; Assert.Equal(4.5, s.OtherCpu); Assert.Equal(12, s.DriverTime); }

        [Fact] public void 짧게_켰다_끈_실행은_게임_시간으로_세지_않는다()
        {
            var t = Trace((100, 110, 200)); t.Runs[0] = (At(100), At(1000), Game); t.Presents[50] = Enumerable.Range(0, 900).Select(k => At(k / 60.0)).ToList(); t.Runs.Add((At(-1), At(16), 50));
            var s = SampleBuilder.Build(Rows(111), t, Facts, "TslGame"); Assert.DoesNotContain(s, x => x.Game && x.Fps == 0); Assert.InRange(s.Count(x => x.Game), 10, 12);
        }

        [Fact] public void 화면_신호가_없으면_켜지지_않았다고_하지_않는다()
        { var s = SampleBuilder.Build(Rows(101), Trace(), Facts, "TslGame"); Assert.All(s, x => Assert.True(x.Game)); Assert.Contains("찾지 못", DipAnalyzer.Analyze(s, null).Problem); }

        [Theory, InlineData(-30), InlineData(-3600), InlineData(3600)] public void 기록_중에_시계가_바뀌어도_프레임과_맞춘다(int jump)
        {
            var s = SampleBuilder.Build(Rows(101, (i, r) => { if (i >= 50) r.Time = r.Time.AddSeconds(jump); }), Trace((0, 100, 200)), Facts, "TslGame");
            Assert.Equal(100, s.Count); Assert.All(s, x => { Assert.True(x.Game); Assert.InRange(x.Fps.Value, 198, 202); });
        }

        [Fact] public void 정리에_실패해도_멈추지_않고_다음에_지운다()
        {
            string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "fdc-" + Guid.NewGuid().ToString("N")), inner = System.IO.Path.Combine(root, "a"); System.IO.Directory.CreateDirectory(inner);
            System.IO.File.WriteAllText(System.IO.Path.Combine(root, "state.json"), "{}"); var r = new WindowsRecorder(root); Assert.True(r.HasRecording);
            Assert.True(r.KeepForRetry()); Assert.False(r.KeepForRetry());
            using (System.IO.File.Create(System.IO.Path.Combine(inner, "events.etl"))) { Assert.False(r.DeleteFiles()); Assert.False(r.HasRecording); }
            Assert.True(r.DeleteFiles()); Assert.False(System.IO.Directory.Exists(root)); Assert.True(r.DeleteFiles());
        }

        [Fact] public void 준비_중에_닫힌_기록을_알아본다()
        {
            string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "fdc-" + Guid.NewGuid().ToString("N")); System.IO.Directory.CreateDirectory(root); var r = new WindowsRecorder(root); Assert.False(r.WasInterrupted);
            System.IO.File.WriteAllText(System.IO.Path.Combine(root, "preparing"), ""); Assert.True(r.WasInterrupted); Assert.False(r.HasRecording); Assert.True(r.DeleteFiles()); Assert.False(r.WasInterrupted);
        }

        [Fact] public void 드라이브를_모르면_저장장치를_판단하지_않는다() => Assert.All(SampleBuilder.Build(Rows(3), Trace((0, 2, 100)), new SystemFacts(), "TslGame"), s => Assert.Null(s.DiskReadMs));

        [Fact] public void 다른_창이_앞에_있던_시간을_구분한다()
        {
            var t = Trace((0, 10, 100)); t.Focus.Add((At(3.5), Other)); t.Focus.Add((At(6.5), Game));
            Assert.Equal(new[] { true, true, true, true, false, false, false, true, true, true }.Select((x, i) => i == 3 ? s4 : x), SampleBuilder.Build(Rows(11), t, Facts, "TslGame").Select(s => s.Foreground));
            t.Focus.Clear(); Assert.All(SampleBuilder.Build(Rows(11), t, Facts, "TslGame"), s => Assert.True(s.Foreground));
        }
        const bool s4 = false;

        [Fact] public void 게임이_꺼진_시간과_끊긴_기록을_구분한다()
        {
            var t = Trace((0, 5, 100)); t.Runs[0] = (At(-1), At(5), Game); var rows = Rows(11); rows.RemoveRange(7, 3); rows[7].Time = rows[7].Time.AddMinutes(5);
            var s = SampleBuilder.Build(rows, t, Facts, "TslGame"); Assert.Equal(6, s.Count); Assert.Equal(5, s.Count(x => x.Game)); Assert.Null(s[5].Fps);
            Assert.Empty(SampleBuilder.Build(new List<CounterRow>(), new TraceData(), Facts, "TslGame"));
        }

        [Theory, InlineData(@"\\PC\Process(chrome#1)\% Processor Time", "chrome#1"), InlineData(@"\\PC\Process(a(b))\% Processor Time", "a(b)"), InlineData(@"\\PC\Memory\Available MBytes", "")]
        public void 카운터_경로에서_이름을_꺼낸다(string path, string expected) => Assert.Equal(expected, PerformanceLog.InstanceOf(path));

        [Fact] public void 프로세스_시작_기록에서_게임을_알아본다()
        { byte[] B(string s) => Encoding.Unicode.GetBytes(s); Assert.True(GraphicsTrace.Contains(B(@"x\Device\Win64\tslgame.EXE" + "\0"), B(@"\TslGame.exe"))); Assert.False(GraphicsTrace.Contains(B(@"\TslGame_BE.exe"), B(@"\TslGame.exe"))); }

        [Fact] public void 이_PC의_카운터_이름을_모두_찾는다()
        { var paths = PerformanceLog.LocalPaths(); foreach (string key in new[] { "core", "process", "free", "latency" }) { Assert.Contains(key, paths.Keys); Assert.DoesNotContain(@"\\", paths[key]); } Assert.Contains("(*)", paths["process"]); if (paths.ContainsKey("gpu")) Assert.Contains("(*engtype_3D)", paths["gpu"]); }
    }
}
