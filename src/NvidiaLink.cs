using System;
using System.IO;
using System.Runtime.InteropServices;

namespace FrameDropChecker
{
    /// <summary>NVIDIA 드라이버의 조회 기능으로 그래픽카드 연결 폭만 읽는다. 게임이 꺼져 있을 때만 쓴다.</summary>
    static class NvidiaLink
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr LoadLibraryExW(string path, IntPtr reserved, uint flags);
        [DllImport("nvml.dll")] static extern int nvmlInit_v2();
        [DllImport("nvml.dll")] static extern int nvmlShutdown();
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetCurrPcieLinkWidth(IntPtr device, out uint value);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetMaxPcieLinkWidth(IntPtr device, out uint value);

        public static (int Current, int Max)? Read()
        {
            // 다른 폴더의 같은 이름 파일을 불러오지 않도록 드라이버가 설치한 위치만 쓴다.
            string path = Path.Combine(Environment.SystemDirectory, "nvml.dll");
            if (!File.Exists(path) || LoadLibraryExW(path, IntPtr.Zero, 0) == IntPtr.Zero) return null;
            try
            {
                if (nvmlInit_v2() != 0) return null;
                try { return nvmlDeviceGetHandleByIndex_v2(0, out IntPtr device) == 0 && nvmlDeviceGetCurrPcieLinkWidth(device, out uint now) == 0 && nvmlDeviceGetMaxPcieLinkWidth(device, out uint max) == 0 ? ((int)now, (int)max) : ((int, int)?)null; }
                finally { nvmlShutdown(); }
            }
            catch (EntryPointNotFoundException) { return null; }
        }
    }
}
