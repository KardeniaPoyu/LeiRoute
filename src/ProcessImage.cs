using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace LeiRoute
{
    internal static class ProcessImage
    {
        // A path query does not need to open or enumerate the program's modules.
        // Check start time again on the same handle to reject a recycled PID.
        internal static string LocalPath(Process process)
        {
            IntPtr handle = OpenProcess(0x1000, false, process.Id); // PROCESS_QUERY_LIMITED_INFORMATION
            if (handle == IntPtr.Zero) return null;
            try
            {
                int size = 1024;
                var path = new StringBuilder(size);
                long start, exit, kernel, user;
                if (!QueryFullProcessImageNameW(handle, 0, path, ref size) ||
                    !GetProcessTimes(handle, out start, out exit, out kernel, out user) ||
                    start != process.StartTime.ToFileTimeUtc() || exit != 0) return null;
                string result = path.ToString();
                return result.Length > 3 && result[1] == ':' && result[2] == '\\' ? result : null;
            }
            finally { CloseHandle(handle); }
        }

        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint rights, bool inherit, int pid);
        [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        static extern bool QueryFullProcessImageNameW(IntPtr process, int flags, StringBuilder name, ref int size);
        [DllImport("kernel32.dll")] static extern bool GetProcessTimes(IntPtr process, out long start,
            out long exit, out long kernel, out long user);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    }
}
