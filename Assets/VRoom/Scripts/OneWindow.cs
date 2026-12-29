using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using UnityEngine;

namespace VRoom
{
    /// <summary>
    /// One VRoom at a time in Windows. Two copies write to one save file and do not let the installer replace the program, so a
    /// second start only brings the open window to the front. (Unity's own "Force Single Instance" shows a "Fatal error" window.)
    /// </summary>
    static class OneWindow
    {
        static Mutex _mark;   // exists while this copy is open

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSplashScreen)]
        static void Check()
        {
            if (Application.platform != RuntimePlatform.WindowsPlayer) return;
            try
            {
                _mark = new Mutex(false, "Local\\ITKamianets.VRoom.Open", out bool first);
                if (first)
                {
                    Application.quitting += () => { _mark?.Dispose(); _mark = null; };   // closing takes a few seconds: a new start in that time is not turned away
                    return;
                }
            }
            catch (Exception)
            {
                return;   // cannot tell: better a second window than none
            }

            if (ShowOther()) Process.GetCurrentProcess().Kill();   // nothing has been loaded yet
        }

        static bool ShowOther()
        {
            int me = Process.GetCurrentProcess().Id;
            for (var window = IntPtr.Zero; (window = FindWindowEx(IntPtr.Zero, window, "UnityWndClass", Application.productName)) != IntPtr.Zero;)
            {
                GetWindowThreadProcessId(window, out int owner);
                if (owner == me) continue;
                const int Restore = 9;
                if (IsIconic(window)) ShowWindow(window, Restore);
                SetForegroundWindow(window);
                return true;
            }

            return false;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string title);
        [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr window, out int process);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int command);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    }
}
