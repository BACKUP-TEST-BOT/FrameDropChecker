using System;
using System.Collections.Generic;
using System.Linq;

namespace FrameDropChecker
{
    public enum Level { Critical, Warning, Info, Unknown, Good }

    public sealed class Finding
    {
        public Finding(Level level, string id, string title, string evidence, string todo = "")
        { Level = level; Id = id; Title = title; Evidence = evidence; Todo = todo; }
        public Level Level { get; }
        public string Id { get; }
        public string Title { get; }
        public string Evidence { get; }
        public string Todo { get; }
    }

    public sealed class MemoryStick { public double GB; public int Speed; public int Type; public int? Rated; }
    public sealed class Gpu { public string Name; public DateTime? DriverDate, DriverInstalled; public string Vendor; public int Hz; }

    public sealed class RegistryState
    {
        public bool Exists; public object Value; public string Kind = "";
        public bool Is(int expected) => Exists && string.Equals(Convert.ToString(Value), expected.ToString());
    }

    /// <summary>점검에 필요한 PC 상태. 읽지 못한 값은 null로 두고 결과에 '확인 못 함'으로 드러낸다.</summary>
    public sealed class SystemFacts
    {
        public string CpuName;
        public int LogicalCores = Environment.ProcessorCount;
        public List<MemoryStick> Memory = new List<MemoryStick>();
        public double? MemoryGB;
        public double? UptimeDays;
        public double? PageFileMB;
        public List<Gpu> Gpus = new List<Gpu>();
        public double? VideoMemoryMB;
        public int? GpuLinkWidth, GpuLinkMax;
        public string GamePath;
        public string DiskType;          // SSD, HDD, null
        public bool? DiskHealthy;
        public double? DiskFreeGB, DiskFreePercent;
        public Guid? PowerPlan;
        public bool HighPerformanceExists;
        public bool HasBattery;
        public bool? CoreIsolation;
        public RegistryState GameDvr = new RegistryState(), AppCapture = new RegistryState(), BackgroundCapture = new RegistryState(), GameMode = new RegistryState(), GpuPreference = new RegistryState();
        /// <summary>부품별 하드웨어 오류 건수. Windows 기록을 읽지 못했으면 null.</summary>
        public Dictionary<string, int> HardwareErrors;
        /// <summary>마지막 Windows 메모리 진단의 결과. 결과가 없으면 null.</summary>
        public bool? MemoryTestPassed;
        public DateTime? MemoryTestAt;
        /// <summary>마지막 검사가 취소되거나 멈췄는지, 그리고 Windows 기록을 읽지 못했는지.</summary>
        public bool MemoryTestUnfinished, MemoryTestUnread;
        public int? CpuLimitEvents, GpuErrors, DiskErrors;
        /// <summary>지금 그래픽 드라이버를 설치하기 전에 남은 오류. 이미 지난 일이므로 GpuErrors에 넣지 않는다.</summary>
        public int OldGpuErrors;
        public DateTime? LastGpuError, GpuDriverInstalled;
        public string GpuErrorSource;
        public List<string> Programs = new List<string>();
        public void SetGpuErrors(IReadOnlyList<(string Source, string Vendor, DateTime Time)> errors)
        {
            DateTime? Installed(string vendor) => Gpus.Where(g => vendor != null && g.Vendor == vendor).Max(g => g.DriverInstalled);
            // 설치 과정에서 드라이버가 다시 시작되며 남는 기록까지 설치 전으로 본다.
            var current = errors.Where(e => !(e.Time <= Installed(e.Vendor)?.AddMinutes(10))).ToList();
            GpuErrors = current.Count; OldGpuErrors = errors.Count - current.Count;
            if (current.Count == 0) return;
            var last = current.OrderBy(e => e.Time).Last();
            LastGpuError = last.Time; GpuDriverInstalled = Installed(last.Vendor);
            GpuErrorSource = current.GroupBy(e => e.Source).OrderByDescending(g => g.Count()).First().Key;
        }
        /// <summary>메모리 속도. 일부 메인보드는 절반 값(MHz)으로 보고하므로 정격과 견주어 바로잡는다.</summary>
        public int MemorySpeed
        {
            get
            {
                if (Memory.Count == 0) return 0;
                int speed = Memory.Min(m => m.Speed); int? rated = Memory.Min(m => m.Rated);
                return rated != null && Math.Abs(speed * 2 - rated.Value) <= rated * 0.05 ? speed * 2 : speed;
            }
        }
        // 1Hz 같은 값은 '기본값'이라는 뜻이므로 모르는 것으로 본다.
        public int RefreshRate { get { int hz = Gpus.Count == 0 ? 0 : Gpus.Max(g => g.Hz); return hz >= 30 ? hz : 0; } }
        public string GameDrive => string.IsNullOrEmpty(GamePath) ? null : GamePath.Substring(0, 1).ToUpperInvariant();
        // 코어 묶음이 둘인 X3D는 고성능 전원 설정이 오히려 불리할 수 있다.
        public bool IsDualX3D => CpuName != null && System.Text.RegularExpressions.Regex.IsMatch(CpuName, @"(79[05]0|99[05]0)X3D");
    }

    /// <summary>1초 동안의 기록 한 줄.</summary>
    public sealed class Sample
    {
        public DateTime Time;
        public bool Game, Foreground;
        public double? Fps, WorstMs;
        public float[] FrameTimes;
        public double? CpuTotal, CoreMax, CpuPerformance, CpuLimit, GameCpu, OtherCpu, TopCpu, DriverTime;
        public string TopProgram;
        public double? Gpu, VideoMemoryMB;
        // 기본 모드에서만 채워진다.
        public double? GpuTemp, GpuPowerPercent, GpuPowerWatts, GpuClock;
        public bool? GpuHot, GpuPowerCut;
        public double? CpuPowerWatts;
        public string TopMemoryProgram;
        public double? GameMemoryMB, TopMemoryMB;
        public double? MemoryFreeMB, CommitPercent, PagesIn, DiskReadMs, DiskReadMBs;
    }
}
