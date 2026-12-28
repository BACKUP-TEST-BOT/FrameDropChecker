using System;
using System.Threading;
using System.Windows.Forms;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("FrameDropChecker.Tests")]

namespace FrameDropChecker
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            // 게임과 함께 켜져 있는 일이 없도록, 배그가 켜져 있으면 알리기만 하고 곧바로 끝낸다.
            if (SystemReader.IsGameRunning())
            {
                GameWatch.ExitAfter(4);
                if (args.Length == 0) NoticeForm.ShowFor(3, "배그가 켜져 있어 실행하지 않습니다", "안전을 위해 배그와 함께 켜지지 않습니다.\n배그를 완전히 끈 뒤 다시 열어 주세요.");
                return 2;
            }
            // 이 아래의 모든 창과 작업은 배그가 켜지는 즉시 끝난다. 기본 모드로 기록할 때만 예외이다.
            GameWatch.ExitWhenGameStarts();
            // 제거할 때 설치 프로그램이 부른다.
            if (args.Length == 1 && args[0] == "--stop")
            {
                return new WindowsRecorder().Discard() ? 0 : 1;
            }
            string setup;
            using (new Mutex(true, "FrameDropChecker.SingleInstance", out bool first))
            {
                if (!first) { NoticeForm.ShowFor(5, "이미 켜져 있습니다", "작업 표시줄에서 프레임 점검기를 찾아 주세요."); return 0; }
                setup = Updater.Prepare();
                if (setup == null) try { using (var user = new UserContext()) Application.Run(new MainForm(user)); }
                catch (Exception e) when (e is InvalidOperationException || e is UnauthorizedAccessException || e is System.Security.SecurityException)
                { NoticeForm.ShowFor(20, "프로그램을 시작하지 못했습니다", e.Message); return 1; }
            }
            // 설치 프로그램은 이 프로그램이 켜져 있으면 멈추므로, 중복 실행 표시를 놓은 뒤에 시작한다.
            if (setup != null)
                try { Updater.Install(setup); }
                catch (System.ComponentModel.Win32Exception) { NoticeForm.ShowFor(10, "새 버전을 설치하지 못했습니다", "프로그램을 다시 열면 지금 버전으로 점검할 수 있습니다."); return 1; }
            return 0;
        }
    }
}
