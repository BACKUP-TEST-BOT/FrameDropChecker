using System.Drawing;
using System.Windows.Forms;

namespace FrameDropChecker
{
    /// <summary>몇 초 뒤 스스로 닫히는 알림. 사용자가 닫지 않아도 프로그램이 남지 않는다.</summary>
    static class NoticeForm
    {
        public static void ShowFor(int seconds, string heading, string text)
        {
            using (var form = new Form { Text = "프레임 점검기", Font = new Font("Malgun Gothic", 10.5f), BackColor = Color.White, ClientSize = new Size(420, 150), FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, StartPosition = FormStartPosition.CenterScreen, Padding = new Padding(24) })
            using (var timer = new Timer { Interval = seconds * 1000 })
            {
                form.Controls.Add(new Label { Text = text, Dock = DockStyle.Fill });
                form.Controls.Add(new Label { Text = heading, Dock = DockStyle.Top, Height = 40, Font = new Font(form.Font.FontFamily, 13f, FontStyle.Bold) });
                timer.Tick += (s, e) => form.Close();
                timer.Start();
                Application.Run(form);
            }
        }
    }
}
