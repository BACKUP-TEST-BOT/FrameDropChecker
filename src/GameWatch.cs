using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;

namespace FrameDropChecker
{
    /// <summary>
    /// 배그가 켜지면 이 프로그램을 즉시 끝낸다. 화면 스레드와 따로 돌기 때문에
    /// 오류 창이나 확인 상자가 떠 있거나 다른 작업이 멈춰 있어도 동작한다. 켜 둔 Windows 기록은 그대로 이어진다.
    /// </summary>
    static class GameWatch
    {
        [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")] static extern bool TerminateProcess(IntPtr process, uint code);

        public static void ExitWhenGameStarts() => Run(() =>
        {
            while (true)
            {
                bool running = false;
                try { running = SystemReader.IsGameRunning(); } catch (Exception e) when (e is InvalidOperationException || e is Win32Exception) { }
                if (running) Exit();
                Thread.Sleep(500);
            }
        });

        public static void ExitAfter(int seconds) => Run(() => { Thread.Sleep(seconds * 1000); Exit(); });

        static void Run(ThreadStart work) => new Thread(work) { IsBackground = true, Priority = ThreadPriority.AboveNormal }.Start();
        static void Exit() => TerminateProcess(GetCurrentProcess(), 0);
    }
}
