using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace FrameDropChecker
{
    /// <summary>PC 구성과 설정에서 프레임 저하 요인을 찾는 규칙.</summary>
    public static class FactRules
    {
        // 메모리 제품명에 적힌 정격 속도. 모르는 형식이면 null.
        public static int? RatedMemorySpeed(string partNumber)
        {
            string p = (partNumber ?? "").Trim().ToUpperInvariant();
            foreach (var (pattern, scale) in new[] { (@"^F[45]-(\d{4})", 1), (@"^CM[A-Z0-9]+M\d[A-Z](\d{4})[CZ]\d{2}", 1), (@"^KF[45](\d{2})[CS]\d{2}", 100), (@"^BL\d{1,2}G(\d{2})C\d{2}", 100), (@"^UD[45]-(\d{4})", 1) })
            {
                var m = Regex.Match(p, pattern);
                if (m.Success) return int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * scale;
            }
            return null;
        }

        static readonly (string Name, string[] Programs)[] ProgramGroups =
        {
            ("게임 화면에 겹쳐 뜨는 프로그램", new[] { "RTSS", "MSIAfterburner", "Overwolf", "FrameView", "CapFrameX", "FPSMonitor", "Medal" }),
            ("녹화·방송·움직이는 배경화면", new[] { "obs64", "obs32", "XSplit.Core", "wallpaper32", "wallpaper64", "Bandicam", "bdcam" }),
            ("조명·장치 관리 프로그램", new[] { "iCUE", "ArmouryCrate.UserSessionHelper", "ArmouryCrate.Service", "LightingService", "NZXT CAM", "RazerCentralService", "Razer Synapse 3", "SignalRgb", "MSI.CentralServer" }),
            ("은행·공공기관 보안 프로그램", new[] { "CKAgent", "nosstarter.npe", "ASDSvc", "I3GProc", "I3GMainSvc", "veraport", "veraport-x64", "TouchEnNxKey", "delfino", "AnySign4PC" })
        };

        const string Pcie = "PCIe 장치";
        internal static string HardwarePart(int id) => id == 18 || id == 19 || id == 20 ? "CPU" : id == 46 || id == 47 ? "메모리" : id == 17 ? Pcie : "종류를 알 수 없는 부품";

        public static List<Finding> Evaluate(SystemFacts f)
        {
            var r = new List<Finding>();
            void Add(Level level, string id, string title, string evidence, string todo = "") => r.Add(new Finding(level, id, title, evidence, todo));

            const string xmp = "BIOS에서 XMP(인텔) 또는 EXPO(AMD)를 켜세요. 불안정하면 다시 끄세요.";
            if (f.Memory.Count == 0) Add(Level.Unknown, "memory", "메모리 속도와 구성", "메모리 정보를 읽지 못했습니다.", "작업 관리자 > 성능 > 메모리에서 확인하세요.");
            else
            {
                int speed = f.MemorySpeed;
                int? rated = f.Memory.Min(m => m.Rated);
                int type = f.Memory[0].Type;
                if (speed <= 0) Add(Level.Unknown, "memory", "메모리 속도", "현재 속도를 읽지 못했습니다.", "작업 관리자 > 성능 > 메모리에서 속도를 확인하세요.");
                else if (rated != null && speed < rated * 0.95) Add(Level.Critical, "memory-speed", "메모리가 제 속도로 돌지 않습니다", $"정격 {rated}, 현재 {speed}입니다.", xmp);
                else if (rated == null && !f.HasBattery && (type == 34 && speed <= 4800 || type == 26 && speed <= 2666)) Add(Level.Info, "memory-speed-maybe", "메모리가 느리게 돌고 있을 수 있습니다", $"현재 {speed}입니다. 정격은 확인하지 못했습니다.", "메모리 스티커의 속도가 더 빠르면 " + xmp);
                else Add(Level.Good, "memory", "메모리 속도", $"{speed}입니다.");
                if (f.Memory.Count == 1) Add(Level.Critical, "memory-single", "메모리가 1개만 꽂혀 있습니다", "1개면 프레임이 크게 떨어질 수 있습니다.", "같은 제품을 1개 더 꽂으세요.");
            }
            if (f.MemoryGB is double gb)
            {
                if (gb < 14) Add(Level.Critical, "memory-size", "메모리 용량이 부족합니다", $"전체 {gb:0}GB입니다.", "16GB 이상으로 늘리세요. 32GB를 권합니다.");
                else if (gb < 20) Add(Level.Info, "memory-size", "메모리 용량이 넉넉하지는 않습니다", $"{gb:0}GB입니다.", "게임 중 브라우저를 끄세요.");
                else Add(Level.Good, "memory-size", "메모리 용량", $"전체 {gb:0}GB입니다.");
            }
            if (f.PageFileMB == 0) Add(Level.Warning, "page-file", "가상 메모리가 꺼져 있습니다", "끊기거나 튕길 수 있습니다.", "시스템 고급 설정 > 성능 > 가상 메모리에서 자동 관리를 켜세요.");

            if (f.GameDrive == null) Add(Level.Unknown, "disk", "배그 설치 위치", "찾지 못했습니다.", "SSD에 설치되어 있는지 확인하세요.");
            else
            {
                if (f.DiskType == "HDD") Add(Level.Critical, "disk-hdd", "배그가 HDD에 설치되어 있습니다", $"{f.GameDrive}: 드라이브입니다. 맵을 불러올 때 끊깁니다.", "스팀 > 배그 속성 > 설치된 파일에서 SSD로 옮기세요.");
                else if (f.DiskType == "SSD") Add(Level.Good, "disk", "배그 설치 위치", $"{f.GameDrive}: 드라이브(SSD)에 있습니다.");
                else Add(Level.Unknown, "disk", "배그가 설치된 저장장치", $"{f.GameDrive}: 드라이브가 SSD인지 확인하지 못했습니다.", "작업 관리자 > 성능에서 확인하세요.");
                if (f.DiskHealthy == false) Add(Level.Critical, "disk-health", "저장장치 상태가 정상이 아닙니다", "Windows가 저장장치 이상을 보고했습니다.", "자료를 먼저 백업하고 저장장치를 점검하세요.");
                if (f.DiskFreeGB < 20 || f.DiskFreePercent < 10) Add(Level.Warning, "disk-free", "배그 드라이브의 빈 공간이 부족합니다", $"남은 공간은 {f.DiskFreeGB:0}GB입니다.", "빈 공간을 15% 이상 확보하세요.");
            }

            if (f.HardwareErrors == null) Add(Level.Unknown, "hardware-errors", "하드웨어 오류 기록", "Windows 기록을 읽지 못했습니다.");
            else if (f.HardwareErrors.Count == 0) Add(Level.Good, "hardware-errors", "하드웨어 오류 기록", "최근 14일 동안 없습니다.");
            else
            {
                bool Has(string part) => f.HardwareErrors.ContainsKey(part);
                // PCIe 오류는 대부분 Windows가 바로잡은 것이라 그것만으로 고장이라고 보지 않는다.
                bool minor = f.HardwareErrors.Keys.All(x => x == Pcie);
                Add(minor ? Level.Warning : Level.Critical, "hardware-errors", "하드웨어 오류 기록이 있습니다", "최근 14일 동안 " + string.Join(", ", f.HardwareErrors.OrderByDescending(x => x.Value).Select(x => $"{x.Key} {x.Value}건")) + "입니다.",
                    (minor ? "" : "CPU와 메모리 오버클럭을 끄세요. ") + (Has("메모리") ? "[램 검사하기]를 누르세요. " : "") + (Has(Pcie) ? "그래픽카드와 SSD를 다시 꽂으세요. " : "") + "계속되면 부품을 점검받으세요.");
            }
            if (f.MemoryTestPassed == null) Add(Level.Unknown, "memory-test", "램 불량 검사", "검사 기록이 없습니다.", "튕기거나 블루스크린이 뜨면 [램 검사하기]를 누르세요.");
            else if (f.MemoryTestPassed == true) Add(Level.Good, "memory-test", "램 불량 검사", "오류가 없습니다.");
            else Add(Level.Critical, "memory-test", "램 검사에서 오류가 나왔습니다", "램 불량일 수 있습니다.", "XMP/EXPO를 끄고 다시 검사하세요. 또 나오면 1개씩 검사해 불량 램을 교환하세요.");
            Events(f.CpuLimitEvents, Level.Warning, "cpu-limit-events", "CPU 속도가 강제로 제한된 기록", "CPU 쿨러와 BIOS 전력 제한을 확인하세요.");
            const string gpuErrors = "그래픽 드라이버 오류 기록";
            if (f.GpuErrors > 0)
            {
                bool reinstalled = f.GpuDriverInstalled > DateTime.Now.AddDays(-14);
                Add(Level.Warning, "gpu-errors", reinstalled ? "드라이버를 새로 깐 뒤에도 그래픽 오류가 납니다" : gpuErrors + "이 있습니다",
                    (reinstalled ? $"{f.GpuDriverInstalled:M월 d일 HH:mm} 설치 후 " : "최근 14일 동안 ") + $"{f.GpuErrors}건. 마지막 {f.LastGpuError:M월 d일 HH:mm}. ({f.GpuErrorSource})",
                    reinstalled ? "그래픽카드 오버클럭을 끄고 보조전원 케이블을 다시 꽂으세요. 계속되면 그래픽카드와 파워를 점검받으세요."
                                : "오버클럭을 끄고 드라이버를 새로 설치하세요.");
            }
            else if (f.OldGpuErrors > 0) Add(Level.Good, "gpu-errors", gpuErrors, $"드라이버 설치 후 없습니다. (이전 기록 {f.OldGpuErrors}건)");
            else Events(f.GpuErrors, Level.Warning, "gpu-errors", gpuErrors, "");
            Events(f.DiskErrors, Level.Warning, "disk-errors", "저장장치 오류 기록", "자료를 백업하고 케이블과 SSD 상태를 확인하세요.");
            void Events(int? count, Level level, string id, string name, string todo)
            {
                if (count == null) Add(Level.Unknown, id, name, "Windows 기록을 읽지 못했습니다.");
                else if (count > 0) Add(level, id, name + "이 있습니다", $"최근 14일 동안 {count}건입니다.", todo);
                else Add(Level.Good, id, name, "최근 14일 동안 없습니다.");
            }

            if (f.Gpus.Count == 0) Add(Level.Unknown, "gpu", "그래픽카드", "그래픽카드 정보를 읽지 못했습니다.");
            DateTime? driver = f.Gpus.Max(g => g.DriverDate);
            if (driver != null && (DateTime.Now - driver.Value).TotalDays > 365) Add(Level.Warning, "gpu-driver", "그래픽 드라이버가 1년 넘게 지났습니다", $"{driver:yyyy-MM-dd} 드라이버입니다.", "최신 드라이버를 설치하세요.");
            if (f.GpuLinkWidth < f.GpuLinkMax) Add(Level.Warning, "gpu-link", "그래픽카드 연결 속도가 낮습니다", $"현재 x{f.GpuLinkWidth}, 최대 x{f.GpuLinkMax}입니다.", "그래픽카드를 맨 위 슬롯에 다시 꽂으세요.");
            if (f.Gpus.Count >= 2 && f.GamePath != null && !Convert.ToString(f.GpuPreference.Value).Contains("GpuPreference=2")) Add(Level.Info, "gpu-preference", "그래픽카드가 2개 있습니다", "배그에 쓸 그래픽카드가 지정되지 않았습니다.", "[자동으로 고치기]를 누르세요.");

            if (f.PowerPlan == null) Add(Level.Unknown, "power", "전원 설정", "전원 설정을 읽지 못했습니다.");
            else if (f.IsDualX3D) Add(Level.Info, "power", "전원 설정은 균형 조정이 알맞습니다", "이 CPU는 고성능이 불리할 수 있습니다.", "AMD 칩셋 드라이버와 Xbox Game Bar를 최신으로 유지하세요.");
            else if (!PowerPlan.IsImprovable(f.PowerPlan)) Add(Level.Good, "power", "전원 설정", f.PowerPlan == PowerPlan.HighPerformance ? "고성능입니다." : "사용자 설정입니다.");
            else Add(Level.Info, "power", "전원 설정이 고성능이 아닙니다", "CPU 속도가 늦게 오를 수 있습니다.", f.HighPerformanceExists ? "[자동으로 고치기]를 누르세요." : "Windows 설정 > 시스템 > 전원에서 최고 성능을 고르세요.");
            if (f.HasBattery) Add(Level.Info, "battery", "노트북으로 보입니다", "배터리가 있습니다.", "충전기를 연결하고 성능 모드를 켜세요.");
            if (f.BackgroundCapture.Is(1)) Add(Level.Warning, "capture", "Windows가 게임을 계속 녹화하고 있습니다", "백그라운드 녹화가 켜져 있습니다.", "[자동으로 고치기]를 누르세요.");
            else if (!f.GameDvr.Is(0)) Add(Level.Info, "capture", "Windows 게임 녹화 기능이 켜져 있습니다", "녹화 중이 아니면 영향은 작습니다.", "Win+G 녹화를 안 쓰면 [자동으로 고치기]를 누르세요.");
            if (f.GameMode.Is(0)) Add(Level.Info, "game-mode", "Windows 게임 모드가 꺼져 있습니다", "게임 중 뒤쪽 작업을 줄이는 기능입니다.", "[자동으로 고치기]를 누르세요.");
            if (f.CoreIsolation == true) Add(Level.Info, "core-isolation", "메모리 무결성이 켜져 있습니다", "프레임이 조금 낮아질 수 있습니다.", "보안 기능이라 그대로 두세요.");
            if (f.UptimeDays > 7) Add(Level.Info, "uptime", "PC를 오래 켜 두었습니다", $"{f.UptimeDays:0}일째입니다.", "시스템 종료 말고 [다시 시작]을 누르세요.");
            if (f.CpuName != null && Regex.IsMatch(f.CpuName, @"i[579]-1[34]\d{3}")) Add(Level.Info, "intel-bios", "인텔 13·14세대 CPU입니다", "일부 제품에 전압 문제가 있습니다.", "메인보드 최신 BIOS를 확인하세요.");

            bool any = false;
            foreach (var (name, programs) in ProgramGroups)
            {
                var found = f.Programs.Where(p => programs.Contains(p, StringComparer.OrdinalIgnoreCase)).ToList();
                if (found.Count == 0) continue;
                any = true;
                Add(Level.Info, "programs", name + "이 켜져 있습니다", string.Join(", ", found), "직접 켠 것만 끄고 비교해 보세요.");
            }
            if (!any) Add(Level.Good, "programs", "함께 켜진 프로그램", "문제 될 프로그램이 없습니다.");

            if (f.GameSettings == null) Add(Level.Unknown, "settings", "배그 그래픽 설정", "배그 설정 파일을 찾지 못했습니다.");
            else
            {
                string Value(string key) => f.GameSettings.TryGetValue(key, out string v) ? v : "";
                int hz = f.RefreshRate;
                double? limit = Value("InGameFrameRateLimitType") == "Customizable" && double.TryParse(Value("InGameCustomFrameRateLimit"), NumberStyles.Float, CultureInfo.InvariantCulture, out double l) ? l : (double?)null;
                if (hz > 0 && (limit == null || limit > hz * 1.1)) Add(Level.Info, "frame-limit", "프레임 제한을 권합니다", $"모니터 {hz}Hz." + (limit == null ? "" : $" 현재 제한 {limit:0}."), $"배그 설정 > 그래픽에서 최대 프레임을 {hz}에 맞추세요.");
                var heavy = new[] { ("sg.ShadowQuality", "그림자"), ("sg.EffectsQuality", "효과"), ("sg.FoliageQuality", "나무"), ("sg.PostProcessQuality", "포스트 프로세싱"), ("sg.ViewDistanceQuality", "가시 거리") }
                    .Where(x => int.TryParse(Value(x.Item1), out int q) && q >= 3).Select(x => x.Item2).ToList();
                if (heavy.Count > 0) Add(Level.Info, "graphics", "배그 그래픽 옵션이 높습니다", "높음 이상: " + string.Join(", ", heavy), "매우 낮음으로 바꾸세요.");
            }
            return r;
        }
    }
}
