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

            const string xmp = "메인보드 BIOS에서 XMP(인텔) 또는 EXPO/DOCP(AMD)를 켜세요. 켠 뒤 튕기거나 재부팅되면 다시 끄면 됩니다.";
            if (f.Memory.Count == 0) Add(Level.Unknown, "memory", "메모리 속도와 구성", "메모리 정보를 읽지 못했습니다.", "작업 관리자 > 성능 > 메모리에서 속도와 사용 슬롯 수를 확인하세요.");
            else
            {
                int speed = f.MemorySpeed;
                int? rated = f.Memory.Min(m => m.Rated);
                int type = f.Memory[0].Type;
                if (speed <= 0) Add(Level.Unknown, "memory", "메모리 속도", "현재 속도를 읽지 못했습니다.", "작업 관리자 > 성능 > 메모리에서 속도를 확인하세요.");
                else if (rated != null && speed < rated * 0.95) Add(Level.Critical, "memory-speed", "메모리가 제 속도로 동작하지 않습니다", $"제품 정격은 {rated}인데 지금은 {speed}로 동작합니다. CPU가 바쁜 게임에서 프레임이 더 크게 떨어지는 요인입니다.", xmp);
                else if (rated == null && !f.HasBattery && (type == 34 && speed <= 4800 || type == 26 && speed <= 2666)) Add(Level.Info, "memory-speed-maybe", "메모리가 기본 속도로 동작 중일 수 있습니다", $"현재 속도는 {speed}입니다. 제품 정격은 자동으로 알아내지 못했습니다.", "메모리 스티커의 속도가 더 빠르다면 " + xmp);
                else Add(Level.Good, "memory", "메모리 속도", $"현재 {speed}로 동작합니다.");
                if (f.Memory.Count == 1) Add(Level.Critical, "memory-single", "메모리가 1개만 꽂혀 있습니다", "사람이 많거나 맵을 불러올 때 프레임이 크게 떨어질 수 있는 구성입니다.", "같은 제품을 1개 더 꽂아 2개로 쓰세요. 꽂을 자리는 메인보드 설명서를 따르세요.");
            }
            if (f.MemoryGB is double gb)
            {
                if (gb < 14) Add(Level.Critical, "memory-size", "메모리 용량이 부족합니다", $"전체 {gb:0}GB입니다.", "16GB 이상, 가능하면 32GB로 늘리세요.");
                else if (gb < 20) Add(Level.Info, "memory-size", "메모리 용량이 넉넉하지는 않습니다", $"전체 {gb:0}GB입니다. 브라우저와 디스코드를 함께 켜면 빠듯할 수 있습니다.", "게임 중 브라우저를 끄고 비교해 보세요.");
                else Add(Level.Good, "memory-size", "메모리 용량", $"전체 {gb:0}GB입니다.");
            }
            if (f.PageFileMB == 0) Add(Level.Warning, "page-file", "가상 메모리가 꺼져 있습니다", "메모리가 모자라는 순간 끊기거나 튕길 수 있습니다.", "시스템 고급 설정 > 성능 > 가상 메모리에서 자동 관리를 켜세요.");

            if (f.GameDrive == null) Add(Level.Unknown, "disk", "배그 설치 위치", "배그가 설치된 드라이브를 찾지 못했습니다.", "배그가 HDD가 아닌 SSD에 설치되어 있는지 확인하세요.");
            else
            {
                if (f.DiskType == "HDD") Add(Level.Critical, "disk-hdd", "배그가 HDD에 설치되어 있습니다", $"{f.GameDrive}: 드라이브가 HDD입니다. 비행기나 낙하 중 맵을 불러오면서 끊기는 원인이 됩니다.", "스팀 > 배그 속성 > 설치된 파일에서 설치 폴더를 SSD로 옮기세요.");
                else if (f.DiskType == "SSD") Add(Level.Good, "disk", "배그 설치 위치", $"{f.GameDrive}: 드라이브(SSD)에 있습니다.");
                else Add(Level.Unknown, "disk", "배그가 설치된 저장장치", $"{f.GameDrive}: 드라이브가 SSD인지 확인하지 못했습니다.", "작업 관리자 > 성능에서 SSD 표시를 확인하세요.");
                if (f.DiskHealthy == false) Add(Level.Critical, "disk-health", "저장장치 상태가 정상이 아닙니다", "Windows가 저장장치 이상을 보고했습니다.", "중요한 자료를 먼저 백업하고 저장장치를 점검하세요.");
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
                    (minor ? "" : "CPU와 메모리의 오버클럭이나 언더볼팅을 기본값으로 돌리세요. ") + (Has("메모리") ? "[램 검사하기]로 램이 불량인지 확인하세요. " : "") + (Has(Pcie) ? "그래픽카드와 SSD를 다시 꽂고 메인보드 칩셋 드라이버를 새로 설치하세요. " : "") + "계속 늘어나면 부품 점검을 받으세요.");
            }
            if (f.MemoryTestPassed == null) Add(Level.Unknown, "memory-test", "램 불량 검사", "Windows 메모리 진단을 한 기록이 없습니다.", "게임이 튕기거나 블루스크린이 뜬 적이 있으면 [램 검사하기]를 누르세요.");
            else if (f.MemoryTestPassed == true) Add(Level.Good, "memory-test", "램 불량 검사", "마지막 Windows 메모리 진단에서 오류가 없었습니다.");
            else Add(Level.Critical, "memory-test", "램 검사에서 오류가 나왔습니다", "마지막 Windows 메모리 진단에서 하드웨어 오류가 발견됐습니다.", "XMP/EXPO를 끄고 다시 검사하세요. 그래도 나오면 램을 1개씩만 꽂고 검사해 불량인 것을 찾아 교환하세요.");
            Events(f.CpuLimitEvents, Level.Warning, "cpu-limit-events", "CPU 속도가 강제로 제한된 기록", "CPU 쿨러 장착, 먼지, BIOS 전력 제한을 확인하세요. 노트북이면 정품 충전기를 연결하세요.");
            const string gpuErrors = "그래픽 드라이버 오류 기록";
            if (f.GpuErrors > 0)
            {
                bool reinstalled = f.GpuDriverInstalled > DateTime.Now.AddDays(-14);
                Add(Level.Warning, "gpu-errors", reinstalled ? "드라이버를 새로 깐 뒤에도 그래픽 오류가 났습니다" : gpuErrors + "이 있습니다",
                    (reinstalled ? $"{f.GpuDriverInstalled:M월 d일 HH:mm}에 드라이버를 설치한 뒤 " : "최근 14일 동안 ") + $"{f.GpuErrors}건입니다. 마지막은 {f.LastGpuError:M월 d일 HH:mm}, 가장 많은 기록은 {f.GpuErrorSource}입니다.",
                    reinstalled ? "드라이버를 또 깔 필요는 없습니다. 그래픽카드 오버클럭과 언더볼팅을 기본값으로 돌리고, 보조전원 케이블을 다시 꽂으세요. 그래도 늘어나면 그래픽카드와 파워를 점검받으세요."
                                : "그래픽카드 오버클럭을 끄고 드라이버를 새로 설치하세요. 계속되면 보조전원 케이블을 확인하세요.");
            }
            else if (f.OldGpuErrors > 0) Add(Level.Good, "gpu-errors", gpuErrors, $"지금 드라이버를 설치한 뒤로는 없습니다. 그 전에 남은 {f.OldGpuErrors}건은 지난 기록이라 신경 쓰지 않아도 됩니다.");
            else Events(f.GpuErrors, Level.Warning, "gpu-errors", gpuErrors, "");
            Events(f.DiskErrors, Level.Warning, "disk-errors", "저장장치 오류 기록", "중요한 자료를 백업하고 케이블 연결과 SSD 상태를 확인하세요.");
            void Events(int? count, Level level, string id, string name, string todo)
            {
                if (count == null) Add(Level.Unknown, id, name, "Windows 기록을 읽지 못했습니다.");
                else if (count > 0) Add(level, id, name + "이 있습니다", $"최근 14일 동안 {count}건입니다.", todo);
                else Add(Level.Good, id, name, "최근 14일 동안 없습니다.");
            }

            if (f.Gpus.Count == 0) Add(Level.Unknown, "gpu", "그래픽카드", "그래픽카드 정보를 읽지 못했습니다.");
            DateTime? driver = f.Gpus.Max(g => g.DriverDate);
            if (driver != null && (DateTime.Now - driver.Value).TotalDays > 365) Add(Level.Warning, "gpu-driver", "그래픽 드라이버가 1년 넘게 지났습니다", $"드라이버 날짜는 {driver:yyyy-MM-dd}입니다.", "그래픽카드 제조사 사이트에서 최신 드라이버를 설치하세요.");
            if (f.GpuLinkWidth < f.GpuLinkMax) Add(Level.Warning, "gpu-link", "그래픽카드가 최대 연결 폭으로 동작하지 않습니다", $"지금은 x{f.GpuLinkWidth}, 최대는 x{f.GpuLinkMax}입니다.", "그래픽카드를 메인보드 맨 위 슬롯에 다시 꽂아 보세요.");
            if (f.Gpus.Count >= 2 && f.GamePath != null && !Convert.ToString(f.GpuPreference.Value).Contains("GpuPreference=2")) Add(Level.Info, "gpu-preference", "그래픽카드가 2개 있습니다", "배그가 고성능 그래픽카드를 쓰도록 지정되어 있지 않습니다.", "[자동으로 고치기]로 지정할 수 있습니다. 모니터 케이블이 그래픽카드에 꽂혀 있는지도 확인하세요.");

            if (f.PowerPlan == null) Add(Level.Unknown, "power", "전원 설정", "전원 설정을 읽지 못했습니다.");
            else if (f.IsDualX3D) Add(Level.Info, "power", "전원 설정은 균형 조정이 알맞습니다", "이 CPU는 고성능으로 바꾸면 불리할 수 있어 자동 변경에서 뺐습니다.", "AMD 칩셋 드라이버와 Xbox Game Bar를 최신으로 유지하세요.");
            else if (!PowerPlan.IsImprovable(f.PowerPlan)) Add(Level.Good, "power", "전원 설정", f.PowerPlan == PowerPlan.HighPerformance ? "고성능입니다." : "제조사나 사용자가 만든 설정을 쓰고 있어 그대로 두는 편이 낫습니다.");
            else Add(Level.Info, "power", "전원 설정이 고성능이 아닙니다", "효과는 PC마다 다르지만 CPU 속도가 늦게 올라가는 현상을 줄일 수 있습니다.", f.HighPerformanceExists ? "[자동으로 고치기]로 바꿀 수 있습니다." : "Windows 설정 > 시스템 > 전원에서 최고 성능을 고르세요.");
            if (f.HasBattery) Add(Level.Info, "battery", "노트북으로 보입니다", "배터리가 있습니다.", "충전기를 연결하고 제조사 프로그램에서 성능 모드를 켠 뒤 게임하세요.");
            if (f.BackgroundCapture.Is(1)) Add(Level.Warning, "capture", "Windows가 게임을 계속 녹화하고 있습니다", "백그라운드 녹화가 켜져 있습니다.", "[자동으로 고치기]로 끌 수 있습니다.");
            else if (!f.GameDvr.Is(0)) Add(Level.Info, "capture", "Windows 게임 녹화 기능이 켜져 있습니다", "녹화 중이 아니면 영향은 작습니다.", "Win+G 녹화를 쓰지 않는다면 [자동으로 고치기]로 끄세요.");
            if (f.GameMode.Is(0)) Add(Level.Info, "game-mode", "Windows 게임 모드가 꺼져 있습니다", "게임 중 업데이트 같은 뒤쪽 작업을 줄여 주는 기능입니다.", "[자동으로 고치기]로 켤 수 있습니다.");
            if (f.CoreIsolation == true) Add(Level.Info, "core-isolation", "메모리 무결성이 켜져 있습니다", "보안 기능이며 프레임이 조금 낮아질 수 있습니다.", "보안을 낮추는 일이라 끄기를 권하지 않습니다.");
            if (f.UptimeDays > 7) Add(Level.Info, "uptime", "PC를 오래 켜 두었습니다", $"마지막 재시작 후 {f.UptimeDays:0}일 지났습니다.", "시스템 종료가 아니라 [다시 시작]을 한 뒤 비교해 보세요.");
            if (f.CpuName != null && Regex.IsMatch(f.CpuName, @"i[579]-1[34]\d{3}")) Add(Level.Info, "intel-bios", "인텔 13·14세대 CPU입니다", "이 세대의 일부 데스크톱 CPU는 전압 문제로 불안정해진 사례가 있습니다.", "메인보드 제조사의 최신 BIOS가 있는지 확인하세요.");

            bool any = false;
            foreach (var (name, programs) in ProgramGroups)
            {
                var found = f.Programs.Where(p => programs.Contains(p, StringComparer.OrdinalIgnoreCase)).ToList();
                if (found.Count == 0) continue;
                any = true;
                Add(Level.Info, "programs", name + "이 켜져 있습니다", "감지한 프로그램: " + string.Join(", ", found), "끈 상태와 켠 상태를 비교해 보세요. 차이가 없으면 다시 켜도 됩니다.");
            }
            if (!any) Add(Level.Good, "programs", "함께 켜진 프로그램", "영향을 주는 것으로 알려진 프로그램은 없습니다.");

            if (f.GameSettings == null) Add(Level.Unknown, "settings", "배그 그래픽 설정", "배그 설정 파일을 찾지 못했습니다.");
            else
            {
                string Value(string key) => f.GameSettings.TryGetValue(key, out string v) ? v : "";
                int hz = f.RefreshRate;
                double? limit = Value("InGameFrameRateLimitType") == "Customizable" && double.TryParse(Value("InGameCustomFrameRateLimit"), NumberStyles.Float, CultureInfo.InvariantCulture, out double l) ? l : (double?)null;
                if (hz > 0 && (limit == null || limit > hz * 1.1)) Add(Level.Info, "frame-limit", "프레임 제한을 걸면 출렁임이 줄어듭니다", $"모니터는 초당 {hz}장까지 보여 줍니다." + (limit == null ? "" : $" 지금 제한은 {limit:0}입니다."), $"배그 설정 > 그래픽에서 최대 프레임을 사용자 지정 {hz} 근처로 맞추세요.");
                var heavy = new[] { ("sg.ShadowQuality", "그림자"), ("sg.EffectsQuality", "효과"), ("sg.FoliageQuality", "나무"), ("sg.PostProcessQuality", "포스트 프로세싱"), ("sg.ViewDistanceQuality", "가시 거리") }
                    .Where(x => int.TryParse(Value(x.Item1), out int q) && q >= 3).Select(x => x.Item2).ToList();
                if (heavy.Count > 0) Add(Level.Info, "graphics", "프레임에 영향을 주는 배그 옵션이 높습니다", "높음 이상: " + string.Join(", ", heavy), "이 항목을 매우 낮음으로 바꾸고 비교해 보세요.");
            }
            return r;
        }
    }
}
