using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Xunit;

namespace FrameDropChecker.Tests
{
    public sealed class SensorTests : IDisposable
    {
        static readonly DateTime Start = new DateTime(2026, 12, 28, 21, 0, 0, DateTimeKind.Local);
        readonly string file = Path.Combine(Path.GetTempPath(), "fdc-" + Guid.NewGuid().ToString("N") + ".csv");
        public void Dispose() => File.Delete(file);

        [Fact] public void 쓴_값을_그대로_읽는다()
        {
            var a = new GpuReading { Time = Start, Temperature = 70.5, PowerPercent = 98.4, PowerWatts = 73.8, ClockMHz = 1800, Hot = true, PowerCut = false };
            File.WriteAllLines(file, new[] { SensorLog.Format(a), SensorLog.Format(new GpuReading { Time = Start.AddSeconds(1) }) });
            var r = SensorLog.Read(file);
            Assert.Equal(2, r.Count); Assert.Equal(Start, r[0].Time); Assert.Equal(70.5, r[0].Temperature); Assert.Equal(98.4, r[0].PowerPercent); Assert.Equal(73.8, r[0].PowerWatts); Assert.Equal(1800, r[0].ClockMHz); Assert.True(r[0].Hot); Assert.False(r[0].PowerCut);
            Assert.Null(r[1].Temperature); Assert.Null(r[1].Hot);
        }

        [Fact] public void 쓰다가_끊긴_줄은_버리고_없는_파일은_빈_기록이다()
        {
            Assert.Empty(SensorLog.Read(file));
            File.WriteAllText(file, SensorLog.Format(new GpuReading { Time = Start, Temperature = 60 }) + "\n1339");
            Assert.Equal(60, Assert.Single(SensorLog.Read(file)).Temperature);
        }

        [Fact] public void 가까운_시각의_값만_합친다()
        {
            var samples = Enumerable.Range(0, 10).Select(i => new Sample { Time = Start.AddSeconds(i) }).ToList();
            SensorLog.Merge(samples, new List<GpuReading> { new GpuReading { Time = Start.AddSeconds(2.3), Temperature = 71, Hot = false }, new GpuReading { Time = Start.AddSeconds(3.4), Temperature = 72 } });
            Assert.Null(samples[0].GpuTemp); Assert.Equal(71, samples[2].GpuTemp); Assert.Equal(72, samples[3].GpuTemp); Assert.Null(samples[6].GpuTemp);
        }

        [Theory, InlineData(0x1UL, false, false), InlineData(0x4UL, false, false), InlineData(0x20UL, true, false), InlineData(0x48UL, true, false), InlineData(0x88UL, false, true)]
        public void 속도를_낮춘_이유를_가린다(ulong reasons, bool hot, bool power) { Assert.Equal(hot, GpuSensor.IsHot(reasons)); Assert.Equal(power, GpuSensor.IsPowerCut(reasons)); }

        [Fact] public void 센서가_고장_나도_기록을_멈추지_않는다()
        {
            int calls = 0;
            using (new SensorLog(file, () => { if (++calls == 1) throw new InvalidOperationException(); return new GpuReading { Time = Start, Temperature = 50 }; }, 20)) { for (int i = 0; i < 200 && calls < 4; i++) Thread.Sleep(20); }
            int stopped = calls; Assert.True(stopped >= 4); Assert.All(SensorLog.Read(file), r => Assert.Equal(50, r.Temperature)); Assert.NotEmpty(SensorLog.Read(file));
            Thread.Sleep(80); Assert.Equal(stopped, calls);
        }
    }
}
