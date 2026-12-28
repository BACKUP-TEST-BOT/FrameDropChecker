using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;

namespace FrameDropChecker
{
    /// <summary>기본 모드에서 그래픽카드 상태를 1초마다 파일에 남긴다. 프로그램이 꺼지면 이 기록만 멈춘다.</summary>
    public sealed class SensorLog : IDisposable
    {
        readonly ManualResetEvent stop = new ManualResetEvent(false);
        readonly Thread thread;

        public SensorLog(string file, Func<GpuReading> read, int interval = 1000)
        {
            thread = new Thread(() =>
            {
                try
                {
                    using (var writer = new StreamWriter(new FileStream(file, FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true })
                    {
                        // Windows 기록이 끝나는 시간까지만 남긴다.
                        var end = DateTime.UtcNow.AddHours(WindowsRecorder.MaximumHours);
                        do
                        {
                            try { writer.WriteLine(Format(read())); }
                            catch (Exception e) when (!(e is IOException || e is OutOfMemoryException)) { Trace.WriteLine(e); }     // 한 번 읽지 못해도 계속한다.
                        } while (!stop.WaitOne(interval) && DateTime.UtcNow < end);
                    }
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Trace.WriteLine(e); }     // 온도 없이도 나머지 결과는 만든다.
            }) { IsBackground = true, Priority = ThreadPriority.BelowNormal };
            thread.Start();
        }

        public void Dispose() { stop.Set(); if (thread.Join(5000)) stop.Dispose(); }

        internal static string Format(GpuReading r)
        {
            string N(double? v) => v?.ToString("0.##", CultureInfo.InvariantCulture) ?? "";
            string B(bool? v) => v == null ? "" : v.Value ? "1" : "0";
            return string.Join(",", r.Time.ToFileTimeUtc().ToString(CultureInfo.InvariantCulture), N(r.Temperature), N(r.PowerPercent), N(r.PowerWatts), N(r.ClockMHz), B(r.Hot), B(r.PowerCut), "");
        }

        public static List<GpuReading> Read(string file)
        {
            var result = new List<GpuReading>();
            if (!File.Exists(file)) return result;
            foreach (var p in File.ReadAllLines(file).Select(x => x.Split(',')))
            {
                // PC가 갑자기 꺼지면 마지막 줄이 잘릴 수 있다.
                if (p.Length != 8 || !long.TryParse(p[0], NumberStyles.None, CultureInfo.InvariantCulture, out long time)) continue;
                double? N(int i) => double.TryParse(p[i], NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : (double?)null;
                bool? B(int i) => p[i] == "" ? (bool?)null : p[i] == "1";
                result.Add(new GpuReading { Time = DateTime.FromFileTime(time), Temperature = N(1), PowerPercent = N(2), PowerWatts = N(3), ClockMHz = (int?)N(4), Hot = B(5), PowerCut = B(6) });
            }
            return result;
        }

        public static void Merge(List<Sample> samples, List<GpuReading> readings)
        {
            var sorted = readings.OrderBy(r => r.Time).ToList();
            int k = 0;
            foreach (var s in samples.OrderBy(s => s.Time))
            {
                while (k + 1 < sorted.Count && Math.Abs((sorted[k + 1].Time - s.Time).Ticks) <= Math.Abs((sorted[k].Time - s.Time).Ticks)) k++;
                if (k >= sorted.Count || Math.Abs((sorted[k].Time - s.Time).TotalSeconds) > 1.5) continue;
                var r = sorted[k];
                s.GpuTemp = r.Temperature; s.GpuPowerPercent = r.PowerPercent; s.GpuPowerWatts = r.PowerWatts; s.GpuClock = r.ClockMHz; s.GpuHot = r.Hot; s.GpuPowerCut = r.PowerCut;
            }
        }
    }
}
