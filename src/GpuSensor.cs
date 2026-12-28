using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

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
    /// 그래픽카드 온도와 전력을 읽는다. 작업 관리자가 쓰는 Windows 조회 기능과 NVIDIA 드라이버의 조회 기능만 쓴다.
    /// 게임 프로세스를 다루지 않고, 커널 드라이버를 설치하지 않으며, 그래픽카드 설정을 바꾸지 않는다.
    /// </summary>
    public sealed class GpuSensor : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)] struct AdapterInfo { public uint Handle, LuidLow; public int LuidHigh; public uint Sources; public int Precise; }
        [StructLayout(LayoutKind.Sequential)] struct AdapterList { public uint Count; public IntPtr Adapters; }
        [StructLayout(LayoutKind.Sequential)] struct AdapterQuery { public uint Handle; public int Type; public IntPtr Data; public uint Size; }
        [DllImport("gdi32.dll")] static extern int D3DKMTEnumAdapters2(ref AdapterList list);
        [DllImport("gdi32.dll")] static extern int D3DKMTQueryAdapterInfo(ref AdapterQuery query);
        [DllImport("gdi32.dll")] static extern int D3DKMTCloseAdapter(ref uint handle);
        const int SegmentSize = 3, RegistryInfo = 8, PerformanceData = 62, PerformanceCaps = 63;
        // 한계 온도를 알려 주지 않는 그래픽카드에서 과열로 보는 온도.
        const double DefaultHotTemperature = 95;

        uint adapter;
        double hotTemperature;
        NvidiaLink nvidia;

        internal static bool IsHot(ulong reasons) => (reasons & 0x60) != 0;
        internal static bool IsPowerCut(ulong reasons) => (reasons & 0x80) != 0;

        public GpuReading Read()
        {
            if (adapter == 0) Open();
            var r = new GpuReading { Time = DateTime.Now };
            byte[] data = adapter == 0 ? null : Query(adapter, PerformanceData, 64);
            // 드라이버가 다시 시작되면 예전 연결은 못 쓰므로 다음 번에 새로 연다.
            if (data == null) { Dispose(); return r; }
            uint power = BitConverter.ToUInt32(data, 52), temperature = BitConverter.ToUInt32(data, 56);
            if (temperature > 0) r.Temperature = temperature / 10.0;
            if (power > 0) r.PowerPercent = power / 10.0;
            nvidia?.Fill(r);
            if (r.Hot == null && r.Temperature != null) r.Hot = r.Temperature >= hotTemperature;
            return r;
        }

        // 그래픽카드가 둘이면 전용 메모리가 큰 쪽을 게임용으로 본다.
        void Open()
        {
            var list = new AdapterList();
            if (D3DKMTEnumAdapters2(ref list) != 0 || list.Count == 0) return;
            int size = Marshal.SizeOf(typeof(AdapterInfo));
            list.Adapters = Marshal.AllocHGlobal(size * (int)list.Count);
            try
            {
                if (D3DKMTEnumAdapters2(ref list) != 0) return;
                var all = Enumerable.Range(0, (int)list.Count).Select(i => ((AdapterInfo)Marshal.PtrToStructure(list.Adapters + i * size, typeof(AdapterInfo))).Handle).ToList();
                adapter = all.Where(h => Query(h, PerformanceData, 64) != null).OrderByDescending(h => { var m = Query(h, SegmentSize, 24); return m == null ? 0 : BitConverter.ToUInt64(m, 0); }).FirstOrDefault();
                foreach (uint handle in all.Where(h => h != adapter)) { uint h = handle; D3DKMTCloseAdapter(ref h); }
            }
            finally { Marshal.FreeHGlobal(list.Adapters); }
            if (adapter == 0) return;
            var caps = Query(adapter, PerformanceCaps, 40);
            double limit = caps == null ? 0 : BitConverter.ToUInt32(caps, 28) / 10.0;
            hotTemperature = limit > 0 ? limit : DefaultHotTemperature;
            var name = Query(adapter, RegistryInfo, 2080);
            if (name != null && Encoding.Unicode.GetString(name, 0, 520).IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0) nvidia = NvidiaLink.Open();
        }

        static byte[] Query(uint handle, int type, int size)
        {
            IntPtr memory = Marshal.AllocHGlobal(size);
            try
            {
                var bytes = new byte[size];
                Marshal.Copy(bytes, 0, memory, size);
                var query = new AdapterQuery { Handle = handle, Type = type, Data = memory, Size = (uint)size };
                if (D3DKMTQueryAdapterInfo(ref query) != 0) return null;
                Marshal.Copy(memory, bytes, 0, size);
                return bytes;
            }
            finally { Marshal.FreeHGlobal(memory); }
        }

        public void Dispose()
        {
            nvidia?.Dispose(); nvidia = null;
            if (adapter != 0) D3DKMTCloseAdapter(ref adapter);
            adapter = 0;
        }
    }
}
