using System;
using System.IO;
using System.Runtime.InteropServices;

namespace FrameDropChecker
{
    /// <summary>NVIDIA 드라이버의 조회 기능. 값을 읽기만 하고 설정은 바꾸지 않는다.</summary>
    sealed class NvidiaLink : IDisposable
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr LoadLibraryExW(string path, IntPtr reserved, uint flags);
        [DllImport("nvml.dll")] static extern int nvmlInit_v2();
        [DllImport("nvml.dll")] static extern int nvmlShutdown();
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetCurrPcieLinkWidth(IntPtr device, out uint value);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetMaxPcieLinkWidth(IntPtr device, out uint value);

        readonly IntPtr device;
        NvidiaLink(IntPtr device) { this.device = device; }

        static NvidiaLink Open()
        {
            // 다른 폴더의 같은 이름 파일을 불러오지 않도록 드라이버가 설치한 위치만 쓴다.
            string path = Path.Combine(Environment.SystemDirectory, "nvml.dll");
            if (!File.Exists(path) || LoadLibraryExW(path, IntPtr.Zero, 0) == IntPtr.Zero) return null;
            try
            {
                if (nvmlInit_v2() != 0) return null;
                if (nvmlDeviceGetHandleByIndex_v2(0, out IntPtr device) == 0) return new NvidiaLink(device);
                nvmlShutdown();
                return null;
            }
            catch (EntryPointNotFoundException) { return null; }
        }

        /// <summary>그래픽카드가 메인보드와 연결된 폭.</summary>
        public static (int Current, int Max)? Read()
        {
            using (var link = Open())
                try { return link != null && nvmlDeviceGetCurrPcieLinkWidth(link.device, out uint now) == 0 && nvmlDeviceGetMaxPcieLinkWidth(link.device, out uint max) == 0 ? ((int)now, (int)max) : ((int, int)?)null; }
                catch (EntryPointNotFoundException) { return null; }
        }

        public void Dispose() => nvmlShutdown();
    }
}
