using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace FrameDropChecker
{
    /// <summary>몇 초 뒤 스스로 닫히는 알림. 사용자가 닫지 않아도 프로그램이 남지 않는다.</summary>
    static class NoticeForm
    {
        public static void ShowFor(int seconds, string heading, string text)
        {
            using (var form = Create(heading, text))
            using (var timer = new Timer { Interval = seconds * 1000 })
            {
                timer.Tick += (s, e) => form.Close();
                timer.Start();
                Application.Run(form);
            }
        }

        /// <summary>작업이 끝날 때까지 보여 준다. 사용자가 먼저 닫으면 기다리지 않고 null을 돌려준다.</summary>
        public static T ShowWhile<T>(Task<T> work, string heading, string text) where T : class
        {
            using (var form = Create(heading, text))
            using (var timer = new Timer { Interval = 200 })
            {
                timer.Tick += (s, e) => { if (work.IsCompleted) form.Close(); };
                timer.Start();
                Application.Run(form);
            }
            return work.Status == TaskStatus.RanToCompletion ? work.Result : null;
        }

        static Form Create(string heading, string text)
        {
            var form = new Form { Text = "프레임 점검기", Font = new Font("Malgun Gothic", 10.5f), BackColor = Color.White, ClientSize = new Size(420, 150), FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, StartPosition = FormStartPosition.CenterScreen, Padding = new Padding(24) };
            form.Controls.Add(new WordLabel { Text = text, Dock = DockStyle.Fill });
            form.Controls.Add(new WordLabel { Text = heading, Dock = DockStyle.Top, Height = 40, Font = new Font(form.Font.FontFamily, 13f, FontStyle.Bold) });
            return form;
        }
    }
}
