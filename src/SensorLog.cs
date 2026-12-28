using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;

namespace FrameDropChecker
{
    /// <summary>한 시점의 그래픽카드 상태. 읽지 못한 값은 null이다.</summary>
    public sealed class GpuReading
    {
        public DateTime Time;
        public double? Temperature, PowerPercent, PowerWatts;
        public int? ClockMHz;
        /// <summary>열 때문에, 또는 전력 공급 신호 때문에 스스로 속도를 낮춘 상태.</summary>
        public bool? Hot, PowerCut;
    }

    /// <summary>
    /// 기본 모드의 그래픽카드 온도와 전력 기록. NVIDIA 드라이버에 들어 있는 공식 도구(nvidia-smi)를
    /// Windows 작업 스케줄러가 실행하므로, 배그를 하는 동안 이 프로그램은 꺼져 있다.
    /// shortcut: 도구가 60줄쯤 모아서 쓰므로 멈추기 직전 1~2분은 남지 않는다. 그 구간이 필요해지면 도구를 정상 종료시키는 방법을 찾는다.
    /// </summary>
    public static class SensorLog
    {
        // 온도 읽기에는 관리자 권한이 필요 없으므로, Windows 서비스 계정 중 권한이 가장 낮은 LOCAL SERVICE로 실행한다.
        const string TaskName = "FrameDropChecker", Account = "S-1-5-19";
        const int CreateOrUpdate = 6, ServiceAccount = 5, Running = 4;
        const string Query = "-i 0 --query-gpu=timestamp,temperature.gpu,power.draw,power.limit,clocks.gr,clocks_throttle_reasons.active --format=csv,noheader,nounits";
        // 다른 폴더의 같은 이름 파일을 실행하지 않도록 드라이버가 설치한 위치만 쓴다.
        static readonly string Tool = Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe");

        public static bool Supported => File.Exists(Tool);

        public static void Start(string file)
        {
            // 이 계정은 기록 폴더에 쓸 수 없으므로, 빈 파일을 먼저 만들고 그 파일에만 쓰기를 허용한다.
            File.WriteAllText(file, "");
            var access = File.GetAccessControl(file);
            access.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(Account), FileSystemRights.Read | FileSystemRights.Write, AccessControlType.Allow));
            File.SetAccessControl(file, access);

            // 같은 계정으로 한 번 읽어 보고 맡긴다. 게임이 끝난 뒤에야 빈 기록을 알게 되는 일을 막는다.
            dynamic once = Run(file, "");
            // 작업 상태는 대기 중이거나 지난 결과일 수 있으므로, 실제로 적힌 온도를 보고 판단한다.
            bool read = false;
            for (int i = 0; i < 150 && (!read || once.State == Running); i++) { Thread.Sleep(100); read = Read(file).Any(r => r.Temperature != null); }
            if (!read || once.State == Running) throw new InvalidOperationException("그래픽카드 온도를 읽지 못했습니다.\n그래픽 드라이버를 다시 설치하거나 안전 모드를 쓰세요.");

            dynamic task = Run(file, " -l 1");
            for (int i = 0; i < 150 && task.State != Running; i++) Thread.Sleep(100);
            Thread.Sleep(1000);     // 바로 꺼지는지 본다.
            if (task.State != Running) throw new InvalidOperationException("온도 기록을 시작하지 못했습니다.\n안전 모드를 쓰세요.");
        }

        static dynamic Run(string file, string repeat)
        {
            string E(string text) => SecurityElement.Escape(text);
            string xml = "<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\"><RegistrationInfo><Description>프레임 점검기 기본 모드: 그래픽카드 온도와 전력 기록</Description></RegistrationInfo>"
                + $"<Principals><Principal id=\"a\"><UserId>{Account}</UserId></Principal></Principals>"
                + $"<Settings><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><ExecutionTimeLimit>PT{WindowsRecorder.MaximumHours}H</ExecutionTimeLimit></Settings>"
                + $"<Actions Context=\"a\"><Exec><Command>{E(Tool)}</Command><Arguments>{E($"{Query}{repeat} -f \"{file}\"")}</Arguments></Exec></Actions></Task>";
            // 작업 스케줄러가 멀쩡한 요청을 드물게 거절하므로 두 번까지 다시 해 본다.
            for (int left = 2; ; left--)
                try
                {
                    dynamic task = Folder().RegisterTask(TaskName, xml, CreateOrUpdate, null, null, ServiceAccount);
                    task.Run(null);
                    return task;
                }
                catch (Exception e) when (left > 0 && (e is ArgumentException || e is COMException)) { Trace.WriteLine(e); Thread.Sleep(300); }
        }

        public static void Stop()
        {
            try
            {
                dynamic folder = Folder(), task;
                try { task = folder.GetTask(TaskName); } catch (FileNotFoundException) { return; }     // 안전 모드였거나 이미 지웠다.
                task.Stop(0);
                for (int i = 0; i < 50 && task.State == Running; i++) Thread.Sleep(100);
                folder.DeleteTask(TaskName, 0);
            }
            catch (Exception e) when (e is COMException || e is ArgumentException || e is IOException || e is UnauthorizedAccessException) { Trace.WriteLine(e); }     // 온도 없이도 나머지 결과는 만든다.
        }

        static dynamic Folder()
        {
            dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true));
            service.Connect();
            return service.GetFolder("\\");
        }

        internal static bool IsHot(ulong reasons) => (reasons & 0x60) != 0;
        internal static bool IsPowerCut(ulong reasons) => (reasons & 0x80) != 0;

        internal static GpuReading Parse(string line)
        {
            // 도구가 멈출 때 마지막 줄이 잘릴 수 있다.
            var p = (line ?? "").Split(',').Select(x => x.Trim()).ToArray();
            if (p.Length != 6 || !p[5].StartsWith("0x") && !p[5].StartsWith("[") || p[5].StartsWith("0x") && p[5].Length != 18
                || !DateTime.TryParseExact(p[0], "yyyy/MM/dd HH:mm:ss.fff", CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out DateTime time)) return null;
            double? N(int i) => double.TryParse(p[i], NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : (double?)null;
            var r = new GpuReading { Time = time, Temperature = N(1), PowerWatts = N(2), ClockMHz = (int?)N(4) };
            if (N(3) > 0) r.PowerPercent = r.PowerWatts / N(3) * 100;
            if (ulong.TryParse(p[5].Substring(Math.Min(2, p[5].Length)), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ulong reasons)) { r.Hot = IsHot(reasons); r.PowerCut = IsPowerCut(reasons); }
            return r;
        }

        public static List<GpuReading> Read(string file)
        {
            var result = new List<GpuReading>();
            if (!File.Exists(file)) return result;
            using (var reader = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)))
                for (string line; (line = reader.ReadLine()) != null;)
                    if (Parse(line) is GpuReading r) result.Add(r);
            return result;
        }

        public static void Merge(List<Sample> samples, List<GpuReading> readings)
        {
            var sorted = readings.OrderBy(r => r.Time).ToList();
            int k = 0;
            foreach (var s in samples.OrderBy(s => s.Time))
            {
                while (k + 1 < sorted.Count && Math.Abs((sorted[k + 1].Time - s.Time).Ticks) <= Math.Abs((sorted[k].Time - s.Time).Ticks)) k++;
                if (k >= sorted.Count || Math.Abs((sorted[k].Time - s.Time).TotalSeconds) > 1.5) continue;
                var r = sorted[k];
                s.GpuTemp = r.Temperature; s.GpuPowerPercent = r.PowerPercent; s.GpuPowerWatts = r.PowerWatts; s.GpuClock = r.ClockMHz; s.GpuHot = r.Hot; s.GpuPowerCut = r.PowerCut;
            }
        }
    }
}
