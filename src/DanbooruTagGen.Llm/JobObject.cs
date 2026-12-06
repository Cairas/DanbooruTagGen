using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DanbooruTagGen.Llm;

/// <summary>앱이 켠 서버를 앱과 운명을 같이하게 묶는다. "닫히면 안의 프로세스를 다 끝냄"(KILL_ON_JOB_CLOSE) 작업 개체에 넣어 두면,
/// 앱이 죽거나 강제로 꺼져 핸들이 닫힐 때 Windows가 서버도 끈다 — VRAM 7 GB를 잡은 서버가 남지 않는다.
/// 핸들은 일부러 닫지 않는다(앱이 끝날 때 운영체제가 닫는 것이 곧 신호다).</summary>
internal static class JobObject
{
    private const int JobObjectExtendedLimitInformation = 9;
    private const uint JobObjectLimitKillOnJobClose = 0x2000;

    private static readonly Lazy<IntPtr> Handle = new(Create);

    public static void Assign(Process process)
    {
        if (!AssignProcessToJobObject(Handle.Value, process.Handle))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "서버 프로세스를 작업 개체에 넣지 못했습니다.");
    }

    private static IntPtr Create()
    {
        var job = CreateJobObject(IntPtr.Zero, null);
        if (job == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "작업 개체를 만들지 못했습니다.");
        var info = new ExtendedLimitInformation { BasicLimitInformation = { LimitFlags = JobObjectLimitKillOnJobClose } };
        int size = Marshal.SizeOf<ExtendedLimitInformation>();
        if (!SetInformationJobObject(job, JobObjectExtendedLimitInformation, ref info, (uint)size))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "작업 개체를 설정하지 못했습니다.");
        return job;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicLimitInformation
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize;
        public UIntPtr MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount, ReadTransferCount, WriteTransferCount, OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimitInformation
    {
        public BasicLimitInformation BasicLimitInformation;
        public IoCounters IoInfo;
        public UIntPtr ProcessMemoryLimit;
        public UIntPtr JobMemoryLimit;
        public UIntPtr PeakProcessMemoryUsed;
        public UIntPtr PeakJobMemoryUsed;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateJobObject(IntPtr attributes, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(IntPtr job, int infoClass, ref ExtendedLimitInformation info, uint length);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
}
