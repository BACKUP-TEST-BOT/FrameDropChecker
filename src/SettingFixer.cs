using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace FrameDropChecker
{
    public sealed class FixItem
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Note { get; set; }
        public string Path { get; set; }      // 비어 있으면 전원 설정
        public string Name { get; set; }
        public string Target { get; set; }
        public string Kind { get; set; }
        public bool OldExists { get; set; }
        public string OldValue { get; set; }
        public string OldKind { get; set; }
    }

    /// <summary>되돌릴 수 있는 Windows 설정만 바꾼다. 게임 파일은 건드리지 않는다.</summary>
    public sealed class SettingFixer
    {
        readonly UserContext user;
        readonly Func<Guid> getPower;
        readonly Action<Guid> setPower;
        readonly Func<bool> gameRunning;

        public SettingFixer(UserContext user) : this(user, PowerPlan.GetActive, PowerPlan.SetActive, SystemReader.IsGameRunning) { }
        public SettingFixer(UserContext user, Func<Guid> getPower, Action<Guid> setPower, Func<bool> gameRunning)
        { this.user = user; this.getPower = getPower; this.setPower = setPower; this.gameRunning = gameRunning; }

        public List<FixItem> Plan(SystemFacts f)
        {
            var plan = new List<FixItem>();
            if (PowerPlan.IsImprovable(f.PowerPlan) && f.HighPerformanceExists && !f.IsDualX3D)
                plan.Add(new FixItem { Id = "power", Title = "전원 설정을 고성능으로 바꾸기", Note = "전기 사용과 발열이 조금 늘 수 있습니다.", Target = PowerPlan.HighPerformance.ToString(), OldExists = true, OldValue = f.PowerPlan.ToString() });

            const string dvr = "Windows 게임 녹화 끄기", dvrNote = "Win+G 녹화를 쓸 수 없게 됩니다.";
            Registry(plan, "capture", dvr, dvrNote, SystemReader.DvrKey, "GameDVR_Enabled", "0", "DWord");
            Registry(plan, "capture", dvr, dvrNote, SystemReader.CaptureKey, "AppCaptureEnabled", "0", "DWord");
            if (f.BackgroundCapture.Exists) Registry(plan, "capture", dvr, dvrNote, SystemReader.CaptureKey, "HistoricalCaptureEnabled", "0", "DWord");
            if (f.GameMode.Is(0)) Registry(plan, "game-mode", "Windows 게임 모드 켜기", "Windows 설정에서 언제든 끌 수 있습니다.", SystemReader.GameBarKey, "AutoGameModeEnabled", "1", "DWord");
            if (f.Gpus.Count >= 2 && f.GamePath != null)
            {
                string kept = Regex.Replace(Convert.ToString(f.GpuPreference.Value) ?? "", @"GpuPreference=\d+;?", "");
                if (kept != "" && !kept.EndsWith(";")) kept += ";";
                Registry(plan, "gpu-preference", "배그를 고성능 그래픽카드로 실행하기", "Windows 그래픽 설정에서 언제든 바꿀 수 있습니다.", SystemReader.GpuKey, f.GamePath, kept + "GpuPreference=2;", "String");
            }
            return plan;
        }

        void Registry(List<FixItem> plan, string id, string title, string note, string path, string name, string target, string kind)
        {
            var now = SystemReader.Get(user.Root, path, name);
            // 되돌릴 수 없는 형식으로 저장된 값은 건드리지 않는다.
            if (now.Exists && (Convert.ToString(now.Value) == target || !IsRestorable(now.Kind))) return;
            plan.Add(new FixItem { Id = id, Title = title, Note = note, Path = path, Name = name, Target = target, Kind = kind, OldExists = now.Exists, OldValue = Convert.ToString(now.Value), OldKind = now.Kind });
        }

        /// <summary>원래 값을 먼저 저장한 뒤 바꾸고, 바뀐 값을 다시 읽어 확인한다.</summary>
        public List<string> Apply(IReadOnlyList<FixItem> plan)
        {
            RequireGameClosed();
            // 결과를 본 뒤 사용자가 직접 바꿨을 수 있으므로 바꾸기 직전의 값을 되돌릴 값으로 저장한다.
            foreach (var item in plan) Refresh(item);
            Directory.CreateDirectory(user.BackupFolder);
            string backup = Path.Combine(user.BackupFolder, $"되돌리기-{DateTime.Now:yyyyMMdd-HHmmss-fff}.json");
            File.WriteAllText(backup, new JavaScriptSerializer().Serialize(plan), new UTF8Encoding(true));
            var messages = new List<string>();
            foreach (var group in plan.GroupBy(x => x.Id))
            {
                string title = group.First().Title;
                try
                {
                    foreach (var item in group) { Write(item, item.Target, item.Kind); if (!Matches(item, item.Target)) throw new InvalidOperationException("바꾼 값이 적용되지 않았습니다."); }
                    messages.Add("완료: " + title);
                }
                catch (Exception e) when (IsExpected(e)) { messages.Add($"실패: {title} ({e.Message})"); }
            }
            return messages;
        }

        void Refresh(FixItem item)
        {
            if (string.IsNullOrEmpty(item.Path)) { item.OldValue = getPower().ToString(); return; }
            var now = SystemReader.Get(user.Root, item.Path, item.Name);
            if (now.Exists && !IsRestorable(now.Kind)) throw new InvalidOperationException("그사이 설정 형식이 바뀌었습니다. 다시 점검해 주세요.");
            item.OldExists = now.Exists; item.OldValue = Convert.ToString(now.Value); item.OldKind = now.Kind;
        }

        public bool CanUndo => Backups().Count > 0;
        List<string> Backups() => Directory.Exists(user.BackupFolder) ? Directory.GetFiles(user.BackupFolder, "되돌리기-*.json").OrderByDescending(x => x, StringComparer.Ordinal).ToList() : new List<string>();

        public List<string> Undo()
        {
            RequireGameClosed();
            var messages = new List<string>();
            foreach (string file in Backups())
            {
                bool failed = false;
                List<FixItem> items;
                try { items = new JavaScriptSerializer().Deserialize<List<FixItem>>(File.ReadAllText(file)) ?? new List<FixItem>(); }
                catch (Exception e) when (e is ArgumentException || e is InvalidOperationException || IsExpected(e)) { messages.Add("실패: 저장된 원래 값을 읽지 못했습니다. " + Path.GetFileName(file)); Retire(file, ".broken"); continue; }
                foreach (var item in items.Where(x => x != null))
                {
                    try
                    {
                        if (!IsAllowed(item)) throw new InvalidOperationException("이 프로그램이 다루는 설정이 아닙니다.");
                        // 그사이 사용자가 직접 바꾼 값은 덮어쓰지 않는다.
                        if (!Matches(item, item.Target)) continue;
                        if (item.OldExists) Write(item, item.OldValue, item.OldKind);
                        else using (var key = user.Root.OpenSubKey(item.Path, true)) key?.DeleteValue(item.Name, false);
                        messages.Add("되돌림: " + item.Title);
                    }
                    catch (Exception e) when (IsExpected(e)) { failed = true; messages.Add($"실패: {item.Title} ({e.Message})"); }
                }
                if (!failed) Retire(file, ".done");
            }
            return messages.Distinct().ToList();
        }

        static void Retire(string file, string extension) { string target = Path.ChangeExtension(file, extension); File.Delete(target); File.Move(file, target); }

        // 저장 파일이 바뀌었더라도 이 프로그램이 다루는 항목 밖은 쓰지 않는다.
        static bool IsAllowed(FixItem x)
        {
            if (string.IsNullOrEmpty(x.Path)) return Guid.TryParse(x.OldValue, out _) && x.Target == PowerPlan.HighPerformance.ToString();
            if (x.Path == SystemReader.GpuKey) return x.Name != null && x.Name.EndsWith(@"\TslGame.exe", StringComparison.OrdinalIgnoreCase);
            return x.Path == SystemReader.DvrKey && x.Name == "GameDVR_Enabled"
                || x.Path == SystemReader.CaptureKey && (x.Name == "AppCaptureEnabled" || x.Name == "HistoricalCaptureEnabled")
                || x.Path == SystemReader.GameBarKey && x.Name == "AutoGameModeEnabled";
        }

        static bool IsRestorable(string kind) => kind == "DWord" || kind == "QWord" || kind == "String";

        void Write(FixItem item, string value, string kind)
        {
            if (string.IsNullOrEmpty(item.Path)) { setPower(Guid.Parse(value)); return; }
            using (var key = user.Root.CreateSubKey(item.Path))
            {
                if (value == null || !IsRestorable(kind)) throw new InvalidOperationException("알 수 없는 설정 형식입니다.");
                if (kind == "DWord") key.SetValue(item.Name, int.Parse(value), RegistryValueKind.DWord);
                else if (kind == "QWord") key.SetValue(item.Name, long.Parse(value), RegistryValueKind.QWord);
                else key.SetValue(item.Name, value, RegistryValueKind.String);
            }
        }

        bool Matches(FixItem item, string value)
        {
            if (string.IsNullOrEmpty(item.Path)) return getPower().ToString() == value;
            var now = SystemReader.Get(user.Root, item.Path, item.Name);
            return now.Exists && Convert.ToString(now.Value) == value;
        }

        void RequireGameClosed() { if (gameRunning()) throw new InvalidOperationException("배그가 켜져 있습니다. 배그를 끄고 10초쯤 뒤에 다시 눌러 주세요."); }

        static bool IsExpected(Exception e) => e is IOException || e is UnauthorizedAccessException || e is System.Security.SecurityException || e is InvalidOperationException || e is System.ComponentModel.Win32Exception || e is FormatException || e is OverflowException || e is ArgumentException;
    }
}
