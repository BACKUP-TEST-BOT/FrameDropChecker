using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Web.Script.Serialization;

namespace FrameDropChecker
{
    /// <summary>
    /// 게임하는 동안의 기록은 Windows의 기록 기능이 맡는다. Start로 켠 뒤 이 프로그램은 종료하고,
    /// 게임이 끝난 뒤 다시 실행되어 Finish로 기록을 읽는다.
    /// </summary>
    public sealed class WindowsRecorder
    {
        const string SetName = "FrameDropChecker", SensorFile = "sensors.csv";
        public const int MaximumHours = 3;
        const long RequiredBytes = 3L << 30;
        // 관리자만 쓸 수 있는 Program Files 아래에 둔다. 일반 권한의 다른 프로그램이 기록 위치를 바꿔치기할 수 없다.
        readonly string root;
        string StateFile => Path.Combine(root, "state.json");
        string PreparingFile => Path.Combine(root, "preparing");
        string RetryFile => Path.Combine(root, "retry");

        public WindowsRecorder() : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "FrameDropChecker", "recording")) { }
        internal WindowsRecorder(string root) { this.root = root; }

        public bool HasRecording => File.Exists(StateFile);
        /// <summary>준비하는 도중에 닫혀 결과를 만들 수 없는 기록이 남아 있다.</summary>
        public bool WasInterrupted => !HasRecording && File.Exists(PreparingFile);

        /// <summary>기록을 켠다. withGpu이면 그래픽카드 온도와 전력도 함께 남긴다(기본 모드).</summary>
        public void Start(bool withGpu)
        {
            Discard();
            if (new DriveInfo(Path.GetPathRoot(root)).AvailableFreeSpace < RequiredBytes) throw new InvalidOperationException($"{Path.GetPathRoot(root)} 드라이브 공간이 부족합니다.\n3GB 이상 비우세요.");
            // 기록마다 새 폴더를 써서, 지난 파일이 다른 프로그램에 잡혀 있어도 새로 시작할 수 있다.
            string folder = Path.Combine(root, DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            Directory.CreateDirectory(folder);
            var paths = PerformanceLog.LocalPaths();
            if (!paths.ContainsKey("core") || !paths.ContainsKey("process")) throw new InvalidOperationException("Windows 성능 기록 기능이 고장 났습니다.\n관리자 명령 프롬프트에서 lodctr /R 을 실행하세요.");
            try
            {
                File.WriteAllText(PreparingFile, "");
                StartCounters(folder, paths);
                GraphicsTrace.Start(Path.Combine(folder, "events.etl"));
                if (withGpu) SensorLog.Start(Path.Combine(folder, SensorFile));
                paths["folder"] = folder;
                File.WriteAllText(StateFile, new JavaScriptSerializer().Serialize(paths), new UTF8Encoding(true));
                File.Delete(PreparingFile);
            }
            catch { Discard(); throw; }
        }

        static void StartCounters(string folder, Dictionary<string, string> paths)
        {
            string E(string text) => SecurityElement.Escape(text);
            string xml = $"<?xml version=\"1.0\" encoding=\"UTF-16\"?><DataCollectorSet><Name>{SetName}</Name><Duration>{MaximumHours * 3600}</Duration><RootPath>{E(folder)}</RootPath><OutputLocation>{E(folder)}</OutputLocation><SubdirectoryFormat>0</SubdirectoryFormat>"
                + "<PerformanceCounterDataCollector><Name>counters</Name><FileName>counters</FileName><FileNameFormat>0</FileNameFormat><LogOverwrite>-1</LogOverwrite><LogAppend>0</LogAppend><LogCircular>0</LogCircular><SampleInterval>1</SampleInterval><SegmentMaxRecords>0</SegmentMaxRecords><LogFileFormat>3</LogFileFormat>"
                + string.Concat(paths.Values.Select(p => $"<Counter>{E(p)}</Counter>")) + "</PerformanceCounterDataCollector></DataCollectorSet>";
            dynamic set = NewSet();
            set.SetXml(xml);
            set.Commit(SetName, null, 3);      // plaCreateOrModify
            set.Start(true);
        }

        static dynamic NewSet() => Activator.CreateInstance(Type.GetTypeFromProgID("Pla.DataCollectorSet") ?? throw new InvalidOperationException("이 Windows에는 성능 기록 기능이 없습니다."));

        static void StopCounters()
        {
            dynamic set = NewSet();
            try { set.Query(SetName, null); } catch (Exception e) when (e is COMException || e is IOException) { return; }     // 만든 적이 없거나 이미 지워졌다.
            try { set.Stop(true); } catch (Exception e) when (e is COMException || e is IOException) { }          // 시간이 다 되어 이미 멈췄다.
            try { set.Delete(); } catch (Exception e) when (e is COMException || e is IOException || e is UnauthorizedAccessException) { Trace.WriteLine(e); }     // 다음에 시작할 때 덮어쓴다.
        }

        static void Stop() { GraphicsTrace.Stop(); StopCounters(); SensorLog.Stop(); }

        public List<Sample> Finish(SystemFacts facts, string gameName = "TslGame")
        {
            Stop();
            var paths = new JavaScriptSerializer().Deserialize<Dictionary<string, string>>(File.ReadAllText(StateFile));
            string folder = paths["folder"], events = Path.Combine(folder, "events.etl"); paths.Remove("folder");
            string counters = Directory.GetFiles(folder, "*.blg", SearchOption.AllDirectories).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
            if (counters == null || !File.Exists(events)) throw new InvalidOperationException("기록 파일이 없습니다. 다시 점검하세요.");
            var samples = SampleBuilder.Build(PerformanceLog.Read(counters, paths), GraphicsTrace.Read(events, gameName + ".exe"), facts, gameName);
            SensorLog.Merge(samples, SensorLog.Read(Path.Combine(folder, SensorFile)));
            return samples;
        }

        /// <summary>읽지 못한 기록을 한 번 더 시도하도록 남긴다. 이미 한 번 남겼으면 false.</summary>
        public bool KeepForRetry()
        {
            if (!HasRecording || File.Exists(RetryFile)) return false;
            try { File.WriteAllText(RetryFile, ""); return true; } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return false; }
        }

        /// <summary>기록을 멈추고 지운다. 다른 프로그램이 잡고 있는 파일은 남기고 다음에 다시 지운다.</summary>
        public bool Discard() { Stop(); return DeleteFiles(); }

        internal bool DeleteFiles()
        {
            if (!Directory.Exists(root)) return true;
            bool clean = true;
            // 상태 파일부터 지워 같은 기록을 두 번 분석하지 않게 한다.
            foreach (string file in new[] { StateFile, PreparingFile, RetryFile }.Concat(Directory.GetFiles(root, "*", SearchOption.AllDirectories)))
                try { File.Delete(file); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { clean = false; Trace.WriteLine(e); }
            if (clean) try { Directory.Delete(root, true); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { clean = false; Trace.WriteLine(e); }
            return clean;
        }
    }
}
