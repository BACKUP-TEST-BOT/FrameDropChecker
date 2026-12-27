using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace FrameDropChecker
{
    /// <summary>기록 파일에서 읽은 게임의 화면 신호와 앞창 변화. 시각은 FILETIME(UTC)이다.</summary>
    public sealed class TraceData
    {
        public Dictionary<int, List<long>> Presents = new Dictionary<int, List<long>>();
        public List<(long Start, long End, int Process)> Runs = new List<(long, long, int)>();
        public List<(long Time, int Process)> Focus = new List<(long, int)>();
    }

    /// <summary>
    /// Windows에 들어 있는 이벤트 기록(ETW)을 파일로 남기게 한다. 켜 두기만 하면 Windows가 기록하므로
    /// 이 프로그램은 종료해도 된다. 그래픽 커널의 '화면 한 장 내보냄', 프로그램의 시작과 끝, 앞창 바뀜만 남긴다.
    /// </summary>
    public static class GraphicsTrace
    {
        public const string SessionName = "FrameDropChecker";
        const int Properties = 120, NameBytes = 1024, BufferSize = Properties + NameBytes * 2, MaximumMB = 1024;
        const ushort PresentId = 184, StartId = 1, StopId = 2, FocusId = 26;
        static readonly Guid DxgKrnl = new Guid("802ec45a-1e99-4b83-9920-87c98277ba9d"), KernelProcess = new Guid("22fb2cd6-0e7b-422b-a0c7-2fad1fd0e716"), Win32k = new Guid("8c416c79-d49b-4f01-a467-e56d3aa8234c");

        delegate void RecordCallback(IntPtr record);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] static extern uint StartTraceW(out ulong session, string name, IntPtr properties);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] static extern uint ControlTraceW(ulong session, string name, IntPtr properties, uint control);
        [DllImport("advapi32.dll")] static extern uint EnableTraceEx2(ulong session, ref Guid provider, uint control, byte level, ulong any, ulong all, uint timeout, IntPtr parameters);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern ulong OpenTraceW(IntPtr logfile);
        [DllImport("advapi32.dll")] static extern uint ProcessTrace(ulong[] handles, uint count, IntPtr start, IntPtr end);
        [DllImport("advapi32.dll")] static extern uint CloseTrace(ulong handle);

        public static void Start(string file)
        {
            Stop();
            IntPtr p = NewProperties(file);
            ulong session;
            try { Check(StartTraceW(out session, SessionName, p)); } finally { Marshal.FreeHGlobal(p); }
            try
            {
                Enable(session, DxgKrnl, 0x8000001, PresentId);
                Enable(session, KernelProcess, 0x10, StartId, StopId);
                try { Enable(session, Win32k, 0, FocusId); } catch (Win32Exception) { }   // 앞창 기록이 없는 Windows에서는 생략한다.
            }
            catch { Stop(); throw; }
        }

        public static void Stop()
        {
            IntPtr p = NewProperties("");
            try { ControlTraceW(0, SessionName, p, 1); } finally { Marshal.FreeHGlobal(p); }
        }

        static void Check(uint error) { if (error != 0) throw new Win32Exception((int)error); }

        // 필요한 종류의 기록만 남기도록 번호로 걸러 부담과 파일 크기를 줄인다.
        static void Enable(ulong session, Guid provider, ulong keywords, params ushort[] ids)
        {
            int size = 4 + ids.Length * 2;
            IntPtr filter = Zeroed(size), descriptor = Zeroed(16), parameters = Zeroed(48);
            try
            {
                Marshal.WriteByte(filter, 0, 1); Marshal.WriteInt16(filter, 2, (short)ids.Length);
                for (int i = 0; i < ids.Length; i++) Marshal.WriteInt16(filter, 4 + i * 2, (short)ids[i]);
                Marshal.WriteInt64(descriptor, 0, filter.ToInt64()); Marshal.WriteInt32(descriptor, 8, size); Marshal.WriteInt32(descriptor, 12, unchecked((int)0x80000200));
                Marshal.WriteInt32(parameters, 0, 2); Marshal.WriteIntPtr(parameters, 32, descriptor); Marshal.WriteInt32(parameters, 40, 1);
                Check(EnableTraceEx2(session, ref provider, 1, 5, keywords, 0, 0, parameters));
            }
            finally { Marshal.FreeHGlobal(filter); Marshal.FreeHGlobal(descriptor); Marshal.FreeHGlobal(parameters); }
        }

        // EVENT_TRACE_PROPERTIES(x64, 120바이트) 뒤에 세션 이름과 파일 이름 자리가 온다.
        static IntPtr NewProperties(string file)
        {
            byte[] name = Encoding.Unicode.GetBytes(file + "\0");
            if (name.Length > NameBytes) throw new ArgumentException("기록 파일 경로가 너무 깁니다.");
            IntPtr p = Zeroed(BufferSize);
            Marshal.WriteInt32(p, 0, BufferSize); Marshal.WriteInt32(p, 40, 1); Marshal.WriteInt32(p, 44, 0x20000);
            Marshal.WriteInt32(p, 48, 64); Marshal.WriteInt32(p, 52, 4); Marshal.WriteInt32(p, 56, 32); Marshal.WriteInt32(p, 60, MaximumMB);
            Marshal.WriteInt32(p, 64, 1); Marshal.WriteInt32(p, 68, 1);     // 최대 크기에 닿으면 멈춘다. 게임이 시작된 기록이 든 앞부분은 지워지지 않는다.
            Marshal.WriteInt32(p, 112, Properties + NameBytes); Marshal.WriteInt32(p, 116, Properties);
            Marshal.Copy(name, 0, p + Properties + NameBytes, name.Length);
            return p;
        }

        public static TraceData Read(string file, string gameExe)
        {
            var data = new TraceData();
            var starts = new Dictionary<int, long>();
            long last = 0;
            byte[] image = Encoding.Unicode.GetBytes("\\" + gameExe);
            Exception failure = null;
            RecordCallback callback = record =>
            {
                try
                {
                    var provider = (Guid)Marshal.PtrToStructure(record + 24, typeof(Guid));
                    ushort id = (ushort)Marshal.ReadInt16(record, 40);
                    long time = Marshal.ReadInt64(record, 16);
                    last = Math.Max(last, time);
                    if (provider == DxgKrnl && id == PresentId)
                    {
                        int process = Marshal.ReadInt32(record, 12);
                        if (starts.ContainsKey(process)) data.Presents[process].Add(time);
                        return;
                    }
                    int length = (ushort)Marshal.ReadInt16(record, 86);
                    IntPtr body = Marshal.ReadIntPtr(record, 96);
                    if (provider == KernelProcess && length >= 4)
                    {
                        int process = Marshal.ReadInt32(body);
                        if (id == StartId)
                        {
                            var bytes = new byte[length]; Marshal.Copy(body, bytes, 0, length);
                            if (!Contains(bytes, image)) return;
                            starts[process] = time;
                            if (!data.Presents.ContainsKey(process)) data.Presents[process] = new List<long>();
                        }
                        else if (id == StopId && starts.TryGetValue(process, out long begin)) { data.Runs.Add((begin, time, process)); starts.Remove(process); }
                    }
                    else if (provider == Win32k && id == FocusId && length >= 12) data.Focus.Add((time, Marshal.ReadInt32(body, 8)));
                }
                catch (Exception e) { failure = failure ?? e; }     // 네이티브 코드로 예외가 넘어가지 않게 한다.
            };

            // EVENT_TRACE_LOGFILEW(x64, 448바이트)
            IntPtr logfile = Zeroed(448), name = Marshal.StringToHGlobalUni(file);
            try
            {
                Marshal.WriteIntPtr(logfile, 0, name); Marshal.WriteInt32(logfile, 28, 0x10000000);
                Marshal.WriteIntPtr(logfile, 424, Marshal.GetFunctionPointerForDelegate(callback));
                ulong trace = OpenTraceW(logfile);
                if (trace == ulong.MaxValue) throw new Win32Exception(Marshal.GetLastWin32Error());
                try { Check(ProcessTrace(new[] { trace }, 1, IntPtr.Zero, IntPtr.Zero)); } finally { CloseTrace(trace); }
                GC.KeepAlive(callback);
            }
            finally { Marshal.FreeHGlobal(logfile); Marshal.FreeHGlobal(name); }
            if (failure != null) throw new InvalidOperationException("화면 기록을 읽지 못했습니다.", failure);
            foreach (var run in starts) data.Runs.Add((run.Value, last, run.Key));
            return data;
        }

        internal static bool Contains(byte[] all, byte[] part)
        {
            bool Same(byte a, byte b) => a == b || a < 128 && b < 128 && char.ToUpperInvariant((char)a) == char.ToUpperInvariant((char)b);
            for (int i = 0; i + part.Length <= all.Length; i++) { int k = 0; while (k < part.Length && Same(all[i + k], part[k])) k++; if (k == part.Length) return true; }
            return false;
        }

        static IntPtr Zeroed(int size) { IntPtr p = Marshal.AllocHGlobal(size); for (int i = 0; i < size; i++) Marshal.WriteByte(p, i, 0); return p; }
    }
}
