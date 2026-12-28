using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace FrameDropChecker
{
    public sealed class DipEvent
    {
        public DateTime Start, End;
        public int Seconds;
        public double LowestFps, WorstMs;
        /// <summary>프레임은 떨어지지 않고 화면만 잠깐 멈췄는지.</summary>
        public bool Froze;
        public string Cause;
        public string Program;
        public double? LowestMemoryMB, GameMemoryMB, TopMemoryMB;
        public string MemoryProgram;
        /// <summary>얼마나 크게, 오래 느껴졌는지. 프레임은 그대로인데 멈춘 것도 0이 되지 않는다.</summary>
        internal double Effect(double normal) => Seconds * Math.Max(1, normal - LowestFps);
    }

    public sealed class SessionResult
    {
        public int GameSeconds, PlaySeconds, LoadingSkipped, LobbySeconds;
        public double? NormalFps, FastFps, OnePercentLow;
        public bool Usable;
        public string Problem = "", Todo = "다시 점검하면서 한 판 이상 하세요.";
        public List<DipEvent> Events = new List<DipEvent>();
        public List<(string Cause, int Count, int Seconds)> Causes = new List<(string, int, int)>();
        /// <summary>로비와 불러오는 화면을 뺀, 그래프에 그릴 경기 구간.</summary>
        public List<Sample> Play = new List<Sample>();
        public string MainCause => Causes.Count == 0 ? null : Causes[0].Cause;
    }

    /// <summary>1초 기록에서 프레임 급락을 찾고, 그 순간에만 나타난 변화로 원인을 가린다.</summary>
    public static class DipAnalyzer
    {
        const double DipRatio = 0.7;
        internal const string MainPrefix = "주된 원인 추정: ";
        const int MinimumPlaySeconds = 60, MinimumLobbySeconds = 20, ShortLobbySeconds = 8, LoadingNearLobbySeconds = 30, AfterLoadingSeconds = 30, BootSeconds = 60, BootLobbySeconds = 180;

        static readonly (string Id, Func<Sample, double?, bool?> Test)[] Causes =
        {
            ("cpu-throttle", (s, v) => s.CpuLimit == null && s.CpuPerformance == null ? (bool?)null : s.CpuLimit < 95 || s.CpuPerformance < 95 && s.CpuTotal > 30),
            ("gpu-heat", (s, v) => s.GpuHot),
            ("gpu-power", (s, v) => s.GpuPowerCut),
            ("memory", (s, v) => s.MemoryFreeMB == null ? (bool?)null : s.MemoryFreeMB < 1000 || s.CommitPercent > 92 || s.PagesIn > 2000 && s.MemoryFreeMB < 2000),
            ("disk", (s, v) => s.DiskReadMs == null ? (bool?)null : s.DiskReadMs > 25 && s.DiskReadMBs >= 0.5),
            ("background", (s, v) => s.OtherCpu == null ? (bool?)null : s.OtherCpu > 15),
            ("driver", (s, v) => s.DriverTime == null ? (bool?)null : s.DriverTime > 5),
            ("video-memory", (s, v) => s.VideoMemoryMB == null || v == null ? (bool?)null : s.VideoMemoryMB > v * 0.95)
        };

        public static SessionResult Analyze(IReadOnlyList<Sample> samples, double? videoMemoryMB)
        {
            var result = new SessionResult { GameSeconds = samples.Count(s => s.Game) };
            if (result.GameSeconds == 0) { result.Problem = "기록하는 동안 배그가 켜지지 않았습니다."; return result; }
            if (samples.All(s => s.Fps == null)) { result.Problem = "배그의 초당 화면 수를 읽지 못했습니다."; return result; }
            if (samples.All(s => !(s.Fps > 0))) { result.Problem = "배그의 화면 신호를 찾지 못했습니다."; return result; }

            // 창을 바꾸는 순간과 게임을 막 켠 때는 급락이 아니므로 뺀다.
            var active = new List<Sample>();
            for (int i = 0; i < samples.Count; i++)
            {
                bool steady = true;
                for (int k = Math.Max(0, i - 2); k <= Math.Min(samples.Count - 1, i + 2); k++) steady &= samples[k].Game && samples[k].Foreground;
                if (steady && samples[i].Fps != null) active.Add(samples[i]);
            }
            var lobby = FindLobby(active);
            active = SkipBoot(samples, active, lobby, out var bootEnds);
            var play = active.Where(s => !lobby.Contains(s)).ToList();
            // 30이나 60으로 고정하고 게임하는 PC에서는 로비와 경기를 나눌 수 없으므로 빼지 않는다.
            if (lobby.Count > 0 && (play.Count == 0 || Top(play, 0.8) < Median(lobby.Select(s => s.Fps)) * 1.1)) { lobby.Clear(); play = active; }
            result.LobbySeconds = lobby.Count;
            result.PlaySeconds = play.Count;
            if (play.Count < MinimumPlaySeconds) {
                int behind = samples.Count(s => s.Game && !s.Foreground);
                result.Problem = $"경기 기록이 {play.Count}초뿐입니다." + (behind > play.Count ? $" 배그가 다른 창 뒤에 있던 {behind}초는 뺐습니다." : "");
                return result;
            }

            // 급락이 경기의 대부분인 PC에서도 평소 값을 놓치지 않도록 중앙값이 아니라 상위 20% 지점을 기준으로 삼는다.
            double normal = Top(play, 0.8);
            result.FastFps = Top(play, 0.9);
            bool Low(Sample s) => s.Fps < normal * DipRatio || s.WorstMs > Math.Max(100, 5000 / normal);
            // 불러오는 화면만 잘라내고, 바로 이어지는 낮은 프레임은 급락으로 남긴다.
            var loading = FindLoading(play, lobby, bootEnds, Low);
            result.LoadingSkipped = Group(play.Where(loading.Contains)).Count;
            var dips = Group(play.Where(s => Low(s) && !loading.Contains(s)));
            var excluded = new HashSet<Sample>(dips.SelectMany(g => g).Concat(loading));
            var calm = play.Where(s => !excluded.Contains(s)).ToList();
            if (calm.Count == 0) { result.Problem = "비교할 평소 구간이 없습니다."; return result; }

            result.Usable = true;
            result.Play = play.Where(s => !loading.Contains(s)).ToList();
            result.NormalFps = Median(calm.Select(s => s.Fps));
            var frames = play.Where(s => !loading.Contains(s) && s.FrameTimes != null).SelectMany(s => s.FrameTimes).OrderBy(x => x).ToList();
            if (frames.Count > 0) result.OnePercentLow = 1000.0 / frames[Math.Min(frames.Count - 1, (int)(frames.Count * 0.99))];

            foreach (var g in dips)
            {
                string cause = FindCause(g, calm, videoMemoryMB);
                var most = g.OrderByDescending(s => s.TopMemoryMB ?? 0).First();
                result.Events.Add(new DipEvent
                {
                    Start = g[0].Time, End = g.Last().Time, Seconds = (int)Math.Round((g.Last().Time - g[0].Time).TotalSeconds) + 1,
                    LowestFps = g.Min(s => s.Fps.Value), WorstMs = g.Max(s => s.WorstMs ?? 0), Froze = g.All(s => s.Fps >= normal * DipRatio), Cause = cause,
                    LowestMemoryMB = g.Min(s => s.MemoryFreeMB), GameMemoryMB = g.Max(s => s.GameMemoryMB), TopMemoryMB = most.TopMemoryMB, MemoryProgram = most.TopMemoryProgram,
                    Program = cause == "background" ? g.Where(s => s.TopProgram != null).GroupBy(s => s.TopProgram).OrderByDescending(x => x.Sum(s => s.TopCpu ?? 0)).Select(x => x.Key).FirstOrDefault() : null
                });
            }
            result.Causes = result.Events.GroupBy(e => e.Cause).Select(g => (g.Key, g.Count(), g.Sum(e => e.Seconds))).OrderByDescending(x => x.Item3).ToList();
            return result;
        }

        static double Top(List<Sample> list, double share) => list.Select(s => s.Fps.Value).OrderBy(x => x).ElementAt((int)(list.Count * share));

        // 게임을 켜는 것까지 기록되었으면 로고와 접속 화면, 곧 첫 로비가 나오기 전은 모두 뺀다.
        static List<Sample> SkipBoot(IReadOnlyList<Sample> samples, List<Sample> active, HashSet<Sample> lobby, out List<Sample> ends)
        {
            ends = new List<Sample>();
            for (int i = 1; i < samples.Count; i++)
            {
                if (!samples[i].Game || samples[i - 1].Game) continue;
                DateTime start = samples[i].Time, until = start.AddSeconds(BootSeconds);
                // 로고 영상도 30이나 60에 고정될 수 있으므로, 켠 지 3분 안에 시작한 고정 구간 중 마지막을 첫 로비로 본다.
                var first = Group(lobby.OrderBy(s => s.Time)).Select(g => g[0]).LastOrDefault(s => s.Time >= start && (s.Time - start).TotalSeconds <= BootLobbySeconds);
                if (first != null && first.Time > until) until = first.Time;
                active = active.Where(s => s.Time < start || s.Time >= until).ToList();
                var end = active.FirstOrDefault(s => s.Time >= until);
                if (end != null) ends.Add(end);
            }
            lobby.IntersectWith(active);
            return active;
        }

        static bool Between(Sample before, Sample after, double from, double to) { double t = (after.Time - before.Time).TotalSeconds; return t >= from && t <= to; }

        // 로비는 30 또는 60에 붙어 이어진다. 렉은 값이 흔들리므로 오래 붙어 있지 않는다.
        // 멈춘 화면(불러오기)과 맞닿아 있으면 짧아도 로비로 본다.
        static HashSet<Sample> FindLobby(List<Sample> active)
        {
            var lobby = new HashSet<Sample>();
            var freezes = Group(active.Where(s => s.Fps < 5)).Where(g => g.Count >= 4).SelectMany(g => new[] { g[0], g.Last() }).ToList();
            for (int i = 0; i < active.Count; i++)
            {
                if (!IsSteady(active, i)) continue;
                int end = i;
                while (end + 1 < active.Count && IsSteady(active, end + 1)) end++;
                // 경계의 1~2초는 앞뒤가 섞여 판정에서 빠지므로 같은 값이면 로비에 붙인다.
                double level = active[i].Fps.Value;
                while (i > 0 && !lobby.Contains(active[i - 1]) && Math.Abs(active[i - 1].Fps.Value - level) <= 3) i--;
                while (end + 1 < active.Count && Math.Abs(active[end + 1].Fps.Value - level) <= 3) end++;
                if (i <= 5 || end >= active.Count - 6 || end - i + 1 >= MinimumLobbySeconds || end - i + 1 >= ShortLobbySeconds && freezes.Any(f => Between(f, active[i], 0, 15) || Between(active[end], f, 0, 15))) lobby.UnionWith(active.GetRange(i, end - i + 1));
                i = end;
            }
            return lobby;
        }

        static bool IsSteady(List<Sample> all, int index)
        {
            var near = new List<double>();
            for (int i = Math.Max(0, index - 5); i <= Math.Min(all.Count - 1, index + 5); i++)
                if (Math.Abs((all[i].Time - all[index].Time).TotalSeconds) <= 6) near.Add(all[i].Fps.Value);
            double middle = Median(near.Select(x => (double?)x)).Value, now = all[index].Fps.Value;
            if (Math.Abs(middle - 60) > 2 && Math.Abs(middle - 30) > 1.5) return false;
            return Math.Abs(now - middle) <= 3 && near.Count(x => Math.Abs(x - middle) <= 3) >= near.Count * 0.7;
        }

        static List<List<Sample>> Group(IEnumerable<Sample> samples)
        {
            var groups = new List<List<Sample>>();
            foreach (var s in samples)
                if (groups.Count > 0 && Between(groups.Last().Last(), s, 0, 3)) groups.Last().Add(s); else groups.Add(new List<Sample> { s });
            return groups;
        }

        // 로비에서 경기로, 경기에서 로비로 넘어갈 때 화면이 멈춘 구간과 그 앞 몇 초, 맵이 마저 들어오는 뒤 30초. 경기 한가운데의 멈춤은 렉이다.
        static HashSet<Sample> FindLoading(List<Sample> play, HashSet<Sample> lobby, List<Sample> bootEnds, Func<Sample, bool> low)
        {
            var edges = new List<Sample>(bootEnds);
            foreach (var run in Group(lobby.OrderBy(s => s.Time))) { edges.Add(run[0]); edges.Add(run.Last()); }
            foreach (var run in Group(play.Where(s => s.Fps < 5)).Where(g => g.Count >= 4))
                if (edges.Any(e => Between(e, run[0], 0, LoadingNearLobbySeconds) || Between(run.Last(), e, 0, LoadingNearLobbySeconds))) { edges.Add(run[0]); edges.Add(run.Last()); }
            var inside = Group(play.Where(s => s.Fps < 5)).Where(g => g.Count >= 4 && edges.Contains(g[0])).SelectMany(g => g);
            return new HashSet<Sample>(inside.Concat(play.Where(s => low(s) && edges.Any(e => Between(e, s, 0, AfterLoadingSeconds) || Between(s, e, 0, 5)))));
        }

        static string FindCause(List<Sample> dip, List<Sample> calm, double? videoMemoryMB)
        {
            foreach (var (id, test) in Causes)
            {
                double? now = Share(dip, test, videoMemoryMB), usual = Share(calm, test, videoMemoryMB);
                // 평소에도 똑같이 나타나는 현상은 급락의 원인으로 보지 않는다.
                if (now >= 0.3 && (usual == null || usual < 0.2 || now >= usual * 1.5)) return id;
            }
            // 다른 프로그램이 늘 바쁜 PC에서는 평소보다 훨씬 자주 치솟았는지 본다. 1~2초는 평소의 튐과 우연히 겹치기 쉬워 뺀다.
            // 그래픽카드가 꽉 차 배그가 느려지면 남은 CPU를 다른 프로그램이 더 쓰는데, 이것은 결과이지 원인이 아니다.
            if (dip.Count >= 3 && Median(calm.Select(s => s.OtherCpu)) * 1.5 + 10 is double high && Median(dip.Select(s => s.OtherCpu)) > Math.Max(high, 15)
                && Share(dip, (s, v) => s.OtherCpu > high, null) >= Share(calm, (s, v) => s.OtherCpu > high, null) * 2.5 && !(Median(dip.Select(s => s.Gpu)) >= 95)) return "background";
            double? gpu = Median(dip.Select(s => s.Gpu));
            if (gpu == null) return "unknown";
            return gpu >= 95 ? "gpu" : gpu < 85 ? "cpu" : "mixed";
        }

        static double? Share(List<Sample> list, Func<Sample, double?, bool?> test, double? videoMemoryMB)
        {
            var known = list.Select(s => test(s, videoMemoryMB)).Where(x => x != null).ToList();
            return known.Count == 0 ? (double?)null : known.Count(x => x == true) / (double)known.Count;
        }

        public static double? Median(IEnumerable<double?> values)
        {
            var v = values.Where(x => x != null).Select(x => x.Value).OrderBy(x => x).ToList();
            if (v.Count == 0) return null;
            return v.Count % 2 == 1 ? v[v.Count / 2] : (v[v.Count / 2 - 1] + v[v.Count / 2]) / 2;
        }

        public static string CauseName(string id)
        {
            switch (id)
            {
                case "cpu-throttle": return "CPU 속도가 강제로 낮아짐";
                case "gpu-heat": return "그래픽카드가 뜨거워 속도를 낮춤";
                case "gpu-power": return "그래픽카드에 전력이 모자람";
                case "memory": return "메모리 부족";
                case "disk": return "저장장치에서 읽는 속도가 느림";
                case "background": return "다른 프로그램이 CPU를 많이 씀";
                case "driver": return "장치 드라이버가 CPU를 붙잡음";
                case "video-memory": return "그래픽 메모리가 가득 참";
                case "gpu": return "그래픽카드 성능 한계";
                case "cpu": return "CPU 성능 한계 (메모리 용량 부족은 아님)";
                case "mixed": return "CPU와 그래픽카드가 함께 바쁨";
                default: return "원인을 가르지 못함";
            }
        }

        // 끄거나 지우면 게임에서 튕기거나 제재받을 수 있는 게임 보안 프로그램. 여기 없는 것도 있으므로, 모르는 프로그램은 끄라고 하지 않는다.
        static readonly Regex GameSecurity = new Regex(@"^(BEService|EasyAntiCheat|EAAntiCheat|GameMon|xhunter|(zksvc|vgc|vgtray)$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        static string Remedy(string id, IReadOnlyList<Finding> facts, IReadOnlyList<string> programs, double? lowestMemoryMB)
        {
            switch (id)
            {
                case "cpu-throttle": return "CPU 쿨러와 BIOS 전력 제한을 확인하세요.";
                case "gpu-heat": return HeatTodo;
                case "gpu-power": return PowerTodo;
                case "memory":
                    // 남은 메모리는 넉넉한데 걸렸다면 용량이 아니라 가상 메모리를 합친 한도가 찬 것이다.
                    if (lowestMemoryMB >= 2000) return "시스템 고급 설정 > 성능 > 가상 메모리에서 자동 관리를 켜세요.";
                    return "브라우저처럼 직접 켠 프로그램만 끄세요." + (facts.Any(x => x.Id == "memory-size" && x.Level == Level.Good) ? "" : " 반복되면 메모리를 32GB로 늘리세요.");
                case "disk": return facts.Any(x => x.Id == "disk" && x.Level == Level.Good) ? "게임 중 다운로드를 멈추고 SSD 빈 공간을 확인하세요." : "배그를 SSD로 옮기고 게임 중 다운로드를 멈추세요.";
                case "background":
                    if (programs.Any(p => GameSecurity.IsMatch(p))) return "게임 보안 프로그램은 끄거나 지우지 마세요. PC를 다시 시작하고, 계속되면 배그 고객지원에 문의하세요.";
                    if (programs.Contains("MsMpEng", StringComparer.OrdinalIgnoreCase)) return "Windows 바이러스 검사(MsMpEng)입니다. 끄지 말고 끝난 뒤 게임하세요.";
                    if (programs.Any(FactRules.IsSecurity)) return "보안 프로그램은 끄지 마세요. PC를 다시 시작한 뒤 다시 점검하세요.";
                    return "직접 켠 프로그램이면 끄세요. 모르는 프로그램이면 끄지 마세요.";
                case "driver": return "랜카드, 사운드, 칩셋 드라이버를 업데이트하세요.";
                case "video-memory": return "배그 텍스처를 한 단계 낮추세요.";
                case "gpu": return "배그 렌더링 스케일, 안티앨리어싱, 그림자를 낮추세요.";
                case "cpu":
                    var suspects = facts.Where(x => x.Level == Level.Critical && new[] { "memory-speed", "memory-single", "disk-hdd" }.Contains(x.Id)).ToList();
                    return suspects.Count > 0
                        ? string.Join(" ", suspects.Select(x => x.Todo))
                        : "배그 그림자·효과·가시 거리를 매우 낮음으로 바꾸세요.";
                case "mixed": return "배그 그래픽 옵션을 모두 매우 낮음으로 바꾸세요.";
                default: return "PC를 다시 시작한 뒤 다시 점검하세요.";
            }
        }

        const string HeatTodo = "그래픽카드 팬과 먼지를 확인하고 오버클럭을 끄세요.";
        const string PowerTodo = "보조전원 케이블을 다시 꽂으세요. 그대로면 파워를 점검받으세요.";

        /// <summary>급락과 상관없이, 게임하는 동안 부품이 정상으로 돌았는지 본다.</summary>
        public static List<Finding> DescribeHardware(IReadOnlyList<Sample> samples)
        {
            var r = new List<Finding>();
            var game = samples.Where(s => s.Game).ToList();
            if (game.Count < MinimumPlaySeconds) return r;
            string Time(int seconds) => seconds >= 60 ? $"{seconds / 60}분 {seconds % 60}초" : $"{seconds}초";

            int slow = game.Count(s => s.CpuLimit < 95);
            string cpuPower = game.Average(s => s.CpuPowerWatts) is double w ? $" CPU 전력은 평균 {w:0}W입니다." : "";
            if (slow >= game.Count * 0.05) r.Add(new Finding(Level.Warning, "cpu-speed", "게임 중 CPU 속도가 강제로 낮아졌습니다", $"{Time(game.Count)} 중 {Time(slow)} 동안 열이나 전력 제한에 걸렸습니다." + cpuPower, "CPU 쿨러와 BIOS 전력 제한을 확인하세요."));
            else if (game.Any(s => s.CpuLimit != null)) r.Add(new Finding(Level.Good, "cpu-speed", "게임 중 CPU 속도", "정상입니다." + cpuPower));

            if (game.All(s => s.GpuTemp == null))
            {
                r.Add(new Finding(Level.Unknown, "gpu-sensor", "게임 중 그래픽카드 온도와 전력", "기록이 없습니다.", "기본 모드로 한 판 이상 점검하세요. (NVIDIA 전용)"));
                return r;
            }
            int hot = game.Count(s => s.GpuHot == true), cut = game.Count(s => s.GpuPowerCut == true);
            string values = $"온도 평균 {game.Average(s => s.GpuTemp):0}도, 최고 {game.Max(s => s.GpuTemp):0}도."
                + (game.Average(s => s.GpuPowerPercent) is double p ? $" 전력 평균 {p:0}%, 최고 {game.Max(s => s.GpuPowerPercent):0}%." : "");
            if (hot >= game.Count * 0.05) r.Add(new Finding(Level.Critical, "gpu-heat", "그래픽카드가 뜨거워 속도를 낮췄습니다", $"{Time(game.Count)} 중 {Time(hot)}. " + values, HeatTodo));
            if (cut >= 3) r.Add(new Finding(Level.Critical, "gpu-power", "그래픽카드에 전력이 제대로 들어오지 않습니다", $"{Time(game.Count)} 중 {Time(cut)}. " + values, PowerTodo));
            if (r.All(x => x.Id != "gpu-heat" && x.Id != "gpu-power")) r.Add(new Finding(Level.Good, "gpu-sensor", "게임 중 그래픽카드 온도와 전력", values));
            return r;
        }

        // 배그 설정 파일은 읽지 않는다. 기록한 프레임이 모니터보다 높으면 제한이 없거나 높은 것이다.
        public static Finding FrameLimit(SessionResult s, int hz) => !s.Usable || hz <= 0 || !(s.FastFps > hz * 1.1) ? null
            : new Finding(Level.Info, "frame-limit", "프레임 제한을 권합니다", $"모니터 {hz}Hz, 최고 {s.FastFps:0} 프레임.", $"배그 설정 > 그래픽에서 최대 프레임을 {hz}에 맞추세요.");

        public static List<Finding> Describe(SessionResult s, IReadOnlyList<Finding> facts)
        {
            var r = new List<Finding>();
            if (!s.Usable) { r.Add(new Finding(Level.Unknown, "session", "프레임 급락은 확인하지 못했습니다", s.Problem, s.Todo)); return r; }
            if (s.Events.Count == 0 && s.NormalFps < s.FastFps * DipRatio)
            {
                r.Add(new Finding(Level.Info, "session", "프레임이 전체적으로 낮습니다", $"평소 {s.NormalFps:0}, 최고 {s.FastFps:0} 프레임입니다.", "메모리와 CPU 항목을 먼저 확인하세요."));
                return r;
            }
            if (s.Events.Count == 0)
            {
                r.Add(new Finding(Level.Good, "session", "프레임 급락이 없었습니다", $"평소 {s.NormalFps:0} 프레임입니다."));
                return r;
            }
            for (int i = 0; i < s.Causes.Count; i++)
            {
                var (cause, count, seconds) = s.Causes[i];
                var events = s.Events.Where(e => e.Cause == cause).ToList();
                var programs = events.Where(e => e.Program != null).Select(e => e.Program).Distinct().ToList();
                string names = string.Join(", ", programs.Take(3));
                string drop = events.All(e => e.Froze) ? $"가장 긴 멈춤 {events.Max(e => e.WorstMs) / 1000:0.0}초." : $"{s.NormalFps:0} → {events.Min(e => e.LowestFps):0} 프레임.";
                string evidence = $"급락 {s.Events.Count}번 중 {count}번, {seconds}초. {drop}" + (names == "" ? "" : $" 프로그램: {names}");
                double? lowest = events.Min(e => e.LowestMemoryMB);
                if (cause == "memory")
                {
                    var most = events.OrderByDescending(e => e.TopMemoryMB ?? 0).First();
                    if (lowest != null) evidence += $" 남은 메모리 {lowest:0}MB.";
                    if (most.MemoryProgram != null) evidence += $" 배그 {most.GameMemoryMB / 1024:0.0}GB, {most.MemoryProgram} {most.TopMemoryMB / 1024:0.0}GB 사용.";
                }
                r.Add(new Finding(i == 0 ? Level.Critical : Level.Warning, "cause-" + cause, (i == 0 ? MainPrefix : "") + CauseName(cause), evidence, Remedy(cause, facts, programs, lowest)));
            }
            return r;
        }
    }
}
