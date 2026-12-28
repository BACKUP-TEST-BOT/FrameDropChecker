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
    /// 배그가 켜지면 GameWatch가 언제든 이 프로그램을 끝낸다.
    /// </summary>
    public sealed class MainForm : Form
    {
        enum Step { Ready, Working, Started, Done, Fixed }

        readonly UserContext user;
        readonly SettingFixer fixer;
        readonly Label title = new Label(), status = new Label();
        readonly RichTextBox details = new RichTextBox();
        readonly Button action = new Button();
        readonly LinkLabel openReport = new LinkLabel(), openFolder = new LinkLabel(), undo = new LinkLabel();
        readonly WindowsRecorder recorder = new WindowsRecorder();
        readonly System.Windows.Forms.Timer countdown = new System.Windows.Forms.Timer { Interval = 1000 };
        const int CloseAfterSeconds = 15;
        Step step;
        int closeIn;
        List<FixItem> fixes = new List<FixItem>();
        string report;

        public MainForm(UserContext user)
        {
            this.user = user;
            fixer = new SettingFixer(user);
            SuspendLayout();
            Text = "프레임 점검기 " + Updater.Current.ToString(3);
            Font = new Font("Malgun Gothic", 10.5f);
            AutoScaleDimensions = new SizeF(96, 96); AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(600, 560); MinimumSize = new Size(480, 460);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.White; ForeColor = Color.FromArgb(25, 25, 25);
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);

            title.Font = new Font(Font.FontFamily, 18f, FontStyle.Bold);
            foreach (var label in new[] { title, status }) { label.AutoSize = true; label.Dock = DockStyle.Fill; label.Margin = new Padding(0, 0, 0, 10); }
            details.ReadOnly = true; details.BorderStyle = BorderStyle.None; details.BackColor = BackColor; details.ForeColor = ForeColor; details.Dock = DockStyle.Fill; details.TabStop = false; details.DetectUrls = false; details.AccessibleName = "점검 결과";
            action.Dock = DockStyle.Fill; action.Height = 64; action.FlatStyle = FlatStyle.Flat; action.FlatAppearance.BorderSize = 0;
            action.BackColor = Color.FromArgb(27, 100, 190); action.ForeColor = Color.White; action.Font = new Font(Font.FontFamily, 14f, FontStyle.Bold); action.Margin = new Padding(0, 12, 0, 12);
            action.Click += async (s, e) => await OnAction();
            var links = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = Padding.Empty };
            AddLink(openReport, "자세한 결과 보기", () => OpenInExplorer(report));
            AddLink(openFolder, "결과 파일 위치 열기", () => OpenInExplorer("/select,\"" + report + "\"", true));
            AddLink(undo, "바꾼 설정 되돌리기", UndoFixes);
            void AddLink(LinkLabel link, string text, Action run) { link.Text = text; link.AutoSize = true; link.Margin = new Padding(0, 0, 20, 0); link.LinkColor = Color.FromArgb(27, 100, 190); link.LinkClicked += (s, e) => run(); links.Controls.Add(link); }

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(28, 24, 28, 20), ColumnCount = 1, RowCount = 5 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle()); layout.RowStyles.Add(new RowStyle()); layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); layout.RowStyles.Add(new RowStyle()); layout.RowStyles.Add(new RowStyle());
            layout.Controls.Add(title); layout.Controls.Add(status); layout.Controls.Add(details); layout.Controls.Add(action); layout.Controls.Add(links);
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
                Show(Step.Working, "지난 기록을 정리하고 있습니다", "잠시만 기다려 주세요.", "정리 중", false);
                await Task.Run(() => recorder.Discard());
                ShowReady();
                status.Text = "지난번에는 준비가 끝나기 전에 닫혀 기록되지 않았습니다. 다시 눌러 주세요.";
            });
        }

        void CountDown()
        {
            if (step != Step.Started) return;
            if (--closeIn <= 0) Environment.Exit(0);
            action.Text = $"닫기 ({closeIn}초 뒤 저절로 닫힘)";
        }

        void Show(Step next, string heading, string text, string button, bool enabled = true)
        {
            step = next; title.Text = heading; status.Text = text; action.Text = button; action.Enabled = enabled;
            action.BackColor = enabled ? Color.FromArgb(27, 100, 190) : Color.FromArgb(150, 150, 150);
            openReport.Visible = openFolder.Visible = report != null && (next == Step.Done || next == Step.Fixed);
            undo.Visible = next != Step.Working && next != Step.Started && fixer.CanUndo;
        }

        void ShowReady()
        {
            details.Text = "1. 아래 버튼을 누르면 이 프로그램은 저절로 닫힙니다.\n2. 배그를 켜고 평소처럼 한 판 한 뒤, 배그를 끕니다.\n3. 이 프로그램을 다시 열면 원인과 해결 방법이 나옵니다.\n\n게임하는 동안 이 프로그램은 꺼져 있습니다.\n그동안의 기록은 Windows에 원래 있는 기능이 맡습니다.";
            Show(Step.Ready, "프레임이 왜 떨어지는지 찾아 드립니다", "배그를 켜기 전에 눌러 주세요.", "점검 시작");
        }

        async Task OnAction()
        {
            if (step == Step.Ready) await Guard(StartRecording);
            else if (step == Step.Started) Close();
            else if (step == Step.Done && fixes.Count > 0) await Guard(() => { ApplyFixes(); return Task.CompletedTask; });
            else if (step == Step.Done || step == Step.Fixed) { report = null; ShowReady(); }
        }

        async Task Guard(Func<Task> work)
        {
            try { await work(); }
            catch (Exception e)
            {
                MessageBox.Show(this, "작업을 끝내지 못했습니다.\n" + e.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                if (step == Step.Working) ShowReady();
            }
        }

        async Task StartRecording()
        {
            details.Text = "";
            Show(Step.Working, "점검을 준비하고 있습니다", "몇 초 걸립니다. 배그는 아직 켜지 마세요.", "준비 중", false);
            await Task.Run(() => recorder.Start());
            closeIn = CloseAfterSeconds;
            details.Text = $"배그를 끈 뒤 바탕 화면의 [프레임 점검기]를 다시 열면 결과가 나옵니다.\n\n기록은 최대 {WindowsRecorder.MaximumHours}시간까지 됩니다. PC를 끄거나 다시 시작하면 기록이 끊깁니다.";
            Show(Step.Started, "이제 배그를 하세요", "준비가 끝났습니다. 이 프로그램은 저절로 닫힙니다.", $"닫기 ({closeIn}초 뒤 저절로 닫힘)");
        }

        async Task Analyze()
        {
            details.Text = "";
            Show(Step.Working, "원인을 찾고 있습니다", "길게 플레이했다면 1분쯤 걸릴 수 있습니다.", "분석 중", false);
            List<Finding> all = null; SessionResult session = null;
            await Task.Run(() =>
            {
                var facts = SystemReader.Read(user);
                List<Sample> samples; string error = null;
                try { samples = recorder.Finish(facts); }
                catch (Exception e) when (!(e is OutOfMemoryException)) { samples = new List<Sample>(); error = e.Message; }
                var found = FactRules.Evaluate(facts);
                session = DipAnalyzer.Analyze(samples, facts.VideoMemoryMB);
                // 기록을 읽지 못했으면 한 번은 남겨 두어, 다시 열 때 재시도한다.
                bool retry = error != null && recorder.KeepForRetry();
                if (error != null) session.Problem = error;
                if (retry) session.Todo = "프로그램을 닫았다가 다시 열어 주세요. 같은 기록을 한 번 더 읽어 봅니다.";
                all = ReportWriter.Sort(DipAnalyzer.Describe(session, found).Concat(found));
                report = Save(ReportWriter.Build(facts, all, samples, session), samples);
                if (!retry) recorder.Discard();     // 정리에 실패해도 결과는 보여 준다.
                fixes = fixer.Plan(facts);
            });
            ShowResult(all, session);
        }

        void ShowResult(List<Finding> all, SessionResult session)
        {
            details.Clear();
            var shown = all.Where(x => x.Level == Level.Critical || x.Level == Level.Warning || x.Id == "session").Take(5).ToList();
            if (shown.Count == 0) shown = all.Where(x => x.Level == Level.Info).Take(3).ToList();
            foreach (var x in shown)
            {
                Append(x.Title + "\n", FontStyle.Bold); Append(x.Evidence + "\n", FontStyle.Regular);
                if (x.Todo != "") { Append("할 일  ", FontStyle.Bold); Append(x.Todo + "\n", FontStyle.Regular); }
                Append("\n", FontStyle.Regular);
            }
            details.SelectionStart = 0; details.ScrollToCaret();
            int count = fixes.Select(x => x.Id).Distinct().Count();
            string text = session.Usable ? (session.Events.Count > 0 ? $"프레임이 급락한 순간을 {session.Events.Count}번 찾았습니다." : "기록하는 동안 프레임 급락은 없었습니다.") : "PC 구성만 확인했습니다. 급락한 순간은 배그를 하면서 점검해야 찾을 수 있습니다.";
            Show(Step.Done, ReportWriter.Headline(all), text, count > 0 ? $"자동으로 고치기 ({count}개)" : "다시 점검하기");
        }

        void Append(string text, FontStyle style) { details.SelectionStart = details.TextLength; details.SelectionFont = new Font(Font, style); details.AppendText(text); }

        void ApplyFixes()
        {
            var list = new StringBuilder("아래 Windows 설정을 바꿉니다. 언제든 되돌릴 수 있습니다.\n\n");
            foreach (var x in fixes.GroupBy(x => x.Id).Select(g => g.First())) list.Append("• ").Append(x.Title).Append("\n   ").Append(x.Note).Append('\n');
            if (MessageBox.Show(this, list.Append("\n바꿀까요?").ToString(), Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            var messages = fixer.Apply(fixes);
            fixes.Clear();
            bool failed = messages.Any(m => m.StartsWith("실패"));
            details.Text = string.Join("\n", messages) + "\n\n자동으로 바꿀 수 없는 항목(메모리 속도, 배그 옵션 등)은 [자세한 결과 보기]의 할 일을 따라 주세요.";
            Show(Step.Fixed, failed ? "일부 설정을 바꾸지 못했습니다" : "설정을 바꿨습니다", "PC를 다시 시작한 뒤 한 번 더 점검해 비교하세요.", "다시 점검하기");
        }

        void UndoFixes()
        {
            if (MessageBox.Show(this, "이 프로그램이 바꾼 Windows 설정을 원래대로 되돌릴까요?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            try
            {
                var messages = fixer.Undo();
                fixes.Clear();
                details.Text = messages.Count == 0 ? "그사이 직접 바꾼 설정이라 그대로 두었습니다." : string.Join("\n", messages);
                Show(Step.Fixed, messages.Any(m => m.StartsWith("실패")) ? "일부 설정을 되돌리지 못했습니다" : "되돌리기를 마쳤습니다", "PC를 다시 시작하면 모두 적용됩니다.", "다시 점검하기");
            }
            catch (Exception e) { MessageBox.Show(this, e.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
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
                    if (samples.Any(s => s.Game)) SampleBuilder.WriteCsv(Path.Combine(folder, name + ".csv"), samples);
                    return path;
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Trace.WriteLine(e); }
            }
            throw new IOException("결과 파일을 저장할 수 없습니다.");
        }

        // 탐색기에 맡겨 브라우저가 관리자 권한으로 열리지 않게 한다.
        static void OpenInExplorer(string target, bool raw = false) { using (Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), raw ? target : "\"" + target + "\"")) { } }
    }
}
