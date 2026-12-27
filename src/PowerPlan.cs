using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace FrameDropChecker
{
    public static class PowerPlan
    {
        public static readonly Guid HighPerformance = new Guid("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
        static readonly Guid Balanced = new Guid("381b4222-f694-41f0-9685-ff5bb260df2e"), PowerSaver = new Guid("a1841308-3541-4fab-bc81-f71556f20b4a");
        // '최고의 성능'이나 제조사·사용자 설정은 더 알맞을 수 있으므로 Windows 기본 설정일 때만 바꾸자고 한다.
        public static bool IsImprovable(Guid? scheme) => scheme == Balanced || scheme == PowerSaver;
        [DllImport("powrprof.dll")] static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr scheme);
        [DllImport("powrprof.dll")] static extern uint PowerSetActiveScheme(IntPtr root, ref Guid scheme);
        [DllImport("powrprof.dll")] static extern uint PowerEnumerate(IntPtr root, IntPtr scheme, IntPtr group, uint access, uint index, ref Guid buffer, ref uint size);
        [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr memory);

        public static Guid GetActive()
        {
            uint error = PowerGetActiveScheme(IntPtr.Zero, out IntPtr pointer);
            if (error != 0) throw new Win32Exception((int)error);
            try { return (Guid)Marshal.PtrToStructure(pointer, typeof(Guid)); } finally { LocalFree(pointer); }
        }

        public static bool Exists(Guid scheme)
        {
            var found = Guid.Empty; uint size = 16;
            for (uint i = 0; PowerEnumerate(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 16, i, ref found, ref size) == 0; i++, size = 16)
                if (found == scheme) return true;
            return false;
        }

        public static void SetActive(Guid scheme)
        {
            uint error = PowerSetActiveScheme(IntPtr.Zero, ref scheme);
            if (error != 0) throw new Win32Exception((int)error);
        }
    }
}
