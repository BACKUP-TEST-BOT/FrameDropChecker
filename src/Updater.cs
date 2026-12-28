using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace FrameDropChecker
{
    public sealed class Release { public Version Version; public string Url, Sha256; }

    /// <summary>
    /// 프로그램을 열 때 GitHub에 새 버전이 있으면 내려받아 설치한다. PC 정보는 보내지 않는다.
    /// 배그가 켜지면 GameWatch가 내려받는 중에도 프로그램을 끝낸다.
    /// </summary>
    static class Updater
    {
        const string Repository = "BACKUP-TEST-BOT/FrameDropChecker", SetupName = "FrameDropChecker-Setup.exe";
        const int CheckMilliseconds = 5000, MaximumBytes = 100 << 20;
        static readonly string Installed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "FrameDropChecker");
        // 관리자 권한으로 실행할 파일이므로, 일반 권한의 다른 프로그램이 바꿔치기할 수 없는 Program Files 아래에 받는다.
        static readonly string Folder = Path.Combine(Installed, "update");

        public static Version Current => Assembly.GetExecutingAssembly().GetName().Version;

        /// <summary>새 버전의 설치 파일을 준비한다. 새 버전이 없거나 받지 못하면 null이고, 지금 버전을 그대로 쓴다.</summary>
        public static string Prepare()
        {
            // 설치하지 않고 실행한 프로그램은 스스로 바꾸지 않는다.
            if (!string.Equals(AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'), Installed, StringComparison.OrdinalIgnoreCase)) return null;
            var check = Task.Run(() => Try(() => Parse(ReadText($"https://api.github.com/repos/{Repository}/releases/latest"))));
            // 인터넷이 느리거나 끊겨 있어도 점검은 바로 할 수 있어야 한다.
            if (!check.Wait(CheckMilliseconds) || check.Result == null) return null;
            var release = check.Result;
            if (!IsNewer(release.Version, Current)) { Try(() => { if (Directory.Exists(Folder)) Directory.Delete(Folder, true); return ""; }); return null; }
            if (Try(() => TriedRecently(Folder, release.Version, DateTime.UtcNow) ? "" : null) != null) return null;
            string setup = NoticeForm.ShowWhile(Task.Run(() => Try(() => Download(release, Folder))), "새 버전으로 바꾸는 중입니다", $"{release.Version} 버전 설치 후 저절로 다시 열립니다.");
            // 설치가 실패해도 다음에 열 때는 지금 버전으로 점검할 수 있게 한다.
            return setup != null && Try(() => { MarkTried(Folder, release.Version); return setup; }) != null ? setup : null;
        }

        public static void Install(string setup) { using (Process.Start(new ProcessStartInfo(setup, "/SILENT /NORESTART /UPDATED=1") { UseShellExecute = false })) { } }

        internal static Release Parse(string json)
        {
            var root = new JavaScriptSerializer().DeserializeObject(json) as Dictionary<string, object>;
            string Text(Dictionary<string, object> from, string key) => from != null && from.TryGetValue(key, out object value) ? value as string ?? "" : "";
            var tag = Regex.Match(Text(root, "tag_name"), @"^v(\d{1,5}\.\d{1,5}\.\d{1,5})$");
            if (!tag.Success || !root.TryGetValue("assets", out object assets)) return null;
            var asset = (assets as object[] ?? new object[0]).OfType<Dictionary<string, object>>().FirstOrDefault(a => Text(a, "name") == SetupName);
            string url = Text(asset, "browser_download_url");
            var digest = Regex.Match(Text(asset, "digest"), "^sha256:([0-9a-fA-F]{64})$");
            if (!digest.Success || !url.StartsWith($"https://github.com/{Repository}/releases/download/", StringComparison.Ordinal)) return null;
            return new Release { Version = new Version(tag.Groups[1].Value), Url = url, Sha256 = digest.Groups[1].Value };
        }

        internal static bool IsNewer(Version latest, Version current) => latest > new Version(current.Major, current.Minor, current.Build);

        internal static string Download(Release release, string folder)
        {
            Directory.CreateDirectory(folder);
            string file = Path.Combine(folder, SetupName);
            using (var response = Open(release.Url))
            using (var input = response.GetResponseStream())
            using (var output = File.Create(file))
            {
                var buffer = new byte[81920]; int read;
                while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    output.Write(buffer, 0, read);
                    if (output.Length > MaximumBytes) throw new IOException("설치 파일이 너무 큽니다.");
                }
            }
            return Verify(file, release.Sha256) ? file : null;
        }

        internal static bool Verify(string file, string sha256)
        {
            string actual;
            using (var stream = File.OpenRead(file)) using (var sha = SHA256.Create()) actual = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
            if (string.Equals(actual, sha256, StringComparison.OrdinalIgnoreCase)) return true;
            File.Delete(file);
            return false;
        }

        internal static void MarkTried(string folder, Version version) { Directory.CreateDirectory(folder); File.WriteAllText(Path.Combine(folder, "tried"), version.ToString()); }
        internal static bool TriedRecently(string folder, Version version, DateTime now)
        {
            string file = Path.Combine(folder, "tried");
            return File.Exists(file) && File.ReadAllText(file) == version.ToString() && now - File.GetLastWriteTimeUtc(file) < TimeSpan.FromDays(1);
        }

        static WebResponse Open(string url)
        {
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.UserAgent = "FrameDropChecker"; request.Timeout = request.ReadWriteTimeout = 30000;
            return request.GetResponse();
        }

        internal static string ReadText(string url) { using (var response = Open(url)) using (var reader = new StreamReader(response.GetResponseStream())) return reader.ReadToEnd(); }

        // 업데이트는 실패해도 점검을 막지 않는다.
        static T Try<T>(Func<T> work) where T : class
        {
            try { return work(); }
            catch (Exception e) when (!(e is OutOfMemoryException)) { Trace.WriteLine(e); return null; }
        }
    }
}
