using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;

namespace FrameDropChecker
{
    /// <summary>
    /// 배그가 켜지면 이 프로그램을 즉시 끝낸다. 화면 스레드와 따로 돌기 때문에
    /// 오류 창이나 확인 상자가 떠 있거나 다른 작업이 멈춰 있어도 동작한다. 켜 둔 Windows 기록은 그대로 이어진다.
    /// 사용자가 위험을 알고 기본 모드를 고른 동안에만 끝내지 않는다.
    /// </summary>
    static class GameWatch
    {
        [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")] static extern bool TerminateProcess(IntPtr process, uint code);

        static volatile bool stay, running, playing;
        /// <summary>기본 모드로 기록하는 동안 true.</summary>
        public static bool Stay { get => stay; set => stay = value; }
        /// <summary>배그나 배그의 보안 프로그램이 켜져 있다.</summary>
        public static bool Running => running;
        /// <summary>실행기가 아니라 게임 자체가 켜져 있다.</summary>
        public static bool Playing => playing;

        public static void ExitWhenGameStarts() => Run(() =>
        {
            while (true)
            {
                try { running = SystemReader.IsGameRunning(out bool game); playing = game; } catch (Exception e) when (e is InvalidOperationException || e is Win32Exception) { }
                if (running && !stay) Exit();
                Thread.Sleep(500);
            }
        });

        public static void ExitAfter(int seconds) => Run(() => { Thread.Sleep(seconds * 1000); Exit(); });

        static void Run(ThreadStart work) => new Thread(work) { IsBackground = true, Priority = ThreadPriority.AboveNormal }.Start();
        static void Exit() => TerminateProcess(GetCurrentProcess(), 0);
    }
}
