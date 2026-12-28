using System;
using System.IO;
using Xunit;

namespace FrameDropChecker.Tests
{
    public sealed class UpdaterTests : IDisposable
    {
        const string Page = "https://github.com/BACKUP-TEST-BOT/FrameDropChecker/releases/download/";
        static readonly string Hash = new string('a', 64);
        readonly string folder = Path.Combine(Path.GetTempPath(), "FrameDropCheckerTest-" + Guid.NewGuid().ToString("N"));
        public void Dispose() { if (Directory.Exists(folder)) Directory.Delete(folder, true); }

        static string Json(string tag = "v1.2.0", string url = Page + "v1.2.0/FrameDropChecker-Setup.exe", string digest = null, string name = "FrameDropChecker-Setup.exe")
            => $"{{\"tag_name\":\"{tag}\",\"assets\":[{{\"name\":\"other.zip\"}},{{\"name\":\"{name}\",\"browser_download_url\":\"{url}\",\"digest\":\"{digest ?? "sha256:" + Hash}\"}}]}}";

        [Fact] public void 설치_파일도_같은_배그_프로그램을_본다()
        {
            string script = System.IO.File.ReadAllText(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Here()), "..", "installer", "setup.iss"));
            Assert.All(SystemReader.GameProcesses, n => Assert.True(script.Contains(n.StartsWith("TslGame") ? "LIKE \"TslGame%\"" : $"Name = \"{n}.exe\""), n));
            Assert.DoesNotContain("BEService%", script);
        }
        static string Here([System.Runtime.CompilerServices.CallerFilePath] string path = "") => path;

        [Fact] public void 배포_정보에서_버전과_주소와_검사값을_읽는다()
        { var r = Updater.Parse(Json()); Assert.Equal(new Version(1, 2, 0), r.Version); Assert.Equal(Page + "v1.2.0/FrameDropChecker-Setup.exe", r.Url); Assert.Equal(Hash, r.Sha256); }

        [Fact] public void 믿을_수_없는_배포_정보는_쓰지_않는다()
        {
            Assert.Null(Updater.Parse(Json(url: "https://example.com/FrameDropChecker-Setup.exe")));
            Assert.Null(Updater.Parse(Json(digest: "")));
            Assert.Null(Updater.Parse(Json(digest: "md5:abc")));
            Assert.Null(Updater.Parse(Json(tag: "latest")));
            Assert.Null(Updater.Parse(Json(name: "else.exe")));
            Assert.Null(Updater.Parse("{}"));
        }

        [Theory, InlineData("1.1.0", "1.1.0.0", false), InlineData("1.1.1", "1.1.0.0", true), InlineData("1.10.0", "1.9.0.0", true), InlineData("1.0.0", "1.1.0.0", false)]
        public void 더_높은_버전만_새_버전이다(string latest, string current, bool expected) => Assert.Equal(expected, Updater.IsNewer(new Version(latest), new Version(current)));

        [Fact] public void 검사값이_다른_파일은_지운다()
        {
            Directory.CreateDirectory(folder); string file = Path.Combine(folder, "a.exe"); File.WriteAllText(file, "abc");
            Assert.True(Updater.Verify(file, "BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD")); Assert.True(File.Exists(file));
            Assert.False(Updater.Verify(file, Hash)); Assert.False(File.Exists(file));
        }

        [Fact] public void 실패한_버전을_하루_안에_다시_설치하지_않는다()
        {
            var version = new Version(1, 2, 0); var now = DateTime.UtcNow;
            Assert.False(Updater.TriedRecently(folder, version, now));
            Updater.MarkTried(folder, version);
            Assert.True(Updater.TriedRecently(folder, version, now)); Assert.False(Updater.TriedRecently(folder, new Version(1, 2, 1), now)); Assert.False(Updater.TriedRecently(folder, version, now.AddDays(2)));
        }
    }
}
