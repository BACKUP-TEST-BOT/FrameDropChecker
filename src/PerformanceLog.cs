using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace FrameDropChecker
{
    /// <summary>한 시점의 성능 카운터 값. 항목마다 (인스턴스 이름, 값) 목록을 가진다.</summary>
    public sealed class CounterRow
    {
        public DateTime Time;
        public Dictionary<string, List<KeyValuePair<string, double>>> Values = new Dictionary<string, List<KeyValuePair<string, double>>>();
        public List<KeyValuePair<string, double>> All(string key) => Values.TryGetValue(key, out var list) ? list : new List<KeyValuePair<string, double>>();
        public double? First(string key) { var all = All(key); return all.Count == 0 ? (double?)null : all[0].Value; }
    }

    /// <summary>Windows 성능 기록 파일(blg)을 만들 항목과, 끝난 뒤 다시 읽는 방법.</summary>
    public static class PerformanceLog
    {
        const CharSet U = CharSet.Unicode;
        [DllImport("pdh.dll", CharSet = U)] static extern uint PdhOpenQueryW(string source, IntPtr user, out IntPtr query);
        [DllImport("pdh.dll", CharSet = U)] static extern uint PdhAddEnglishCounterW(IntPtr query, string path, IntPtr user, out IntPtr counter);
        [DllImport("pdh.dll", CharSet = U)] static extern uint PdhGetCounterInfoW(IntPtr counter, byte explain, ref uint size, IntPtr buffer);
        [DllImport("pdh.dll")] static extern uint PdhCloseQuery(IntPtr query);
        [DllImport("pdh.dll", CharSet = U)] static extern uint PdhBindInputDataSourceW(out IntPtr source, string files);
        [DllImport("pdh.dll")] static extern uint PdhOpenQueryH(IntPtr source, IntPtr user, out IntPtr query);
        [DllImport("pdh.dll")] static extern uint PdhCloseLog(IntPtr source, uint flags);
        [DllImport("pdh.dll", CharSet = U)] static extern uint PdhExpandWildCardPathHW(IntPtr source, string path, [Out] char[] buffer, ref uint size, uint flags);
        [DllImport("pdh.dll", CharSet = U)] static extern uint PdhAddCounterW(IntPtr query, string path, IntPtr user, out IntPtr counter);
        [DllImport("pdh.dll")] static extern uint PdhCollectQueryDataWithTime(IntPtr query, out long time);
        [DllImport("pdh.dll")] static extern uint PdhGetFormattedCounterValue(IntPtr counter, uint format, IntPtr type, out Value value);
        [StructLayout(LayoutKind.Explicit, Size = 16)] struct Value { [FieldOffset(0)] public uint Status; [FieldOffset(8)] public double Number; }
        const uint MoreData = 0x800007D2, NoData = 0x800007D5, FormatDoubleNoCap = 0x8200;

        public static readonly Dictionary<string, string> English = new Dictionary<string, string>
        {
            ["core"] = @"\Processor Information(*)\% Processor Time", ["performance"] = @"\Processor Information(_Total)\% Processor Performance", ["limit"] = @"\Processor Information(_Total)\% Performance Limit",
            ["cpupower"] = @"\Energy Meter(*)\Power",
            ["dpc"] = @"\Processor Information(_Total)\% DPC Time", ["interrupt"] = @"\Processor Information(_Total)\% Interrupt Time", ["process"] = @"\Process(*)\% Processor Time", ["memory"] = @"\Process(*)\Working Set - Private",
            ["gpu"] = @"\GPU Engine(*engtype_3D)\Utilization Percentage", ["vram"] = @"\GPU Adapter Memory(*)\Dedicated Usage",
            ["free"] = @"\Memory\Available MBytes", ["commit"] = @"\Memory\% Committed Bytes In Use", ["pages"] = @"\Memory\Pages Input/sec",
            ["latency"] = @"\PhysicalDisk(*)\Avg. Disk sec/Read", ["read"] = @"\PhysicalDisk(*)\Disk Read Bytes/sec"
        };

        /// <summary>기록 기능은 Windows 언어에 맞는 카운터 이름만 받으므로 영문 이름을 이 PC의 이름으로 바꾼다.</summary>
        public static Dictionary<string, string> LocalPaths()
        {
            var result = new Dictionary<string, string>();
            if (PdhOpenQueryW(null, IntPtr.Zero, out IntPtr query) != 0) return result;
            try
            {
                foreach (var pair in English)
                {
                    if (PdhAddEnglishCounterW(query, pair.Value, IntPtr.Zero, out IntPtr counter) != 0) continue;
                    uint size = 0;
                    if (PdhGetCounterInfoW(counter, 0, ref size, IntPtr.Zero) != MoreData) continue;
                    IntPtr buffer = Marshal.AllocHGlobal((int)size);
                    try
                    {
                        // PDH_COUNTER_INFO_W(x64)의 szFullPath는 40바이트 위치에 있다. 앞의 PC 이름은 뺀다.
                        if (PdhGetCounterInfoW(counter, 0, ref size, buffer) == 0)
                            result[pair.Key] = Regex.Replace(Marshal.PtrToStringUni(Marshal.ReadIntPtr(buffer, 40)), @"^\\\\[^\\]+", "");
                    }
                    finally { Marshal.FreeHGlobal(buffer); }
                }
            }
            finally { PdhCloseQuery(query); }
            return result;
        }

        public static List<CounterRow> Read(string file, IDictionary<string, string> paths)
        {
            var rows = new List<CounterRow>();
            uint error = PdhBindInputDataSourceW(out IntPtr source, file + "\0");
            if (error != 0) throw new InvalidOperationException("성능 기록을 열지 못했습니다. 코드 " + error.ToString("X8"));
            IntPtr query = IntPtr.Zero;
            try
            {
                if ((error = PdhOpenQueryH(source, IntPtr.Zero, out query)) != 0) throw new InvalidOperationException("성능 기록을 읽지 못했습니다. 코드 " + error.ToString("X8"));
                var counters = new List<(string Key, string Instance, IntPtr Counter)>();
                foreach (var pair in paths)
                    foreach (string path in Expand(source, pair.Value))
                        if (PdhAddCounterW(query, path, IntPtr.Zero, out IntPtr counter) == 0) counters.Add((pair.Key, InstanceOf(path), counter));
                while (true)
                {
                    error = PdhCollectQueryDataWithTime(query, out long time);
                    if (error != 0 && error != NoData) break;   // 기록의 끝
                    if (time == 0) break;
                    // 기록 파일의 시각은 이 PC의 현지 시각이다.
                    var row = new CounterRow { Time = DateTime.SpecifyKind(DateTime.FromFileTimeUtc(time), DateTimeKind.Local) };
                    foreach (var c in counters)
                    {
                        if (PdhGetFormattedCounterValue(c.Counter, FormatDoubleNoCap, IntPtr.Zero, out Value value) != 0 || value.Status > 1 || double.IsNaN(value.Number) || double.IsInfinity(value.Number)) continue;
                        if (!row.Values.TryGetValue(c.Key, out var list)) row.Values[c.Key] = list = new List<KeyValuePair<string, double>>();
                        list.Add(new KeyValuePair<string, double>(c.Instance, value.Number));
                    }
                    rows.Add(row);
                }
            }
            finally { if (query != IntPtr.Zero) PdhCloseQuery(query); PdhCloseLog(source, 0); }
            return rows;
        }

        static string[] Expand(IntPtr source, string path)
        {
            uint size = 0;
            if (PdhExpandWildCardPathHW(source, path, null, ref size, 0) != MoreData) return new string[0];
            var buffer = new char[size];
            return PdhExpandWildCardPathHW(source, path, buffer, ref size, 0) == 0 ? new string(buffer).Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries) : new string[0];
        }

        internal static string InstanceOf(string path) { var m = Regex.Match(path, @"^(?:\\\\[^\\]+)?\\[^(\\]+\((.*)\)\\[^\\]*$"); return m.Success ? m.Groups[1].Value : ""; }
    }
}
