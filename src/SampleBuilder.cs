using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace FrameDropChecker
{
    /// <summary>성능 기록과 화면 기록을 같은 시간 구간으로 맞춰 합친다.</summary>
    public static class SampleBuilder
    {
        public static List<Sample> Build(IReadOnlyList<CounterRow> rows, TraceData trace, SystemFacts facts, string gameName)
        {
            // 게임 프로세스가 둘 이상이면 화면을 가장 많이 내보낸 것이 진짜 게임이다.
            int game = trace.Presents.Where(x => x.Value.Count > 0).OrderByDescending(x => x.Value.Count).Select(x => x.Key).FirstOrDefault();
            var games = new HashSet<int>(trace.Presents.Keys);
            var shown = new HashSet<int>(trace.Presents.Where(x => x.Key == game || x.Value.Count > 1000).Select(x => x.Key));
            var presents = trace.Presents.Where(x => shown.Contains(x.Key)).SelectMany(x => x.Value).OrderBy(x => x).ToList();
            var runs = trace.Runs.Where(r => presents.Count == 0 || shown.Contains(r.Process)).ToList();
            rows = FixClock(rows, presents);
            var result = new List<Sample>();
            int frame = 0, focus = 0; int? front = null;
            for (int i = 1; i < rows.Count; i++)
            {
                double length = (rows[i].Time - rows[i - 1].Time).TotalSeconds;
                if (length < 0.2 || length > 5) continue;       // 절전이나 시계 변경으로 끊긴 구간
                long from = rows[i - 1].Time.ToFileTimeUtc(), to = rows[i].Time.ToFileTimeUtc();
                bool lostFocus = false;
                while (focus < trace.Focus.Count && trace.Focus[focus].Time <= to)
                {
                    if (trace.Focus[focus].Time > from && front != null && !games.Contains(front.Value)) lostFocus = true;
                    front = trace.Focus[focus++].Process;
                }
                var s = FromCounters(rows[i], facts, gameName);
                s.Game = runs.Any(r => r.Start <= from && r.End >= to);
                // 앞창 기록이 없는 Windows에서는 게임이 앞에 있다고 본다.
                s.Foreground = s.Game && (front == null || games.Contains(front.Value) && !lostFocus);

                while (frame < presents.Count && presents[frame] <= from) frame++;
                int first = frame;
                while (frame < presents.Count && presents[frame] <= to) frame++;
                if (s.Game)
                {
                    s.Fps = (frame - first) / length;
                    // 절전에서 깨어난 직후처럼 30초 넘게 비었던 간격은 프레임 시간으로 세지 않는다.
                    s.FrameTimes = Enumerable.Range(first, frame - first).Where(k => k > 0 && presents[k - 1] > from - 300000000).Select(k => (presents[k] - presents[k - 1]) / 10000f).ToArray();
                    if (s.FrameTimes.Length > 0) s.WorstMs = s.FrameTimes.Max();
                }
                result.Add(s);
            }
            return result;
        }

        // 성능 기록의 시각은 PC 시계를 따르고 화면 기록은 따르지 않는다. 기록 중에 시계가 바뀌었으면 1초 간격으로 이어 붙인다.
        static IReadOnlyList<CounterRow> FixClock(IReadOnlyList<CounterRow> rows, List<long> presents)
        {
            var shift = TimeSpan.Zero;
            var result = new List<CounterRow>(rows.Count);
            foreach (var row in rows)
            {
                var time = row.Time + shift;
                if (result.Count > 0)
                {
                    var last = result[result.Count - 1].Time;
                    // 앞으로 크게 뛰었는데 화면이 계속 나왔으면 절전이 아니라 시계 변경이다.
                    bool forward = (time - last).TotalSeconds > 60 && HasFrame(presents, last.AddSeconds(2), last.AddSeconds(10));
                    if (time <= last || forward) { shift += last.AddSeconds(1) - time; time = last.AddSeconds(1); }
                }
                result.Add(new CounterRow { Time = time, Values = row.Values });
            }
            return result;
        }

        static bool HasFrame(List<long> presents, DateTime from, DateTime to)
        {
            int i = presents.BinarySearch(from.ToFileTimeUtc()); if (i < 0) i = ~i;
            return i < presents.Count && presents[i] <= to.ToFileTimeUtc();
        }

        static Sample FromCounters(CounterRow row, SystemFacts facts, string gameName)
        {
            var s = new Sample { Time = row.Time };
            var cores = row.All("core").Where(x => !x.Key.Contains("_Total")).ToList();
            if (cores.Count > 0) s.CoreMax = Math.Min(100, cores.Max(x => x.Value));
            foreach (var x in row.All("core")) if (x.Key == "_Total") s.CpuTotal = x.Value;
            s.CpuPerformance = row.First("performance"); s.CpuLimit = row.First("limit");
            // CPU 전력은 이 값을 알려 주는 PC에서만 나온다. 단위는 밀리와트이다.
            var packages = row.All("cpupower").Where(x => x.Key.EndsWith("_PKG", StringComparison.OrdinalIgnoreCase)).ToList();
            if (packages.Count > 0) s.CpuPowerWatts = packages.Sum(x => x.Value) / 1000;
            s.DriverTime = row.First("dpc") + row.First("interrupt");

            bool Own(string name) => name.StartsWith(gameName, StringComparison.OrdinalIgnoreCase);
            var programs = row.All("process").Select(x => new { Name = Regex.Replace(x.Key, @"#\d+$", ""), Cpu = x.Value / facts.LogicalCores }).Where(x => x.Name != "_Total" && x.Name != "Idle").GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase).Select(g => new { Name = g.Key, Cpu = g.Sum(x => x.Cpu) }).ToList();
            if (programs.Count > 0 && s.CpuTotal != null)
            {
                s.GameCpu = Math.Min(programs.Where(x => Own(x.Name)).Sum(x => x.Cpu), s.CpuTotal.Value);
                // 프로세스별 값은 번호가 바뀌는 순간 튈 수 있으므로, 합계는 전체 사용률에서 게임을 뺀 값을 쓴다.
                // 드라이버 처리 시간은 프로그램이 쓴 것이 아니므로 따로 본다.
                s.OtherCpu = Math.Max(0, s.CpuTotal.Value - s.GameCpu.Value - (s.DriverTime ?? 0));
                var top = programs.Where(x => !Own(x.Name)).OrderByDescending(x => x.Cpu).FirstOrDefault();
                if (top != null && top.Cpu <= s.OtherCpu * 1.2 + 1) { s.TopProgram = top.Name; s.TopCpu = top.Cpu; }
            }

            var memory = row.All("memory").Select(x => new { Name = Regex.Replace(x.Key, @"#\d+$", ""), MB = x.Value / 1048576 }).Where(x => x.Name != "_Total").GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase).Select(g => new { Name = g.Key, MB = g.Sum(x => x.MB) }).ToList();
            if (memory.Count > 0)
            {
                s.GameMemoryMB = memory.Where(x => Own(x.Name)).Sum(x => x.MB);
                var most = memory.Where(x => !Own(x.Name)).OrderByDescending(x => x.MB).FirstOrDefault();
                if (most != null) { s.TopMemoryProgram = most.Name; s.TopMemoryMB = most.MB; }
            }

            // 엔진마다 모든 프로세스의 사용률을 더한 뒤 가장 바쁜 3D 엔진을 쓴다.
            var engines = row.All("gpu").GroupBy(x => Regex.Replace(x.Key, @"^pid_\d+_", "")).Select(g => g.Sum(x => x.Value)).ToList();
            if (engines.Count > 0) s.Gpu = Math.Min(100, engines.Max());
            var vram = row.All("vram"); if (vram.Count > 0) s.VideoMemoryMB = vram.Max(x => x.Value) / 1048576;
            s.MemoryFreeMB = row.First("free"); s.CommitPercent = row.First("commit"); s.PagesIn = row.First("pages");

            // 배그가 있는 드라이브만 본다. 어느 드라이브인지 모르면 판단하지 않는다.
            bool GameDisk(string name) => facts.GameDrive != null && name.IndexOf(facts.GameDrive + ":", StringComparison.OrdinalIgnoreCase) >= 0;
            foreach (var x in row.All("latency")) if (GameDisk(x.Key)) s.DiskReadMs = x.Value * 1000;
            foreach (var x in row.All("read")) if (GameDisk(x.Key)) s.DiskReadMBs = x.Value / 1048576;
            return s;
        }

        public static void WriteCsv(string path, IEnumerable<Sample> samples)
        {
            var columns = new (string Name, Func<Sample, object> Get)[]
            {
                ("시각", s => s.Time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)), ("배그", s => s.Game ? 1 : 0), ("앞에 있음", s => s.Foreground ? 1 : 0),
                ("프레임", s => s.Fps), ("가장 긴 프레임(ms)", s => s.WorstMs), ("CPU(%)", s => s.CpuTotal), ("가장 바쁜 코어(%)", s => s.CoreMax), ("CPU 속도(%)", s => s.CpuPerformance), ("CPU 속도 제한(%)", s => s.CpuLimit),
                ("배그 CPU(%)", s => s.GameCpu), ("다른 프로그램 CPU(%)", s => s.OtherCpu), ("가장 바쁜 프로그램", s => s.TopProgram), ("그 프로그램 CPU(%)", s => s.TopCpu), ("드라이버(%)", s => s.DriverTime),
                ("그래픽카드(%)", s => s.Gpu), ("그래픽 메모리(MB)", s => s.VideoMemoryMB), ("그래픽카드 온도", s => s.GpuTemp), ("그래픽카드 전력(%)", s => s.GpuPowerPercent), ("그래픽카드 전력(W)", s => s.GpuPowerWatts), ("그래픽카드 속도(MHz)", s => s.GpuClock), ("열로 느려짐", s => Flag(s.GpuHot)), ("전력으로 느려짐", s => Flag(s.GpuPowerCut)), ("CPU 전력(W)", s => s.CpuPowerWatts), ("남은 메모리(MB)", s => s.MemoryFreeMB), ("배그 메모리(MB)", s => s.GameMemoryMB), ("메모리를 많이 쓴 프로그램", s => s.TopMemoryProgram), ("그 프로그램 메모리(MB)", s => s.TopMemoryMB), ("커밋(%)", s => s.CommitPercent), ("페이지 입력", s => s.PagesIn), ("읽기 시간(ms)", s => s.DiskReadMs), ("읽기(MB/s)", s => s.DiskReadMBs)
            };
            object Flag(bool? v) => v == null ? null : (object)(v.Value ? 1 : 0);
            string Cell(object v) => v is double d ? Math.Round(d, 2).ToString(CultureInfo.InvariantCulture) : Convert.ToString(v, CultureInfo.InvariantCulture).Replace(',', ' ').Replace('"', ' ');
            using (var writer = new StreamWriter(path, false, new UTF8Encoding(true)))
            {
                writer.WriteLine(string.Join(",", columns.Select(c => c.Name)));
                foreach (var s in samples) writer.WriteLine(string.Join(",", columns.Select(c => Cell(c.Get(s)))));
            }
        }
    }
}
