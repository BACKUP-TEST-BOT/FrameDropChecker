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
        readonly Label title = new WordLabel(), status = new WordLabel();
        readonly WordBox details = new WordBox();
        readonly Button action = new Button(), basic = new Button();
        readonly LinkLabel openReport = new LinkLabel(), openFolder = new LinkLabel(), undo = new LinkLabel(), memoryTest = new LinkLabel();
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
            ClientSize = new Size(600, 620); MinimumSize = new Size(480, 520);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.White; ForeColor = Color.FromArgb(25, 25, 25);
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);

            title.Font = new Font(Font.FontFamily, 18f, FontStyle.Bold);
            foreach (var label in new[] { title, status }) { label.AutoSize = true; label.Dock = DockStyle.Fill; label.Margin = new Padding(0, 0, 0, 10); }
            details.ReadOnly = true; details.BorderStyle = BorderStyle.None; details.BackColor = BackColor; details.ForeColor = ForeColor; details.Dock = DockStyle.Fill; details.TabStop = false; details.DetectUrls = false; details.AccessibleName = "점검 결과";
            action.Dock = DockStyle.Fill; action.Height = 64; action.FlatStyle = FlatStyle.Flat; action.FlatAppearance.BorderSize = 0;
            action.BackColor = Color.FromArgb(27, 100, 190); action.ForeColor = Color.White; action.Font = new Font(Font.FontFamily, 14f, FontStyle.Bold); action.Margin = new Padding(0, 12, 0, 12);
            action.Click += async (s, e) => await OnAction();
            basic.Dock = DockStyle.Fill; basic.Height = 44; basic.FlatStyle = FlatStyle.Flat; basic.FlatAppearance.BorderColor = basic.ForeColor = Color.FromArgb(27, 100, 190);
            basic.BackColor = Color.White; basic.Margin = new Padding(0, 0, 0, 12); basic.Text = "기본 모드로 점검 (온도·전력 추가)";
            basic.Click += async (s, e) => { if (step == Step.Ready && ConfirmBasic()) await Guard(() => StartRecording(true)); };
            var links = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = Padding.Empty };
            AddLink(openReport, "자세한 결과 보기", () => OpenInExplorer(report));
            AddLink(openFolder, "결과 파일 위치 열기", () => OpenInExplorer("/select,\"" + report + "\"", true));
            AddLink(memoryTest, "램 검사하기", TestMemory);
            AddLink(undo, "바꾼 설정 되돌리기", UndoFixes);
            void AddLink(LinkLabel link, string text, Action run) { link.Text = text; link.AutoSize = true; link.Margin = new Padding(0, 0, 20, 0); link.LinkColor = Color.FromArgb(27, 100, 190); link.LinkClicked += (s, e) => run(); links.Controls.Add(link); }

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(28, 24, 28, 20), ColumnCount = 1, RowCount = 6 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle()); layout.RowStyles.Add(new RowStyle()); layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); layout.RowStyles.Add(new RowStyle()); layout.RowStyles.Add(new RowStyle()); layout.RowStyles.Add(new RowStyle());
            layout.Controls.Add(title); layout.Controls.Add(status); layout.Controls.Add(details); layout.Controls.Add(action); layout.Controls.Add(basic); layout.Controls.Add(links);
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
            if (Ask("PC를 다시 시작해 램을 검사합니다. 수십 분 걸릴 수 있습니다.\n작업을 먼저 저장하세요.\n\n결과는 다음 점검 때 나옵니다. 열까요?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            try { using (Process.Start(Path.Combine(Environment.SystemDirectory, "mdsched.exe"))) { } }
            catch (Win32Exception e) { Ask("램 검사를 열지 못했습니다.\n" + e.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }

        void Show(Step next, string heading, string text, string button, bool enabled = true)
        {
            details.Render();
            step = next; title.Text = heading; status.Text = text; action.Text = button; action.Enabled = enabled;
            action.BackColor = enabled ? Color.FromArgb(27, 100, 190) : Color.FromArgb(150, 150, 150);
            openReport.Visible = openFolder.Visible = report != null && (next == Step.Done || next == Step.Fixed);
            basic.Visible = next == Step.Ready && SensorLog.Supported;
            memoryTest.Visible = next == Step.Ready || next == Step.Done || next == Step.Fixed;
            undo.Visible = memoryTest.Visible && fixer.CanUndo;
        }

        void ShowReady()
        {
            details.Reset();
            details.Put("안전 모드 (추천)\n", FontStyle.Bold);
            details.Put("프레임, CPU, 메모리, 저장장치를 기록합니다.\n\n");
            details.Put("기본 모드\n", FontStyle.Bold);
            details.Put(SensorLog.Supported ? "그래픽카드 온도와 전력도 기록합니다.\n\n" : "NVIDIA 그래픽카드에서만 됩니다.\n\n");
            details.Put("배그 중에는 이 프로그램은 꺼지고 기록만 계속됩니다.\n두 모드 모두 KRAFTON 승인을 받지 않아 정지 위험이 있습니다.");
            Show(Step.Ready, "프레임이 왜 떨어지는지 찾아 드립니다", "배그를 켜기 전에 눌러 주세요.", "안전 모드로 점검");
        }

        async Task OnAction()
        {
            if (step == Step.Ready) await Guard(() => StartRecording(false));
            else if (step == Step.Started) Close();
            else if (step == Step.Done && fixes.Count > 0) await Guard(() => { ApplyFixes(); return Task.CompletedTask; });
            else if (step == Step.Done || step == Step.Fixed) { report = null; ShowReady(); }
        }

        async Task Guard(Func<Task> work)
        {
            try { await work(); }
            catch (Exception e)
            {
                Ask(e.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                if (step == Step.Working) ShowReady();
            }
        }

        async Task StartRecording(bool withGpu)
        {
            details.Reset();
            Show(Step.Working, "점검을 준비하고 있습니다", "배그는 아직 켜지 마세요.", "준비 중", false);
            await Task.Run(() => recorder.Start(withGpu));
            closeIn = CloseAfterSeconds;
            details.Reset($"배그를 끈 뒤 [프레임 점검기]를 다시 열면 결과가 나옵니다.\n\n최대 {WindowsRecorder.MaximumHours}시간 기록합니다. PC를 끄면 끊깁니다.");
            Show(Step.Started, "이제 배그를 하세요", "이 창은 저절로 닫힙니다.", $"닫기 ({closeIn}초 뒤 저절로 닫힘)");
        }

        async Task Analyze()
        {
            details.Reset();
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
                // 기록을 읽지 못했으면 한 번은 남겨 두어, 다시 열 때 재시도한다.
                bool retry = error != null && recorder.KeepForRetry();
                if (error != null) session.Problem = error;
                if (retry) session.Todo = "프로그램을 닫았다가 다시 여세요.";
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
            details.Reset();
            var shown = all.Where(x => x.Level == Level.Critical || x.Level == Level.Warning || x.Id == "session").Take(5).ToList();
            if (shown.Count == 0) shown = all.Where(x => x.Level == Level.Info).Take(3).ToList();
            foreach (var x in shown)
            {
                details.Put(x.Title + "\n", FontStyle.Bold); details.Put(x.Evidence + "\n");
                if (x.Todo != "") { details.Put("해결  ", FontStyle.Bold); details.Put(x.Todo + "\n"); }
                details.Put("\n");
            }
            int count = fixes.Select(x => x.Id).Distinct().Count();
            string text = session.Usable ? (session.Events.Count > 0 ? $"프레임 급락 {session.Events.Count}번" : "프레임 급락 없음") : "PC 구성만 확인했습니다.";
            Show(Step.Done, ReportWriter.Headline(all), text, count > 0 ? $"자동으로 고치기 ({count}개)" : "다시 점검하기");
        }

        void ApplyFixes()
        {
            var list = new StringBuilder("Windows 설정을 바꿉니다. 되돌릴 수 있습니다.\n\n");
            foreach (var x in fixes.GroupBy(x => x.Id).Select(g => g.First())) list.Append("• ").Append(x.Title).Append("\n   ").Append(x.Note).Append('\n');
            if (Ask(list.Append("\n바꿀까요?").ToString(), Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            var messages = fixer.Apply(fixes);
            fixes.Clear();
            bool failed = messages.Any(m => m.StartsWith("실패"));
            details.Reset(string.Join("\n", messages) + "\n\n나머지는 [자세한 결과 보기]를 보고 직접 바꾸세요.");
            Show(Step.Fixed, failed ? "일부 설정을 바꾸지 못했습니다" : "설정을 바꿨습니다", "PC를 다시 시작한 뒤 다시 점검하세요.", "다시 점검하기");
        }

        void UndoFixes()
        {
            if (Ask("바꾼 Windows 설정을 되돌릴까요?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            try
            {
                var messages = fixer.Undo();
                fixes.Clear();
                details.Reset(messages.Count == 0 ? "직접 바꾼 설정이라 그대로 두었습니다." : string.Join("\n", messages));
                Show(Step.Fixed, messages.Any(m => m.StartsWith("실패")) ? "일부 설정을 되돌리지 못했습니다" : "되돌리기를 마쳤습니다", "PC를 다시 시작하세요.", "다시 점검하기");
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
            throw new IOException("결과 파일을 저장할 수 없습니다.");
        }

        // 탐색기에 맡겨 브라우저가 관리자 권한으로 열리지 않게 한다.
        static void OpenInExplorer(string target, bool raw = false) { using (Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), raw ? target : "\"" + target + "\"")) { } }
    }
}
