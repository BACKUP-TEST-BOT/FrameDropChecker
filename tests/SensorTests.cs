using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace FrameDropChecker.Tests
{
    public sealed class SensorTests : IDisposable
    {
        static readonly DateTime Start = new DateTime(2026, 12, 28, 21, 0, 0, DateTimeKind.Local);
        readonly string file = Path.Combine(Path.GetTempPath(), "fdc-" + Guid.NewGuid().ToString("N") + ".csv");
        public void Dispose() => File.Delete(file);

        [Fact] public void NVIDIA_도구의_기록을_읽는다()
        {
            File.WriteAllLines(file, new[] { "2026/12/28 21:00:00.250, 71, 73.80, 75.00, 1800, 0x0000000000000020", "2026/12/28 21:00:01.250, [N/A], [N/A], [N/A], [N/A], [N/A]" });
            var r = SensorLog.Read(file);
            Assert.Equal(2, r.Count); Assert.Equal(Start.AddSeconds(0.25), r[0].Time); Assert.Equal(DateTimeKind.Local, r[0].Time.Kind); Assert.Equal(71, r[0].Temperature); Assert.Equal(98.4, r[0].PowerPercent.Value, 3); Assert.Equal(73.8, r[0].PowerWatts); Assert.Equal(1800, r[0].ClockMHz); Assert.True(r[0].Hot); Assert.False(r[0].PowerCut);
            Assert.Null(r[1].Temperature); Assert.Null(r[1].PowerPercent); Assert.Null(r[1].Hot);
        }

        [Fact] public void 쓰다가_끊긴_줄은_버리고_없는_파일은_빈_기록이다()
        {
            Assert.Empty(SensorLog.Read(file));
            File.WriteAllText(file, "2026/12/28 21:00:00.250, 60, 20.00, 75.00, 300, 0x0000000000000001\n2026/12/28 21:00:01.250, 61, 20.00, 75.00, 300, 0x00000000000\n2026/12/28 21:0");
            Assert.Equal(60, Assert.Single(SensorLog.Read(file)).Temperature);
        }

        [Fact] public void 도구가_아직_쓰고_있는_파일도_읽는다()
        {
            using (var w = new StreamWriter(new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true }) { w.WriteLine("2026/12/28 21:00:00.250, 60, 20.00, 75.00, 300, 0x0000000000000001"); Assert.Single(SensorLog.Read(file)); }
        }

        [Fact] public void 가까운_시각의_값만_합친다()
        {
            var samples = Enumerable.Range(0, 10).Select(i => new Sample { Time = Start.AddSeconds(i) }).ToList();
            SensorLog.Merge(samples, new List<GpuReading> { new GpuReading { Time = Start.AddSeconds(2.3), Temperature = 71, Hot = false }, new GpuReading { Time = Start.AddSeconds(3.4), Temperature = 72 } });
            Assert.Null(samples[0].GpuTemp); Assert.Equal(71, samples[2].GpuTemp); Assert.Equal(72, samples[3].GpuTemp); Assert.Null(samples[6].GpuTemp);
        }

        [Theory, InlineData(0x1UL, false, false), InlineData(0x4UL, false, false), InlineData(0x20UL, true, false), InlineData(0x48UL, true, false), InlineData(0x88UL, false, true)]
        public void 속도를_낮춘_이유를_가린다(ulong reasons, bool hot, bool power) { Assert.Equal(hot, SensorLog.IsHot(reasons)); Assert.Equal(power, SensorLog.IsPowerCut(reasons)); }
    }
}
