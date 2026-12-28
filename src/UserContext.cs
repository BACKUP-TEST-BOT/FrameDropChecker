using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32;

namespace FrameDropChecker
{
    /// <summary>
    /// 화면 앞에 앉은 사용자의 설정 위치. 표준 계정에서 다른 관리자 암호로 실행하면
    /// 프로그램의 계정과 게임하는 계정이 다르므로, 항상 게임하는 계정의 설정을 읽고 바꾼다.
    /// </summary>
    public sealed class UserContext : IDisposable
    {
        [DllImport("wtsapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool WTSQuerySessionInformationW(IntPtr server, int session, int kind, out IntPtr buffer, out int bytes);
        [DllImport("wtsapi32.dll")] static extern void WTSFreeMemory(IntPtr memory);

        public RegistryKey Root { get; }
        public string LocalAppData { get; }
        public string ResultFolder { get; }
        public string BackupFolder { get; }

        public UserContext()
        {
            string current = WindowsIdentity.GetCurrent().User.Value;
            string sid = SessionUserSid() ?? current;
            Root = Registry.Users.OpenSubKey(sid, true) ?? throw new InvalidOperationException("Windows 사용자 설정을 열지 못했습니다.");
            string profile = sid == current ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) : ProfilePath(sid);
            LocalAppData = sid == current ? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) : Path.Combine(profile, "AppData", "Local");
            string documents = sid == current ? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) : DocumentsOf(Root, profile);
            if (string.IsNullOrEmpty(documents)) documents = LocalAppData;
            ResultFolder = Path.Combine(documents, "프레임 점검 결과");
            BackupFolder = Path.Combine(LocalAppData, "FrameDropChecker");
        }

        public UserContext(RegistryKey root, string folder)
        { Root = root; LocalAppData = folder; ResultFolder = Path.Combine(folder, "결과"); BackupFolder = Path.Combine(folder, "보관"); }

        /// <summary>다른 계정의 문서 폴더. OneDrive 등으로 옮겨져 있을 수 있다.</summary>
        internal static string DocumentsOf(RegistryKey root, string profile)
        {
            using (var key = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders"))
            {
                string path = key?.GetValue("Personal", null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string ?? "";
                const string home = "%USERPROFILE%";
                if (path.StartsWith(home, StringComparison.OrdinalIgnoreCase)) path = profile + path.Substring(home.Length);
                // 이 프로그램의 계정에서는 뜻이 달라지는 변수가 남았으면 기본 위치를 쓴다.
                return path == "" || path.Contains("%") ? Path.Combine(profile, "Documents") : path;
            }
        }

        static string ProfilePath(string sid)
        {
            using (var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList\" + sid))
                return key?.GetValue("ProfileImagePath") as string ?? throw new InvalidOperationException("Windows 사용자 폴더를 찾지 못했습니다.");
        }

        static string SessionUserSid()
        {
            string user = Query(5), domain = Query(7);
            if (string.IsNullOrEmpty(user)) return null;
            try { return new NTAccount(domain, user).Translate(typeof(SecurityIdentifier)).Value; }
            catch (IdentityNotMappedException) { return null; }
        }

        static string Query(int kind)
        {
            if (!WTSQuerySessionInformationW(IntPtr.Zero, -1, kind, out IntPtr buffer, out _)) return null;
            try { return Marshal.PtrToStringUni(buffer); } finally { WTSFreeMemory(buffer); }
        }

        public void Dispose() => Root.Dispose();
    }
}
