using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace CecPlayback.Interop;

/// <summary><c>struct pollfd</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct PollFd
{
    public int Fd;
    public short Events;
    public short REvents;
}

/// <summary>An owned Linux file descriptor, closed with <c>close(2)</c>.</summary>
[SupportedOSPlatform("linux")]
internal sealed class FileDescriptor : SafeHandleMinusOneIsInvalid
{
    public FileDescriptor()
        : base(ownsHandle: true)
    {
    }

    public FileDescriptor(int fd)
        : base(ownsHandle: true) => SetHandle(fd);

    public int Fd => (int)handle;

    protected override bool ReleaseHandle() => Libc.Close((int)handle) == 0;
}

/// <summary>
/// The libc calls the adapter needs. "libc" is mapped by the runtime (and by
/// NativeAOT) to the platform's C library, glibc or musl.
/// </summary>
[SupportedOSPlatform("linux")]
internal static unsafe partial class Libc
{
    private const string Lib = "libc";

    // Flags and values shared by x86, arm, arm64, riscv64, loongarch64 and s390x.
    public const int ORdOnly = 0x0;
    public const int ORdWr = 0x2;
    public const int ONonBlock = 0x800;
    public const int OCloExec = 0x80000;
    public const int EfdNonBlock = ONonBlock;
    public const int EfdCloExec = OCloExec;

    public const short PollIn = 0x1;
    public const short PollPri = 0x2;
    public const short PollErr = 0x8;
    public const short PollHup = 0x10;
    public const short PollNval = 0x20;

    public const int ENoEnt = 2;
    public const int EIntr = 4;
    public const int EBadF = 9;
    public const int EAgain = 11;
    public const int EAcces = 13;

    [LibraryImport(Lib, EntryPoint = "open", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    public static partial int Open(string path, int flags);

    [LibraryImport(Lib, EntryPoint = "close", SetLastError = true)]
    public static partial int Close(int fd);

    // ioctl is variadic in C; on the supported ABIs a pointer argument is
    // passed the same way either way. The request is unsigned long (glibc) or
    // int (musl); nuint covers both in a register.
    [LibraryImport(Lib, EntryPoint = "ioctl", SetLastError = true)]
    public static partial int Ioctl(FileDescriptor fd, nuint request, void* arg);

    [LibraryImport(Lib, EntryPoint = "poll", SetLastError = true)]
    public static partial int Poll(PollFd* fds, nuint nfds, int timeout);

    [LibraryImport(Lib, EntryPoint = "read", SetLastError = true)]
    public static partial nint Read(FileDescriptor fd, void* buf, nuint count);

    [LibraryImport(Lib, EntryPoint = "write", SetLastError = true)]
    public static partial nint Write(FileDescriptor fd, void* buf, nuint count);

    [LibraryImport(Lib, EntryPoint = "eventfd", SetLastError = true)]
    public static partial int EventFd(uint initval, int flags);

    /// <summary>Issues an ioctl whose argument is one <typeparamref name="T"/>; returns 0 or an errno.</summary>
    public static int Ioctl<T>(FileDescriptor fd, uint request, ref T arg)
        where T : unmanaged
    {
        fixed (T* p = &arg)
        {
            return Ioctl(fd, request, p) < 0 ? Marshal.GetLastPInvokeError() : 0;
        }
    }

    /// <summary>The text for an errno value, e.g. "Permission denied".</summary>
    public static string StrError(int errno) => Marshal.GetPInvokeErrorMessage(errno);
}
