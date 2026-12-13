using System;
using System.Runtime.InteropServices;

namespace Hyperway.World
{
    public static class WindowsMemory
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Counters
        {
            public uint Size,
                PageFaultCount;
            public UIntPtr PeakWorkingSet,
                WorkingSet,
                PeakPagedPool,
                PagedPool;
            public UIntPtr PeakNonPagedPool,
                NonPagedPool,
                Pagefile,
                PeakPagefile;
        }

        [DllImport("kernel32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern IntPtr GetCurrentProcess();

        [DllImport("psapi.dll", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetProcessMemoryInfo(
            IntPtr process,
            ref Counters counters,
            uint size
        );

        public static long WorkingSetBytes()
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            var counters = new Counters { Size = (uint)Marshal.SizeOf<Counters>() };
            return GetProcessMemoryInfo(GetCurrentProcess(), ref counters, counters.Size)
                ? checked((long)counters.WorkingSet.ToUInt64())
                : -1;
#else
            return -1;
#endif
        }
    }
}
