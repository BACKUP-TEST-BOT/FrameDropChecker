using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text;
using System.Web.Script.Serialization;

namespace FrameDropChecker
{
    /// <summary>인터넷 없이 열리는 HTML 한 장짜리 결과. PC 이름, 사용자 이름, 일련번호는 넣지 않는다.</summary>
    public static class ReportWriter
    {
        static readonly (Level Level, string Name, string Icon, string Css)[] Levels =
        { (Level.Critical, "먼저 해결", "✕", "critical"), (Level.Warning, "확인 필요", "!", "warning"), (Level.Info, "참고", "i", "info"), (Level.Unknown, "확인 못 함", "?", "unknown"), (Level.Good, "정상", "✓", "good") };

        public static List<Finding> Sort(IEnumerable<Finding> all) => all.OrderBy(x => (int)x.Level).ToList();

        /// <summary>결과 화면에 보일 항목. 램 검사는 사람이 직접 시킨 일이므로, 정상이거나 다른 문제가 많아도 결과를 보인다.</summary>
        public static List<Finding> Summary(IReadOnlyList<Finding> all)
        {
            var shown = all.Where(x => x.Level == Level.Critical || x.Level == Level.Warning).Take(5).ToList();
            bool clear = shown.Count == 0;
            shown.AddRange(all.Where(x => x.Id == "session").ToList());
            if (clear) shown.AddRange(all.Where(x => x.Level == Level.Info && x.Id != "session").Take(3).ToList());
            shown.AddRange(all.Where(x => x.Id == "memory-test" && x.Level != Level.Unknown && !shown.Contains(x)).ToList());
            return shown;
        }

        public static string Headline(IReadOnlyList<Finding> all)
        {
            var first = Sort(all).FirstOrDefault(x => x.Level == Level.Critical || x.Level == Level.Warning);
            // 프레임을 재지 못했거나 전체적으로 낮으면 문제가 없다고 하지 않는다.
            return (first ?? all.FirstOrDefault(x => x.Id == "session" && x.Level != Level.Good))?.Title ?? "뚜렷한 문제를 찾지 못했습니다";
        }

        public static string Build(SystemFacts facts, IReadOnlyList<Finding> findings, IReadOnlyList<Sample> samples, SessionResult session)
        {
            string E(object text) => WebUtility.HtmlEncode(Convert.ToString(text));
            var html = new StringBuilder();
            html.Append("<!DOCTYPE html><html lang=\"ko\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"><title>프레임 점검 결과</title><style>").Append(Resource("report.css")).Append("</style></head><body><main>");
            html.Append($"<h1>{E(Headline(findings))}</h1><p class='sub'>{DateTime.Now:yyyy-MM-dd HH:mm} 점검, 버전 {Updater.Current.ToString(3)}");
            if (session.Usable) html.Append($", 경기 {session.PlaySeconds / 60}분 기록, 평소 {session.NormalFps:0} 프레임, 하위 1% {session.OnePercentLow:0} 프레임");
            html.Append("</p>");

            foreach (var level in Levels)
            {
                var items = findings.Where(x => x.Level == level.Level).ToList();
                if (items.Count == 0) continue;
                html.Append($"<details{(level.Level <= Level.Info || level.Level == Level.Unknown && items.Any(x => x.Id == "session") ? " open" : "")}><summary>{level.Name} <span>{items.Count}건</span></summary><ul>");
                foreach (var x in items)
                    html.Append($"<li><span class='mark {level.Css}' aria-hidden='true'>{level.Icon}</span><div><h3>{E(x.Title)}</h3><p>{E(x.Evidence)}</p>{(x.Todo == "" ? "" : $"<p><b>해결</b> {E(x.Todo)}</p>")}</div></li>");
                html.Append("</ul></details>");
            }

            if (session.Usable && session.Events.Count > 0)
            {
                html.Append("<h2>프레임이 급락한 순간</h2><div class='scroll'><table><thead><tr><th>시각</th><th>길이</th><th>최저 프레임</th><th>가장 긴 멈춤</th><th>원인 추정</th></tr></thead><tbody>");
                foreach (var e in session.Events.OrderByDescending(x => x.Effect(session.NormalFps.Value)).Take(30).OrderBy(x => x.Start))
                    html.Append($"<tr><td>{e.Start:HH:mm:ss}</td><td>{e.Seconds}초</td><td>{e.LowestFps:0}</td><td>{e.WorstMs:0}ms</td><td>{E(DipAnalyzer.CauseName(e.Cause) + (e.Program == null ? "" : " (" + e.Program + ")"))}</td></tr>");
                html.Append("</tbody></table></div>");
                if (session.Events.Count > 30) html.Append($"<p class='note'>{session.Events.Count}번 중 영향이 큰 30번</p>");
            }
            if (session.LoadingSkipped > 0) html.Append($"<p class='note'>맵 로딩 {session.LoadingSkipped}개 구간 제외</p>");
            if (session.Usable && session.LobbySeconds > 0) html.Append($"<p class='note'>로비로 보이는 {session.LobbySeconds}초 제외. 경기 중이었다면 배그와 그래픽 드라이버의 프레임 제한을 확인하세요.</p>");

            if (samples.Any(s => s.Game))
            {
                if (session.Events.Count > 0) html.Append("<h2>시간에 따른 변화</h2><p class='note'><span class='swatch'></span>회색: 프레임 급락 구간</p>");
                else html.Append("<h2>시간에 따른 변화</h2>");
                html.Append("<div id='charts'></div><details id='tablebox'><summary>그래프 값을 표로 보기</summary><div class='scroll'><table id='datatable'></table></div></details>");
            }

            html.Append("<h2>PC 구성</h2><div class='scroll'><table>");
            foreach (var (name, value) in new[]
            {
                ("CPU", facts.CpuName), ("그래픽카드", string.Join(", ", facts.Gpus.Select(g => g.Name))),
                ("메모리", facts.Memory.Count == 0 ? null : $"{facts.MemoryGB:0}GB, {facts.Memory.Count}개, 속도 {facts.MemorySpeed}"),
                ("배그 드라이브", facts.GameDrive == null ? null : $"{facts.GameDrive}: {facts.DiskType}"),
                ("모니터", facts.RefreshRate == 0 ? null : facts.RefreshRate + "Hz")
            }) html.Append($"<tr><th>{name}</th><td>{E(string.IsNullOrEmpty(value) ? "확인 못 함" : value)}</td></tr>");
            html.Append("</table></div><h2>참고</h2><p class='note'>원인은 추정입니다. 한 번에 하나씩 바꾸고 다시 점검하세요.</p></main>");
            if (samples.Any(s => s.Game))
                html.Append("<script>const P=").Append(ChartData(samples, session)).Append(";\n").Append(Resource("report.js")).Append("</script>");
            return html.Append("</body></html>").ToString();
        }

        static string ChartData(IReadOnlyList<Sample> samples, SessionResult session)
        {
            int size = Math.Max(1, (int)Math.Ceiling(samples.Count / 900.0));
            var points = new List<object[]>();
            for (int i = 0; i < samples.Count; i += size)
            {
                var part = samples.Skip(i).Take(size).ToList();
                object Average(Func<Sample, double?> get, double divide = 1) { double? v = part.Average(get); return v == null ? null : (object)Math.Round(v.Value / divide, 1); }
                // 프레임은 평균을 내면 급락이 가려지므로 구간의 최저값을 쓴다.
                double? low = part.Min(s => s.Fps);
                points.Add(new[]
                {
                    part[0].Time.ToString("HH:mm:ss"), session.Events.Any(e => e.Start <= part.Last().Time && e.End >= part[0].Time) ? 1 : 0,
                    low == null ? null : (object)Math.Round(low.Value), Average(s => s.Gpu), Average(s => s.CoreMax), Average(s => s.OtherCpu),
                    Average(s => s.MemoryFreeMB, 1024), Average(s => s.VideoMemoryMB, 1024), Average(s => s.DiskReadMs),
                    Average(s => s.GpuTemp), Average(s => s.GpuPowerPercent), Average(s => s.CpuPowerWatts)
                });
            }
            return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(points).Replace("<", "\\u003c");
        }

        static string Resource(string name)
        {
            using (var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream(name), Encoding.UTF8)) return reader.ReadToEnd();
        }
    }
}
