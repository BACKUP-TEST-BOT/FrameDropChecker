using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace FrameDropChecker
{
    /// <summary>
    /// 버튼 하나로 점검, 결과, 해결을 차례로 진행하는 창.
    /// 배그가 켜지면 GameWatch가 언제든 이 프로그램을 끝낸다. 기본 모드는 그래픽카드 온도와 전력을 더 기록할 뿐, 꺼지는 것은 같다.
    /// </summary>
    public sealed class MainForm : Form
    {
        enum Step { Ready, Working, Started, Done, Fixed }

        readonly UserContext user;
        readonly SettingFixer fixer;
        /// <summary>화면 양옆 여백.</summary>
        internal const int Side = 44;
        // LinkLabel은 글자 양옆을 조금 비우므로, 그만큼 밖으로 밀어 다른 글과 끝을 맞춘다.
        const int LinkInset = 3;
        readonly WordLabel title = new WordLabel(), status = new WordLabel(), risk = new WordLabel();
        readonly Wave wave = new Wave();
        readonly FrameChart chart = new FrameChart();
        readonly TableLayoutPanel layout = new TableLayoutPanel(), order = new Grid(), rows = new Grid(), buttons = new Grid();
        readonly ScrollArea scroll = new ScrollArea();
        readonly CardButton action = new CardButton { Primary = true }, basic = new CardButton();
        readonly LinkLabel openReport = new LinkLabel(), openFolder = new LinkLabel(), undo = new LinkLabel(), memoryTest = new LinkLabel(), again = new LinkLabel();
        readonly Font head = Theme.Font(17, true), body = Theme.Font(15.5f), strong = Theme.Font(15.5f, true), tiny = Theme.Font(14.5f);
        /// <summary>결과 표에서 위에 선을 긋는 줄.</summary>
        readonly HashSet<int> ruled = new HashSet<int>();
        readonly WindowsRecorder recorder = new WindowsRecorder();
        readonly System.Windows.Forms.Timer countdown = new System.Windows.Forms.Timer { Interval = 1000 };
        const int CloseAfterSeconds = 15;
        Step step;
        int closeIn;
        List<FixItem> fixes = new List<FixItem>();
        string report;
        /// <summary>기록을 읽지 못해 한 번 더 분석할 수 있다. 새로 점검하면 그 기록이 지워진다.</summary>
        bool retry;
        /// <summary>화면이 바뀐 때. 두 번 누른 것이 새 화면의 버튼까지 누르지 않게 한다.</summary>
        readonly Stopwatch shown = Stopwatch.StartNew();
        bool JustShown => shown.ElapsedMilliseconds < SystemInformation.DoubleClickTime;
        string AgainText => retry ? "다시 분석하기" : "다시 점검하기";

        public MainForm(UserContext user)
        {
            this.user = user;
            fixer = new SettingFixer(user);
            SuspendLayout();
            Text = "프레임 점검기 " + Updater.Current.ToString(3);
            Font = body;
            // 치수를 모두 Theme.Px로 계산하므로 자동 배율을 쓰지 않는다.
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(Theme.Px(780), Theme.Px(700));
            StartPosition = FormStartPosition.Manual;
            BackColor = Theme.Paper; ForeColor = Theme.Ink;
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);

            int side = Theme.Px(Side);
            title.Font = Theme.Font(35, true); title.Leading = 1.05f; title.Margin = new Padding(side, Theme.Px(18), side, 0);
            status.Font = Theme.Font(17); status.ForeColor = Theme.Muted; status.Margin = new Padding(side, Theme.Px(6), side, Theme.Px(16));
            foreach (var label in new[] { title, status }) { label.AutoSize = true; label.Dock = DockStyle.Fill; }
            foreach (var picture in new Control[] { wave, chart }) { picture.Dock = DockStyle.Fill; picture.Margin = Padding.Empty; }

            BuildOrder();
            order.Margin = new Padding(side, Theme.Px(8), side, Theme.Px(20));
            rows.ColumnCount = 2; rows.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Theme.Px(236))); rows.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            rows.AutoSize = true; rows.Dock = DockStyle.Top;
            rows.CellPaint += (s, e) => { if (ruled.Contains(e.Row)) using (var pen = new Pen(Theme.Rule, Math.Max(1, Theme.Px(1)))) e.Graphics.DrawLine(pen, e.CellBounds.Left, e.CellBounds.Top, e.CellBounds.Right, e.CellBounds.Top); };
            scroll.Dock = DockStyle.Fill; scroll.Margin = new Padding(side - Theme.Px(ScrollArea.Frame), Theme.Px(10), side - Theme.Px(ScrollArea.Frame), Theme.Px(12)); scroll.AccessibleName = "점검 결과"; scroll.Controls.Add(rows);

            action.Font = basic.Font = Theme.Font(20, true); action.Dock = basic.Dock = DockStyle.Fill;
            action.Margin = Padding.Empty; basic.Margin = new Padding(Theme.Px(12), 0, 0, 0);
            action.Click += async (s, e) => await OnAction();
            basic.Text = "기본 모드로 점검 (주의)"; basic.Enabled = SensorLog.Supported;
            basic.Note = SensorLog.Supported ? "온도와 전력도 기록합니다.\n배그 중 NVIDIA 도구가 켜집니다." : "NVIDIA 그래픽카드에서만 됩니다.";
            basic.Click += async (s, e) => { if (step == Step.Ready && !JustShown && ConfirmBasic()) await Guard(() => StartRecording(true)); };
            var results = Links(AnchorStyles.Right); var tools = Links(AnchorStyles.Left);
            AddLink(results, openReport, "자세한 결과 보기", () => OpenInExplorer(report));
            AddLink(results, openFolder, "결과 파일 위치 열기", () => OpenInExplorer("/select,\"" + report + "\"", true));
            AddLink(tools, memoryTest, "램 검사하기", TestMemory);
            AddLink(tools, undo, "바꾼 설정 되돌리기", UndoFixes);
            AddLink(tools, again, AgainText, async () => await Again());
            openFolder.Margin = undo.Margin = again.Margin = new Padding(Theme.Px(22), 0, 0, 0);

            buttons.ColumnCount = 3; buttons.RowCount = 1; buttons.AutoSize = true; buttons.Dock = DockStyle.Fill;
            for (int i = 0; i < 3; i++) buttons.ColumnStyles.Add(new ColumnStyle());
            buttons.RowStyles.Add(new RowStyle());
            buttons.Controls.Add(action, 0, 0); buttons.Controls.Add(basic, 1, 0); buttons.Controls.Add(results, 2, 0);

            risk.Text = "두 모드 모두 KRAFTON 승인을 받지 않아 정지 위험이 있습니다."; risk.Font = tiny; risk.ForeColor = Theme.Muted; risk.AutoSize = true; risk.Anchor = AnchorStyles.Right; risk.Margin = new Padding(Theme.Px(16), 0, 0, 0);
            var foot = new Grid { ColumnCount = 2, RowCount = 1, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(side - Theme.Px(LinkInset), 0, side, Theme.Px(20)) };
            foot.ColumnStyles.Add(new ColumnStyle()); foot.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); foot.RowStyles.Add(new RowStyle());
            foot.Controls.Add(tools, 0, 0); foot.Controls.Add(risk, 1, 0);

            layout.Dock = DockStyle.Fill; layout.ColumnCount = 1; layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (var part in new Control[] { title, status, wave, chart, order, scroll, buttons, foot }) { layout.RowStyles.Add(new RowStyle()); layout.Controls.Add(part, 0, layout.RowStyles.Count - 1); }
            layout.RowCount = layout.RowStyles.Count;
            Controls.Add(layout);
            AcceptButton = action;
            ResumeLayout(true);
            ActiveControl = action;
            countdown.Tick += (s, e) => CountDown();
            countdown.Start();
            ShowReady();
            // 지난번에 켜 둔 기록이 있으면 버튼을 누르지 않아도 바로 결과를 만든다.
            if (recorder.HasRecording) Shown += async (s, e) => await Guard(Analyze);
            else if (recorder.WasInterrupted) Shown += async (s, e) => await Guard(async () =>
            {
                Show(Step.Working, "지난 기록을 정리하고 있습니다", "", "정리 중", false);
                await Task.Run(() => recorder.Discard());
                ShowReady();
                status.Text = "지난 점검은 기록되지 않았습니다. 다시 눌러 주세요.";
            });
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme.PaintCaption(Handle); }

        // 배율이 높은 노트북에서도 버튼이 화면 밖으로 나가지 않게 한다.
        protected override void OnLoad(EventArgs e)
        {
            var area = Screen.FromPoint(Cursor.Position).WorkingArea;
            Size = new Size(Math.Min(Width, area.Width), Math.Min(Height, area.Height));
            MinimumSize = new Size(Math.Min(Theme.Px(660), area.Width), Math.Min(Theme.Px(560), area.Height));
            Location = new Point(area.Left + (area.Width - Width) / 2, area.Top + (area.Height - Height) / 2);
            base.OnLoad(e);
        }

        static FlowLayoutPanel Links(AnchorStyles side) => new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Anchor = side, Margin = Padding.Empty };

        void AddLink(FlowLayoutPanel to, LinkLabel link, string text, Action run)
        {
            link.Text = text; link.Font = strong; link.AutoSize = true; link.Margin = Padding.Empty; link.LinkBehavior = LinkBehavior.HoverUnderline;
            link.LinkColor = link.VisitedLinkColor = Theme.Accent; link.ActiveLinkColor = Theme.Ink;
            link.LinkClicked += (s, e) => run();
            to.Controls.Add(link);
        }

        // 그림의 점과 줄이 맞도록 칸의 폭을 똑같이 나눈다.
        void BuildOrder()
        {
            var steps = new List<(string Name, string Text)> { ("1. 안전 모드", "누르고 배그를 한 판 하세요."), ("2. 결과 보기", "배그를 끄고 이 프로그램을 다시 여세요."), ("3. 램 검사", "해결되지 않으면 하세요. PC가 재부팅됩니다.") };
            if (SensorLog.Supported) steps.Add(("4. 기본 모드", "그래도 안 되면 점검하세요."));
            order.ColumnCount = steps.Count; order.RowCount = 2; order.AutoSize = true; order.Dock = DockStyle.Fill;
            order.RowStyles.Add(new RowStyle()); order.RowStyles.Add(new RowStyle());
            for (int i = 0; i < steps.Count; i++)
            {
                order.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / steps.Count));
                order.Controls.Add(new WordLabel { Text = steps[i].Name, Font = head, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, Theme.Px(5)) }, i, 0);
                order.Controls.Add(new WordLabel { Text = steps[i].Text, Font = tiny, ForeColor = Theme.Muted, Leading = 1.25f, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 0, i < steps.Count - 1 ? Theme.Px(12) : 0, 0) }, i, 1);
            }
            wave.Steps = steps.Count;
        }

        void ClearRows()
        {
            rows.SuspendLayout();
            foreach (Control old in rows.Controls.Cast<Control>().ToList()) old.Dispose();
            rows.RowStyles.Clear(); rows.RowCount = 0; ruled.Clear();
            rows.ResumeLayout();
        }

        WordLabel Cell(string text, Font font, Color color, int above, int below, int right = 0) =>
            new WordLabel { Text = text, Font = font, ForeColor = color, Leading = 1.25f, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, Theme.Px(above), Theme.Px(right), Theme.Px(below)) };

        void AddRow() { rows.RowStyles.Add(new RowStyle()); rows.RowCount = rows.RowStyles.Count; }

        void Message(string text)
        {
            ClearRows(); AddRow();
            var cell = Cell(text, body, Theme.Ink, 4, 0); rows.Controls.Add(cell, 0, 0); rows.SetColumnSpan(cell, 2);
        }

        void AddFinding(Finding x)
        {
            int row = rows.RowCount; bool todo = x.Todo != "";
            ruled.Add(row); AddRow();
            var name = Cell(x.Title.Replace(DipAnalyzer.MainPrefix, ""), strong, Theme.Ink, 12, 12, 16);
            rows.Controls.Add(name, 0, row);
            rows.Controls.Add(Cell(x.Evidence, body, Theme.Muted, 12, todo ? 0 : 12), 1, row);
            if (!todo) return;
            AddRow(); rows.SetRowSpan(name, 2);
            rows.Controls.Add(Cell(x.Todo, strong, Theme.Ink, 0, 12), 1, row + 1);
        }

        void CountDown()
        {
            if (step != Step.Started) return;
            if (--closeIn <= 0) Environment.Exit(0);
            action.Text = $"닫기 ({closeIn}초 뒤 저절로 닫힘)";
        }

        DialogResult Ask(string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon, MessageBoxDefaultButton first = MessageBoxDefaultButton.Button1) =>
            MessageBox.Show(this, WordWrap.Fit(text, SystemFonts.MessageBoxFont, 340 * DeviceDpi / 96), caption, buttons, icon, first);

        bool ConfirmBasic() => Ask(
            "KRAFTON이 승인하지 않은 프로그램입니다.\n경고 없이 계정이 정지될 수 있습니다.\n\n배그 중 NVIDIA 도구(nvidia-smi)가 켜져 있습니다.\n걱정되면 쓰지 마세요.\n\n시작할까요?",
            "기본 모드", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

        void TestMemory()
        {
            if (Ask("램을 검사하려면 PC가 재부팅됩니다.\n\n1. 하던 작업을 저장하세요.\n2. [예]를 누르고 [지금 다시 시작]을 고르세요.\n3. 검사가 끝나면 PC가 저절로 켜집니다. (수십 분)\n4. 이 프로그램으로 점검하면 결과가 나옵니다.\n\n시작할까요?", "램 검사하기", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            try { using (Process.Start(Path.Combine(Environment.SystemDirectory, "mdsched.exe"))) { } }
            catch (Win32Exception e) { Ask("램 검사를 열지 못했습니다.\n" + e.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }

        void Show(Step next, string heading, string text, string button, bool enabled = true, bool graph = false)
        {
            layout.SuspendLayout();
            step = next; title.Text = heading; status.Text = text; action.Text = button; action.Enabled = enabled;
            bool ready = next == Step.Ready;
            action.Note = ready ? "프레임, CPU, 메모리, 저장장치를 기록합니다." : "";
            openReport.Visible = openFolder.Visible = report != null && (next == Step.Done || next == Step.Fixed);
            basic.Visible = order.Visible = risk.Visible = ready;
            // 창을 띄우기 전에는 Visible이 언제나 false로 읽히므로, 방금 넣은 값을 되읽지 않는다.
            bool finished = next == Step.Done || next == Step.Fixed;
            memoryTest.Visible = ready || finished;
            undo.Visible = (ready || finished) && fixer.CanUndo;
            // 큰 버튼이 고치기일 때도 고치지 않고 다시 점검할 수 있게 한다.
            again.Visible = next == Step.Done && fixes.Count > 0; again.Text = AgainText;

            wave.Visible = next != Step.Done; chart.Visible = graph; scroll.Visible = !ready;
            wave.Steps = ready ? order.ColumnCount : 0;
            Share(wave, ready ? 100 : next != Step.Done ? 45 : 0); Share(chart, graph ? 46 : 0); Share(scroll, ready ? 0 : 54);
            buttons.Margin = new Padding(Theme.Px(Side), 0, Theme.Px(ready ? Side : Side - LinkInset * 2), Theme.Px(16));
            buttons.ColumnStyles[0] = ready ? new ColumnStyle(SizeType.Percent, 53) : new ColumnStyle();
            buttons.ColumnStyles[1] = ready ? new ColumnStyle(SizeType.Percent, 47) : new ColumnStyle();
            buttons.ColumnStyles[2] = ready ? new ColumnStyle() : new ColumnStyle(SizeType.Percent, 100);
            layout.ResumeLayout(true);
            shown.Restart();
            scroll.AutoScrollPosition = Point.Empty;
            // 분석하는 동안 꺼진 버튼에서 초점이 램 검사로 넘어가, Enter로 재부팅 확인 창이 열리지 않게 한다.
            if (enabled) ActiveControl = action;

            void Share(Control part, int percent) => layout.RowStyles[layout.GetRow(part)] = percent == 0 ? new RowStyle(SizeType.Absolute, 0) : new RowStyle(SizeType.Percent, percent);
        }

        void ShowReady() => Show(Step.Ready, "프레임이 왜 떨어지는지 찾아 드립니다", "배그를 켜기 전에 눌러 주세요.", "안전 모드로 점검");

        async Task OnAction()
        {
            if (JustShown) return;
            if (step == Step.Ready) await Guard(() => StartRecording(false));
            else if (step == Step.Started) Close();
            else if (step == Step.Done && fixes.Count > 0) await Guard(() => { ApplyFixes(); return Task.CompletedTask; });
            else if (step == Step.Done || step == Step.Fixed) await Again();
        }

        async Task Again()
        {
            if (retry) await Guard(Analyze);
            else { report = null; ShowReady(); }
        }

        async Task Guard(Func<Task> work)
        {
            try { await work(); }
            catch (Exception e)
            {
                if (IsDisposed) return;     // 일하는 동안 창을 닫았으면 알릴 곳이 없다.
                Ask(e.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                if (step == Step.Working) ShowReady();
            }
        }

        async Task StartRecording(bool withGpu)
        {
            retry = false;     // 남아 있던 기록은 새로 시작하면서 지워진다.
            Message("");
            Show(Step.Working, "점검을 준비하고 있습니다", "배그는 아직 켜지 마세요.", "준비 중", false);
            await Task.Run(() => recorder.Start(withGpu));
            closeIn = CloseAfterSeconds;
            Message($"배그를 끈 뒤 [프레임 점검기]를 다시 열면 결과가 나옵니다.\n\n최대 {WindowsRecorder.MaximumHours}시간 기록합니다. PC를 끄면 끊깁니다.");
            Show(Step.Started, "이제 배그를 하세요", "이 창은 저절로 닫힙니다.", $"닫기 ({closeIn}초 뒤 저절로 닫힘)");
        }

        async Task Analyze()
        {
            Message("");
            Show(Step.Working, "원인을 찾고 있습니다", "1분쯤 걸릴 수 있습니다.", "분석 중", false);
            List<Finding> all = null; SessionResult session = null;
            await Task.Run(() =>
            {
                var facts = SystemReader.Read(user);
                List<Sample> samples; string error = null;
                try { samples = recorder.Finish(facts); }
                catch (Exception e) when (!(e is OutOfMemoryException)) { samples = new List<Sample>(); error = e.Message; }
                var found = FactRules.Evaluate(facts);
                session = DipAnalyzer.Analyze(samples, facts.VideoMemoryMB);
                // 기록을 읽지 못했으면 한 번은 남겨 두어 다시 분석할 수 있게 한다.
                retry = error != null && recorder.KeepForRetry();
                if (error != null) session.Problem = error;
                if (retry) session.Todo = $"[{AgainText}]를 누르세요.";
                var limit = DipAnalyzer.FrameLimit(session, facts.RefreshRate);
                if (limit != null) found.Add(limit);
                all = ReportWriter.Sort(DipAnalyzer.Describe(session, found).Concat(DipAnalyzer.DescribeHardware(samples)).Concat(found));
                report = Save(ReportWriter.Build(facts, all, samples, session), samples);
                if (!retry) recorder.Discard();     // 정리에 실패해도 결과는 보여 준다.
                fixes = fixer.Plan(facts);
            });
            ShowResult(all, session);
        }

        void ShowResult(List<Finding> all, SessionResult session)
        {
            ClearRows();
            foreach (var x in ReportWriter.Summary(all)) AddFinding(x);
            int count = fixes.Select(x => x.Id).Distinct().Count();
            string heading = ReportWriter.Headline(all), text = session.Usable ? (session.Events.Count > 0 ? $"프레임 급락 {session.Events.Count}번" : "프레임 급락 없음") : "PC 구성만 확인했습니다.";
            if (heading.StartsWith(DipAnalyzer.MainPrefix)) { heading = heading.Substring(DipAnalyzer.MainPrefix.Length); text = "주된 원인 추정. " + text; }
            if (session.Usable) chart.Show(session);
            Show(Step.Done, heading, text, count > 0 ? $"자동으로 고치기 ({count}개)" : AgainText, graph: session.Usable);
        }

        void ApplyFixes()
        {
            var list = new StringBuilder("Windows 설정을 바꿉니다. 되돌릴 수 있습니다.\n\n");
            foreach (var x in fixes.GroupBy(x => x.Id).Select(g => g.First())) list.Append("• ").Append(x.Title).Append("\n   ").Append(x.Note).Append('\n');
            if (Ask(list.Append("\n바꿀까요?").ToString(), Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            var messages = fixer.Apply(fixes);
            fixes.Clear();
            bool failed = messages.Any(m => m.StartsWith("실패"));
            Message(string.Join("\n", messages) + "\n\n나머지는 [자세한 결과 보기]를 보고 직접 바꾸세요.");
            Show(Step.Fixed, failed ? "일부 설정을 바꾸지 못했습니다" : "설정을 바꿨습니다", retry ? $"[{AgainText}]를 누르세요." : "PC를 다시 시작한 뒤 다시 점검하세요.", AgainText);
        }

        void UndoFixes()
        {
            if (Ask("바꾼 Windows 설정을 되돌릴까요?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            try
            {
                var messages = fixer.Undo();
                fixes.Clear();
                Message(messages.Count == 0 ? "직접 바꾼 설정이라 그대로 두었습니다." : string.Join("\n", messages));
                Show(Step.Fixed, messages.Any(m => m.StartsWith("실패")) ? "일부 설정을 되돌리지 못했습니다" : "되돌리기를 마쳤습니다", "PC를 다시 시작하세요.", AgainText);
            }
            catch (Exception e) { Ask(e.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }

        string Save(string html, List<Sample> samples)
        {
            string name = $"프레임점검-{DateTime.Now:yyyyMMdd-HHmmss}";
            // 문서 폴더가 랜섬웨어 방지 기능 등으로 막혀 있으면 프로그램 데이터 폴더에 저장한다.
            foreach (string folder in new[] { user.ResultFolder, Path.Combine(user.BackupFolder, "결과") })
            {
                try
                {
                    Directory.CreateDirectory(folder);
                    string path = Path.Combine(folder, name + ".html");
                    File.WriteAllText(path, html, new UTF8Encoding(true));
                    // 초 단위 기록은 온도를 함께 남긴 기본 모드에서만 저장한다. 안전 모드는 결과 문서만 남긴다.
                    if (samples.Any(s => s.Game && s.GpuTemp != null)) SampleBuilder.WriteCsv(Path.Combine(folder, name + ".csv"), samples);
                    return path;
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Trace.WriteLine(e); }
            }
            throw new IOException("결과 파일을 저장하지 못했습니다.\nC 드라이브 공간을 비우고 프로그램을 다시 여세요.");
        }

        // 탐색기에 맡겨 브라우저가 관리자 권한으로 열리지 않게 한다.
        static void OpenInExplorer(string target, bool raw = false) { using (Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), raw ? target : "\"" + target + "\"")) { } }
    }
}
