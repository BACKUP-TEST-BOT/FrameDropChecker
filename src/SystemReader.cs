using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.IO;
using System.Linq;
using System.Management;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace FrameDropChecker
{
    /// <summary>PC 구성과 Windows 설정을 읽기만 한다.</summary>
    public static class SystemReader
    {
        public const string DvrKey = @"System\GameConfigStore";
        public const string CaptureKey = @"Software\Microsoft\Windows\CurrentVersion\GameDVR";
        public const string GameBarKey = @"Software\Microsoft\GameBar";
        public const string GpuKey = @"Software\Microsoft\DirectX\UserGpuPreferences";
        static readonly string[] GameProcesses = { "TslGame", "TslGame_BE", "TslGame_UC", "ExecPubg", "BEService", "BEService_x64", "BEService_pubg" };

        // 프로세스 목록의 이름만 본다. 게임 프로세스를 열지 않는다.
        public static bool IsGameRunning() => ProcessNames().Any(n => GameProcesses.Contains(n, StringComparer.OrdinalIgnoreCase));

        static List<string> ProcessNames()
        {
            var all = Process.GetProcesses();
            var names = all.Select(p => p.ProcessName).Distinct().ToList();
            foreach (var p in all) p.Dispose();
            return names;
        }

        public static SystemFacts Read(UserContext user)
        {
            var f = new SystemFacts();
            Try(() =>
            {
                foreach (var o in Query("SELECT Name FROM Win32_Processor")) { f.CpuName = Regex.Replace(Text(o, "Name"), @"\s+", " ").Trim(); break; }
            });
            Try(() =>
            {
                foreach (var o in Query("SELECT Capacity,ConfiguredClockSpeed,SMBIOSMemoryType,PartNumber FROM Win32_PhysicalMemory"))
                    f.Memory.Add(new MemoryStick { GB = Number(o, "Capacity") / (1L << 30), Speed = (int)Number(o, "ConfiguredClockSpeed"), Type = (int)Number(o, "SMBIOSMemoryType"), Rated = FactRules.RatedMemorySpeed(Text(o, "PartNumber")) });
            });
            Try(() =>
            {
                foreach (var o in Query("SELECT TotalVisibleMemorySize,LastBootUpTime FROM Win32_OperatingSystem"))
                {
                    f.MemoryGB = Number(o, "TotalVisibleMemorySize") / (1 << 20);
                    f.UptimeDays = (DateTime.Now - ManagementDateTimeConverter.ToDateTime(Text(o, "LastBootUpTime"))).TotalDays;
                }
            });
            Try(() => f.PageFileMB = Query("SELECT AllocatedBaseSize FROM Win32_PageFileUsage").Sum(o => Number(o, "AllocatedBaseSize")));
            Try(() =>
            {
                foreach (var o in Query("SELECT Name,DriverDate,CurrentRefreshRate,PNPDeviceID FROM Win32_VideoController"))
                {
                    if (!Text(o, "PNPDeviceID").StartsWith("PCI", StringComparison.OrdinalIgnoreCase)) continue;
                    string date = Text(o, "DriverDate");
                    f.Gpus.Add(new Gpu { Name = Text(o, "Name"), Hz = (int)Number(o, "CurrentRefreshRate"), DriverDate = date == "" ? (DateTime?)null : ManagementDateTimeConverter.ToDateTime(date) });
                }
            });
            Try(() => f.VideoMemoryMB = VideoMemoryMB());
            Try(() => f.HasBattery = Query("SELECT DeviceID FROM Win32_Battery").Any());
            Try(() =>
            {
                foreach (var o in Query("SELECT SecurityServicesRunning FROM Win32_DeviceGuard", @"root\Microsoft\Windows\DeviceGuard"))
                    f.CoreIsolation = o["SecurityServicesRunning"] is uint[] services && services.Contains(2u);
            });
            Try(() => { f.PowerPlan = PowerPlan.GetActive(); f.HighPerformanceExists = PowerPlan.Exists(PowerPlan.HighPerformance); });
            Try(() => f.GamePath = FindGame(user));
            if (f.GameDrive != null) { Try(() => ReadDisk(f)); }
            Try(() => f.GameSettings = ReadGameSettings(Path.Combine(user.LocalAppData, @"TslGame\Saved\Config\WindowsNoEditor\GameUserSettings.ini")));
            f.GameDvr = Get(user.Root, DvrKey, "GameDVR_Enabled");
            f.BackgroundCapture = Get(user.Root, CaptureKey, "HistoricalCaptureEnabled");
            f.GameMode = Get(user.Root, GameBarKey, "AutoGameModeEnabled");
            if (f.GamePath != null) f.GpuPreference = Get(user.Root, GpuKey, f.GamePath);
            f.HardwareErrors = CountEvents("Microsoft-Windows-WHEA-Logger");
            f.CpuLimitEvents = CountEvents("Microsoft-Windows-Kernel-Processor-Power", 37);
            f.GpuErrors = Sum(CountEvents("Display", 4101), CountEvents("nvlddmkm", 13, 14, 153), CountEvents("amdwddmg"), CountEvents("amdkmdag"));
            f.DiskErrors = Sum(CountEvents("disk", 7, 11, 51, 153), CountEvents("storahci", 129), CountEvents("stornvme", 11, 129));
            Try(() => f.Programs = ProcessNames());
            var link = NvidiaLink.Read();
            f.GpuLinkWidth = link?.Current; f.GpuLinkMax = link?.Max;
            return f;
        }

        // 한 항목을 읽지 못해도 나머지 점검은 계속한다. 읽지 못한 값은 null로 남아 결과에 표시된다.
        static void Try(Action read)
        {
            try { read(); }
            catch (Exception e) when (e is ManagementException || e is IOException || e is UnauthorizedAccessException || e is System.Security.SecurityException || e is System.ComponentModel.Win32Exception || e is FormatException || e is ArgumentException || e is System.Runtime.InteropServices.COMException || e is InvalidCastException)
            { Trace.WriteLine(e); }
        }

        static List<ManagementBaseObject> Query(string wql, string scope = @"root\cimv2")
        {
            using (var searcher = new ManagementObjectSearcher(scope, wql) { Options = { Timeout = TimeSpan.FromSeconds(15) } })
            using (var results = searcher.Get()) return results.Cast<ManagementBaseObject>().ToList();
        }
        static string Text(ManagementBaseObject o, string name) => Convert.ToString(o[name]) ?? "";
        static double Number(ManagementBaseObject o, string name) => o[name] == null ? 0 : Convert.ToDouble(o[name]);
        static int? Sum(params int?[] values) => values.Any(v => v == null) ? null : values.Sum();

        public static RegistryState Get(RegistryKey root, string path, string name)
        {
            using (var key = root.OpenSubKey(path))
            {
                if (key == null || !key.GetValueNames().Contains(name, StringComparer.OrdinalIgnoreCase)) return new RegistryState();
                return new RegistryState { Exists = true, Value = key.GetValue(name), Kind = key.GetValueKind(name).ToString() };
            }
        }

        static double? VideoMemoryMB()
        {
            double best = 0;
            using (var root = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                foreach (string name in root.GetSubKeyNames().Where(n => Regex.IsMatch(n, @"^\d{4}$")))
                    using (var key = root.OpenSubKey(name))
                        if (key?.GetValue("HardwareInformation.qwMemorySize") is long bytes) best = Math.Max(best, bytes / 1048576.0);
            return best > 0 ? best : (double?)null;
        }

        static string FindGame(UserContext user)
        {
            const string exe = @"TslGame\Binaries\Win64\TslGame.exe";
            string steam;
            using (var key = user.Root.OpenSubKey(@"Software\Valve\Steam")) steam = key?.GetValue("SteamPath") as string;
            if (steam != null)
            {
                var libraries = new List<string> { steam };
                string list = Path.Combine(steam, @"steamapps\libraryfolders.vdf");
                if (File.Exists(list)) libraries.AddRange(Regex.Matches(File.ReadAllText(list), "\"path\"\\s+\"([^\"]+)\"").Cast<Match>().Select(m => m.Groups[1].Value.Replace(@"\\", @"\")));
                foreach (string library in libraries)
                    if (File.Exists(Path.Combine(library, @"steamapps\appmanifest_578080.acf")))
                        return Path.GetFullPath(Path.Combine(library, @"steamapps\common\PUBG", exe));
            }
            foreach (string path in new[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" })
                using (var root = Registry.LocalMachine.OpenSubKey(path))
                    foreach (string name in root?.GetSubKeyNames() ?? new string[0])
                        using (var key = root.OpenSubKey(name))
                            if (Regex.IsMatch(key?.GetValue("DisplayName") as string ?? "", "^(PUBG|PLAYERUNKNOWN)", RegexOptions.IgnoreCase) && Regex.IsMatch(key.GetValue("InstallLocation") as string ?? "", @"^[A-Za-z]:\\"))
                                return Path.Combine((string)key.GetValue("InstallLocation"), exe);
            return null;
        }

        static void ReadDisk(SystemFacts f)
        {
            const string scope = @"root\Microsoft\Windows\Storage";
            var drive = new DriveInfo(f.GameDrive);
            f.DiskFreeGB = drive.AvailableFreeSpace / 1073741824.0;
            f.DiskFreePercent = 100.0 * drive.AvailableFreeSpace / drive.TotalSize;
            var partition = Query($"SELECT DiskNumber FROM MSFT_Partition WHERE DriveLetter='{f.GameDrive}'", scope).FirstOrDefault();
            if (partition == null) return;
            string number = Text(partition, "DiskNumber");
            var disk = Query("SELECT DeviceId,MediaType,HealthStatus FROM MSFT_PhysicalDisk", scope).FirstOrDefault(d => Text(d, "DeviceId") == number);
            if (disk == null) return;
            double media = Number(disk, "MediaType");
            f.DiskType = media == 3 ? "HDD" : media == 4 ? "SSD" : null;
            f.DiskHealthy = Number(disk, "HealthStatus") == 0;
        }

        public static Dictionary<string, string> ReadGameSettings(string file)
        {
            if (!File.Exists(file)) return null;
            var map = new Dictionary<string, string>();
            foreach (string line in File.ReadAllLines(file))
            {
                var m = Regex.Match(line, @"^(InGameFrameRateLimitType|InGameCustomFrameRateLimit|ResolutionSizeX|ResolutionSizeY|sg\.\w+)=(.*)$");
                if (m.Success) map[m.Groups[1].Value] = m.Groups[2].Value.Trim();
            }
            return map;
        }

        static int? CountEvents(string provider, params int[] ids)
        {
            string id = ids.Length == 0 ? "" : " and (" + string.Join(" or ", ids.Select(i => "EventID=" + i)) + ")";
            string query = $"*[System[Provider[@Name='{provider}'] and (Level=1 or Level=2 or Level=3) and TimeCreated[timediff(@SystemTime) <= 1209600000]{id}]]";
            try
            {
                int count = 0;
                using (var reader = new EventLogReader(new EventLogQuery("System", PathType.LogName, query)))
                    for (var e = reader.ReadEvent(); e != null; e = reader.ReadEvent()) { count++; e.Dispose(); }
                return count;
            }
            catch (Exception e) when (e is EventLogException || e is UnauthorizedAccessException) { Trace.WriteLine(e); return null; }
        }
    }
}
