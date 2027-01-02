using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace RustServerManager.Panel;

/// <summary>
/// Windows Job Object: обмежує ядра і памʼять процесу та його нащадків.
/// Ліміти діють, доки процес живий, навіть якщо панель закрито.
/// </summary>
public sealed class JobObject : IDisposable
{
    const uint LimitAffinity = 0x10, LimitJobMemory = 0x200, KillOnClose = 0x2000;
    const int ExtendedLimitInformation = 9;
    readonly SafeFileHandle _handle;

    /// <param name="killOnClose">Завершити процес, щойно панель закриється або сама впаде.</param>
    public JobObject(ulong affinity, long memoryBytes, bool killOnClose = false)
    {
        _handle = CreateJobObjectW(0, null);
        if (_handle.IsInvalid) throw new Win32Exception();
        var info = new ExtendedLimits
        {
            Basic = { LimitFlags = LimitAffinity | LimitJobMemory | (killOnClose ? KillOnClose : 0), Affinity = (nuint)affinity },
            JobMemoryLimit = (nuint)memoryBytes
        };
        if (!SetInformationJobObject(_handle, ExtendedLimitInformation, ref info, Marshal.SizeOf<ExtendedLimits>()))
        {
            var error = new Win32Exception();
            _handle.Dispose();
            throw error;
        }
    }

    public void Assign(Process p)
    {
        if (!AssignProcessToJobObject(_handle, p.SafeHandle)) throw new Win32Exception();
    }

    /// <summary>Найбільше памʼяті, яку процеси займали одночасно.</summary>
    public long PeakBytes()
    {
        var info = new ExtendedLimits();
        if (!QueryInformationJobObject(_handle, ExtendedLimitInformation, ref info, Marshal.SizeOf<ExtendedLimits>(), 0)) throw new Win32Exception();
        return (long)info.PeakJobMemoryUsed;
    }

    public void Dispose() => _handle.Dispose();

    [StructLayout(LayoutKind.Sequential)]
    struct BasicLimits
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
        public uint LimitFlags;
        public nuint MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass, SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct ExtendedLimits
    {
        public BasicLimits Basic;
        public ulong Io0, Io1, Io2, Io3, Io4, Io5;
        public nuint ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }

    [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern SafeFileHandle CreateJobObjectW(nint attributes, string? name);
    [DllImport("kernel32", SetLastError = true)]
    static extern bool SetInformationJobObject(SafeFileHandle job, int infoClass, ref ExtendedLimits info, int size);
    [DllImport("kernel32", SetLastError = true)]
    static extern bool QueryInformationJobObject(SafeFileHandle job, int infoClass, ref ExtendedLimits info, int size, nint returned);
    [DllImport("kernel32", SetLastError = true)]
    static extern bool AssignProcessToJobObject(SafeFileHandle job, SafeProcessHandle process);
}

/// <summary>Навантаження всього ПК.</summary>
public static class Machine
{
    static long _idle, _total;
    static double _cpu;
    static long _sampledAt;
    static readonly Lock Gate = new();

    public static int CpuCount { get; } = Math.Min(Environment.ProcessorCount, 64);
    public static long TotalRamMb => (long)(Memory().Total >> 20);
    public static long UsedRamMb { get { var m = Memory(); return (long)((m.Total - m.Available) >> 20); } }

    public static double CpuPercent()
    {
        lock (Gate)
        {
            if (Environment.TickCount64 - _sampledAt < 1000) return _cpu;
            if (!GetSystemTimes(out var idle, out var kernel, out var user)) return _cpu;
            long total = kernel + user, dt = total - _total;
            if (_total != 0 && dt > 0) _cpu = Math.Clamp(100.0 * (dt - (idle - _idle)) / dt, 0, 100);
            (_idle, _total, _sampledAt) = (idle, total, Environment.TickCount64);
            return _cpu;
        }
    }

    static MemoryStatus Memory()
    {
        var m = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        if (!GlobalMemoryStatusEx(ref m)) throw new Win32Exception();
        return m;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MemoryStatus
    {
        public uint Length, Load;
        public ulong Total, Available, TotalPage, AvailablePage, TotalVirtual, AvailableVirtual, Extended;
    }

    [DllImport("kernel32", SetLastError = true)] static extern bool GlobalMemoryStatusEx(ref MemoryStatus m);
    [DllImport("kernel32")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
}
