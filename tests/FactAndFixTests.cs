using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Win32;
using Xunit;

namespace FrameDropChecker.Tests
{
    public class FactRulesTests
    {
        static SystemFacts Healthy() => new SystemFacts
        {
            CpuName = "AMD Ryzen 7 7800X3D", MemoryGB = 31.8, PageFileMB = 4096, UptimeDays = 1, DiskType = "SSD", DiskHealthy = true, DiskFreeGB = 300, DiskFreePercent = 40, GamePath = @"C:\Steam\TslGame.exe",
            Memory = { new MemoryStick { Speed = 6000, Rated = 6000, Type = 34 }, new MemoryStick { Speed = 6000, Rated = 6000, Type = 34 } }, Gpus = { new Gpu { Name = "RTX", Hz = 240, DriverDate = DateTime.Now } },
            PowerPlan = PowerPlan.HighPerformance, HighPerformanceExists = true, GameDvr = new RegistryState { Exists = true, Value = 0 }, HardwareErrors = new Dictionary<string, int>(), MemoryTestPassed = true, CpuLimitEvents = 0, GpuErrors = 0, DiskErrors = 0
        };
        static Level? Of(SystemFacts f, string id) => FactRules.Evaluate(f).FirstOrDefault(x => x.Id == id)?.Level;

        [Theory]
        [InlineData("F5-6000J3636F16G", 6000)] [InlineData("F4-3200C16-8GVK  ", 3200)] [InlineData("CMK32GX5M2B5600C36", 5600)] [InlineData("CMK16GX4M2B3200C16", 3200)]
        [InlineData("KF432C16BB/8", 3200)] [InlineData("KF560C36-16", 6000)] [InlineData("BL8G32C16U4B.8FE", 3200)] [InlineData("M378A1K43CB2-CTD", null)] [InlineData("", null)] [InlineData(null, null)]
        public void 메모리_제품명에서_정격_속도를_읽는다(string part, int? expected) => Assert.Equal(expected, FactRules.RatedMemorySpeed(part));

        [Fact] public void 정상_PC에는_문제가_없다() => Assert.DoesNotContain(FactRules.Evaluate(Healthy()), x => x.Level != Level.Good);

        [Fact] public void 문제가_있는_구성을_찾는다()
        {
            var f = Healthy(); f.Memory.RemoveAt(0); f.Memory[0].Speed = 4800; f.DiskType = "HDD"; f.HardwareErrors["CPU"] = 3; f.BackgroundCapture = new RegistryState { Exists = true, Value = 1 };
            Assert.Equal(Level.Critical, Of(f, "memory-speed")); Assert.Equal(Level.Critical, Of(f, "memory-single")); Assert.Equal(Level.Critical, Of(f, "disk-hdd")); Assert.Equal(Level.Critical, Of(f, "hardware-errors")); Assert.Equal(Level.Warning, Of(f, "capture"));
        }

        [Fact] public void 절반으로_보고된_메모리_속도는_정상이다() { var f = Healthy(); foreach (var m in f.Memory) m.Speed = 3000; Assert.Null(Of(f, "memory-speed")); }
        [Fact] public void 아무것도_읽지_못해도_확인_못_함으로_알린다() { var r = FactRules.Evaluate(new SystemFacts()); Assert.DoesNotContain(r, x => x.Level == Level.Critical || x.Level == Level.Warning); Assert.True(r.Count(x => x.Level == Level.Unknown) >= 6); }
    }

    public class SummaryTests
    {
        static Finding F(Level level, string id) => new Finding(level, id, id, "");
        static string[] Ids(params Finding[] all) => ReportWriter.Summary(ReportWriter.Sort(all)).Select(x => x.Id).ToArray();

        [Fact] public void 램_검사가_정상이면_결과_화면에도_보인다() =>
            Assert.Equal(new[] { "session", "memory-test" }, Ids(F(Level.Good, "disk"), F(Level.Good, "memory-test"), F(Level.Good, "session")));

        [Fact] public void 문제가_많아도_램_검사_오류는_빠지지_않는다()
        {
            var many = Enumerable.Range(1, 6).Select(i => F(Level.Critical, "p" + i)).ToList(); many.Add(F(Level.Critical, "memory-test"));
            Assert.Equal(new[] { "p1", "p2", "p3", "p4", "p5", "memory-test" }, Ids(many.ToArray()));
        }

        [Fact] public void 램_검사_오류를_두_번_보이지_않는다() => Assert.Equal(new[] { "memory-test", "session" }, Ids(F(Level.Critical, "memory-test"), F(Level.Good, "session")));
        [Theory, InlineData(true), InlineData(false)]
        public void 램_검사_결과에_검사한_날짜가_나온다(bool passed)
        {
            var f = new SystemFacts { MemoryTestPassed = passed, MemoryTestAt = new DateTime(2026, 3, 5, 23, 10, 0) };
            Assert.Contains("2026-03-05", FactRules.Evaluate(f).Single(x => x.Id == "memory-test").Evidence);
        }

        [Fact] public void 램을_검사한_적이_없으면_보이지_않는다() => Assert.Equal(new[] { "session" }, Ids(F(Level.Unknown, "memory-test"), F(Level.Good, "session")));
        [Fact] public void 문제가_없으면_참고_항목을_세_개까지_보인다() => Assert.Equal(new[] { "a", "b", "c" }, Ids(F(Level.Info, "a"), F(Level.Info, "b"), F(Level.Info, "c"), F(Level.Info, "d"), F(Level.Good, "disk")));
    }

    public class HardwareErrorTests
    {
        static Finding Check(string id, Action<SystemFacts> change) { var f = new SystemFacts(); change(f); return FactRules.Evaluate(f).Single(x => x.Id == id); }

        [Theory, InlineData(19, "CPU"), InlineData(18, "CPU"), InlineData(47, "메모리"), InlineData(46, "메모리"), InlineData(17, "PCIe 장치"), InlineData(1, "종류를 알 수 없는 부품")]
        public void 오류_번호로_부품을_가린다(int id, string part) => Assert.Equal(part, FactRules.HardwarePart(id));

        [Fact] public void 메모리_오류이면_램을_확인하라고_한다()
        { var x = Check("hardware-errors", f => f.HardwareErrors = new Dictionary<string, int> { ["메모리"] = 2, ["CPU"] = 1 }); Assert.Equal(Level.Critical, x.Level); Assert.Contains("메모리 2건", x.Evidence); Assert.Contains("CPU 1건", x.Evidence); Assert.Contains("램 검사", x.Todo); }

        [Fact] public void 바로잡힌_PCIe_오류만_있으면_덜_심각하게_알린다() => Assert.Equal(Level.Warning, Check("hardware-errors", f => f.HardwareErrors = new Dictionary<string, int> { ["PCIe 장치"] = 5 }).Level);
        [Fact] public void 램_검사에서_오류가_나오면_먼저_해결하게_한다() => Assert.Equal(Level.Critical, Check("memory-test", f => f.MemoryTestPassed = false).Level);
        [Fact] public void 램_검사를_한_적이_없으면_정상이라고_하지_않는다() => Assert.Equal(Level.Unknown, Check("memory-test", f => { }).Level);
    }

    public class GpuErrorTests
    {
        static readonly DateTime Installed = DateTime.Now.AddDays(-2);
        static Finding Check(DateTime? installed, params (string Source, string Vendor, DateTime Time)[] errors)
        {
            var f = new SystemFacts { Gpus = { new Gpu { Name = "iGPU", Vendor = "1002", DriverInstalled = DateTime.Now }, new Gpu { Name = "RTX", Vendor = "10DE", DriverInstalled = installed } } };
            f.SetGpuErrors(errors); return FactRules.Evaluate(f).Single(x => x.Id == "gpu-errors");
        }

        [Fact] public void 드라이버를_새로_깔기_전의_오류는_문제로_보지_않는다()
        { var x = Check(Installed, ("nvlddmkm 153", "10DE", Installed.AddDays(-1)), ("nvlddmkm 153", "10DE", Installed.AddMinutes(5))); Assert.Equal(Level.Good, x.Level); Assert.Contains("2건", x.Evidence); }

        [Fact] public void 새로_깐_뒤에도_나는_오류는_재설치를_또_권하지_않는다()
        {
            var x = Check(Installed, ("nvlddmkm 153", "10DE", Installed.AddDays(-1)), ("nvlddmkm 153", "10DE", Installed.AddDays(1)));
            Assert.Equal(Level.Warning, x.Level); Assert.Contains("1건", x.Evidence); Assert.Contains("nvlddmkm 153", x.Evidence); Assert.DoesNotContain("새로 설치", x.Todo); Assert.Contains("케이블", x.Todo);
        }

        [Fact] public void 오래된_드라이버에서_나는_오류는_새로_설치를_권한다() => Assert.Contains("새로 설치", Check(DateTime.Now.AddDays(-200), ("nvlddmkm 14", "10DE", DateTime.Now.AddDays(-1))).Todo);
        [Fact] public void 설치한_때를_모르면_오류를_숨기지_않는다() => Assert.Equal(Level.Warning, Check(null, ("nvlddmkm 14", "10DE", DateTime.Now.AddDays(-1))).Level);
        [Fact] public void 다른_그래픽카드의_설치_시각으로_오류를_지우지_않는다() => Assert.Equal(Level.Warning, Check(Installed, ("Display 4101", "10DE", Installed.AddDays(1))).Level);
        [Theory, InlineData("nvlddmkm", "10DE"), InlineData("amdwddmg", "1002"), InlineData("igfxn", "8086"), InlineData("other", null)] public void 드라이버_이름에서_제조사를_안다(string name, string vendor) => Assert.Equal(vendor, SystemReader.VendorOf(name));
    }

    public sealed class SettingFixerTests : IDisposable
    {
        const string TestRoot = @"Software\FrameDropCheckerTest";
        const string Game = @"D:\Games\TslGame\Binaries\Win64\TslGame.exe";
        readonly string folder = Path.Combine(Path.GetTempPath(), "FrameDropCheckerTest-" + Guid.NewGuid().ToString("N"));
        readonly string keyPath = TestRoot + @"\" + Guid.NewGuid().ToString("N");
        readonly RegistryKey root;
        readonly UserContext user;
        static readonly Guid Balanced = new Guid("381b4222-f694-41f0-9685-ff5bb260df2e");
        Guid power = Balanced;
        bool running;

        public SettingFixerTests() { root = Registry.CurrentUser.CreateSubKey(keyPath); user = new UserContext(root, folder); }
        public void Dispose() { root.Dispose(); Registry.CurrentUser.DeleteSubKeyTree(keyPath); if (Directory.Exists(folder)) Directory.Delete(folder, true); }

        SettingFixer Fixer() => new SettingFixer(user, () => power, g => power = g, () => running);
        void Put(string path, string name, object value) { using (var k = root.CreateSubKey(path)) k.SetValue(name, value); }
        RegistryState Get(string path, string name) => SystemReader.Get(root, path, name);
        SystemFacts Facts() => new SystemFacts { PowerPlan = power, HighPerformanceExists = true, GamePath = Game, Gpus = { new Gpu(), new Gpu() }, GameMode = Get(SystemReader.GameBarKey, "AutoGameModeEnabled"), BackgroundCapture = Get(SystemReader.CaptureKey, "HistoricalCaptureEnabled"), GpuPreference = Get(SystemReader.GpuKey, Game) };
        void Seed() { Put(SystemReader.DvrKey, "GameDVR_Enabled", 1); Put(SystemReader.CaptureKey, "HistoricalCaptureEnabled", 1); Put(SystemReader.GameBarKey, "AutoGameModeEnabled", 0); Put(SystemReader.GpuKey, Game, "SwapEffectUpgradeEnable=1;GpuPreference=1;"); }

        [Fact] public void 바꾼_뒤_모두_원래대로_되돌린다()
        {
            Seed(); var fixer = Fixer();
            Assert.All(fixer.Apply(fixer.Plan(Facts())), m => Assert.StartsWith("완료", m));
            Assert.Equal(PowerPlan.HighPerformance, power); Assert.Equal(0, Get(SystemReader.DvrKey, "GameDVR_Enabled").Value); Assert.Equal(0, Get(SystemReader.CaptureKey, "AppCaptureEnabled").Value);
            Assert.Equal(1, Get(SystemReader.GameBarKey, "AutoGameModeEnabled").Value); Assert.Equal("SwapEffectUpgradeEnable=1;GpuPreference=2;", Get(SystemReader.GpuKey, Game).Value);
            Assert.Empty(fixer.Plan(Facts())); Assert.True(fixer.CanUndo);

            Assert.All(fixer.Undo(), m => Assert.StartsWith("되돌림", m));
            Assert.Equal(Balanced, power); Assert.Equal(1, Get(SystemReader.DvrKey, "GameDVR_Enabled").Value); Assert.False(Get(SystemReader.CaptureKey, "AppCaptureEnabled").Exists); Assert.Equal(1, Get(SystemReader.CaptureKey, "HistoricalCaptureEnabled").Value);
            Assert.Equal(0, Get(SystemReader.GameBarKey, "AutoGameModeEnabled").Value); Assert.Equal("SwapEffectUpgradeEnable=1;GpuPreference=1;", Get(SystemReader.GpuKey, Game).Value); Assert.False(fixer.CanUndo);
        }

        [Fact] public void 게임이_켜져_있으면_아무것도_바꾸지_않는다()
        { Seed(); var fixer = Fixer(); var plan = fixer.Plan(Facts()); running = true; Assert.Throws<InvalidOperationException>(() => fixer.Apply(plan)); Assert.Equal(Balanced, power); Assert.Equal(1, Get(SystemReader.DvrKey, "GameDVR_Enabled").Value); Assert.False(fixer.CanUndo); }

        [Fact] public void 직접_다시_바꾼_값은_덮어쓰지_않는다()
        { Seed(); var fixer = Fixer(); fixer.Apply(fixer.Plan(Facts())); var saver = new Guid("a1841308-3541-4fab-bc81-f71556f20b4a"); power = saver; fixer.Undo(); Assert.Equal(saver, power); Assert.Equal(1, Get(SystemReader.DvrKey, "GameDVR_Enabled").Value); }

        [Fact] public void 저장_파일이_조작되어도_다른_설정은_쓰지_않는다()
        {
            Directory.CreateDirectory(user.BackupFolder); Put(@"Software\Other", "Value", "a");
            File.WriteAllText(Path.Combine(user.BackupFolder, "되돌리기-1.json"), "[{\"Id\":\"x\",\"Title\":\"x\",\"Path\":\"Software\\\\Other\",\"Name\":\"Value\",\"Target\":\"a\",\"OldExists\":true,\"OldValue\":\"b\",\"OldKind\":\"String\"}]");
            File.WriteAllText(Path.Combine(user.BackupFolder, "되돌리기-2.json"), "{깨진 파일");
            File.WriteAllText(Path.Combine(user.BackupFolder, "되돌리기-3.json"), "[null]");
            Assert.All(Fixer().Undo(), m => Assert.StartsWith("실패", m)); Assert.Equal("a", Get(@"Software\Other", "Value").Value);
        }

        [Theory, InlineData("e9a42b02-d5df-448d-aa00-03f14749eb61"), InlineData("11111111-2222-3333-4444-555555555555")] public void 최고의_성능이나_사용자_전원_설정은_바꾸지_않는다(string plan)
        { power = new Guid(plan); Assert.DoesNotContain(Fixer().Plan(Facts()), x => x.Id == "power"); Assert.Equal(Level.Good, FactRules.Evaluate(Facts()).Single(x => x.Id == "power").Level); }

        [Fact] public void 고치기_직전에_직접_바꾼_값으로_되돌린다()
        { Seed(); var fixer = Fixer(); var plan = fixer.Plan(Facts()); Put(SystemReader.GpuKey, Game, "GpuPreference=0;"); fixer.Apply(plan); fixer.Undo(); Assert.Equal("GpuPreference=0;", Get(SystemReader.GpuKey, Game).Value); }

        [Fact] public void 원래_값의_형식까지_되돌린다()
        {
            using (var k = root.CreateSubKey(SystemReader.GameBarKey)) k.SetValue("AutoGameModeEnabled", 0L, RegistryValueKind.QWord);
            using (var k = root.CreateSubKey(SystemReader.DvrKey)) k.SetValue("GameDVR_Enabled", new byte[] { 1 }, RegistryValueKind.Binary);
            var fixer = Fixer(); var plan = fixer.Plan(Facts()); Assert.DoesNotContain(plan, x => x.Name == "GameDVR_Enabled");
            fixer.Apply(plan); Assert.Equal(1, Get(SystemReader.GameBarKey, "AutoGameModeEnabled").Value); fixer.Undo();
            Assert.Equal("QWord", Get(SystemReader.GameBarKey, "AutoGameModeEnabled").Kind); Assert.Equal(0L, Get(SystemReader.GameBarKey, "AutoGameModeEnabled").Value);
        }

        [Fact] public void 코어_묶음이_둘인_X3D는_전원을_바꾸지_않는다()
        { var f = Facts(); f.CpuName = "AMD Ryzen 9 7950X3D 16-Core Processor"; Assert.DoesNotContain(Fixer().Plan(f), x => x.Id == "power"); }
    }

    public class ReportTests
    {
        [Fact] public void 결과에_위험한_글자를_그대로_넣지_않는다()
        {
            var s = Enumerable.Range(0, 5).Select(i => new Sample { Time = DateTime.Now.AddSeconds(i), Game = true, TopProgram = "</script><b>" }).ToList();
            string html = ReportWriter.Build(new SystemFacts { CpuName = "<img src=x>" }, new[] { new Finding(Level.Info, "a", "<script>x", "&") }, s, new SessionResult());
            Assert.DoesNotContain("<img src=x>", html); Assert.DoesNotContain("<script>x", html); Assert.Contains("&lt;script&gt;x", html);
        }
    }
}
