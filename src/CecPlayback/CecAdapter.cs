using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Threading.Channels;
using CecPlayback.Interop;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CecPlayback;

/// <summary>
/// A Linux CEC adapter (<c>/dev/cecN</c>) configured as a playback device,
/// driven through the kernel CEC framework with ioctls.
/// </summary>
/// <remarks>
/// <para>
/// Open one with <see cref="Open"/> and run a <see cref="CecDevice"/> on it.
/// Disposing the adapter closes the device node and promptly ends a pending
/// <see cref="ReceiveAsync"/> (and so <see cref="CecDevice.RunAsync"/>), on
/// any thread: an eventfd wakes the receive thread's <c>poll</c>.
/// </para>
/// <para>
/// The claimed logical address stays configured in the kernel after the
/// adapter is closed, as with other CEC tools; the next adapter opened with
/// the same name keeps it rather than claiming again.
/// </para>
/// </remarks>
[SupportedOSPlatform("linux")]
public sealed partial class CecAdapter : ICecTransport, ICecVendorIdSetter, IAsyncDisposable
{
    private const int ReceiveBufferCapacity = 256;
    private static readonly TimeSpan ReaderJoinTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ClaimBusyTimeout = TimeSpan.FromSeconds(1);
    private const int EBusy = 16;

    private readonly FileDescriptor _fd;
    private readonly FileDescriptor _wake;
    private readonly ILogger _logger;
    private readonly Lock _transmitLock = new();
    private readonly Lock _readerLock = new();
    private readonly Lock _claimLock = new();
    private uint _vendorId = CecAbi.VendorIdNone;
    private readonly Channel<CecReceived> _received = Channel.CreateBounded<CecReceived>(
        new BoundedChannelOptions(ReceiveBufferCapacity) { SingleWriter = true, FullMode = BoundedChannelFullMode.Wait });
    private Thread? _reader;
    private volatile bool _disposed;

    private CecAdapter(string path, FileDescriptor fd, FileDescriptor wake, ILogger logger)
    {
        Path = path;
        _fd = fd;
        _wake = wake;
        _logger = logger;
    }

    /// <summary>
    /// Opens a CEC device node and asks the kernel to claim a playback logical
    /// address with the given OSD name.
    /// </summary>
    /// <param name="path">The device node, e.g. <c>/dev/cec0</c>.</param>
    /// <param name="osdName">
    /// The name the TV shows for this device: at most 14 bytes of UTF-8
    /// (longer names are cut on a character boundary); null or empty means
    /// <c>Linux</c>. The kernel answers the TV's &lt;Give OSD Name&gt; with
    /// it, and a <see cref="CecDevice"/> on this adapter takes it from
    /// <see cref="OsdName"/>, so give the name here only.
    /// </param>
    /// <param name="logger">Where to log; null for none.</param>
    /// <remarks>
    /// Sets initiator and follower mode. The claim completes in the
    /// background and arrives as a <see cref="CecStateChanged"/>. If the
    /// adapter is already configured exactly this way (by an earlier run, say),
    /// that configuration and its claimed address are kept: dropping and
    /// reclaiming the address straight away can land on another one.
    /// </remarks>
    /// <exception cref="PlatformNotSupportedException">Not on Linux (or on a CPU whose ioctl encoding this library does not know).</exception>
    /// <exception cref="FileNotFoundException">No such device node.</exception>
    /// <exception cref="UnauthorizedAccessException">No read/write access to it (on Raspberry Pi OS, join the <c>video</c> group).</exception>
    /// <exception cref="CecException">The node is not a CEC adapter, or the kernel refused the configuration (for example another program holds it exclusively).</exception>
    public static CecAdapter Open(string path = "/dev/cec0", string? osdName = null, ILogger? logger = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ThrowIfUnsupported();
        var fd = OpenNode(path, Libc.ORdWr | Libc.ONonBlock | Libc.OCloExec);
        FileDescriptor? wake = null;
        try
        {
            var mode = CecAbi.ModeInitiator | CecAbi.ModeFollower;
            Check(Libc.Ioctl(fd, CecAbi.SMode, ref mode), "set mode");
            var name = Claim(fd, osdName, CecAbi.VendorIdNone);
            wake = new FileDescriptor(Libc.EventFd(0, Libc.EfdCloExec | Libc.EfdNonBlock));
            if (wake.IsInvalid)
            {
                var errno = Marshal.GetLastPInvokeError();
                wake.SetHandleAsInvalid();
                throw new CecException($"cec: eventfd: {Libc.StrError(errno)}", errno);
            }
            return new CecAdapter(path, fd, wake, logger ?? NullLogger.Instance) { OsdName = name };
        }
        catch
        {
            wake?.Dispose();
            fd.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Reads a CEC device's physical address without opening it as an
    /// adapter: nothing is claimed, nothing is sent on the bus and the mode
    /// is not changed.
    /// </summary>
    /// <param name="path">The device node, e.g. <c>/dev/cec0</c>.</param>
    /// <returns>
    /// The physical address, or <see cref="PhysicalAddress.Invalid"/> (f.f.f.f)
    /// when no TV is connected to that HDMI port. On a board with several
    /// ports (a Raspberry Pi 4 has <c>/dev/cec0</c> and <c>/dev/cec1</c>) this
    /// tells which one the TV is on.
    /// </returns>
    /// <remarks>
    /// Opens the node read-only and non-blocking, issues
    /// <c>CEC_ADAP_G_PHYS_ADDR</c> and closes it again.
    /// </remarks>
    /// <exception cref="PlatformNotSupportedException">Not on Linux (or on a CPU whose ioctl encoding this library does not know).</exception>
    /// <exception cref="FileNotFoundException">No such device node.</exception>
    /// <exception cref="UnauthorizedAccessException">No read access to it (on Raspberry Pi OS, join the <c>video</c> group).</exception>
    /// <exception cref="CecException">The node could not be opened for another reason, or is not a CEC adapter.</exception>
    public static PhysicalAddress ReadPhysicalAddress(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ThrowIfUnsupported();
        using var fd = OpenNode(path, Libc.ORdOnly | Libc.ONonBlock | Libc.OCloExec);
        ushort phys = 0;
        Check(Libc.Ioctl(fd, CecAbi.AdapGPhysAddr, ref phys), "read physical address");
        return new PhysicalAddress(phys);
    }

    private static void ThrowIfUnsupported()
    {
        if (!OperatingSystem.IsLinux())
        {
            throw new PlatformNotSupportedException("CecAdapter needs the Linux kernel CEC framework (/dev/cecN); it is not available on this OS. CecDevice works on any OS with your own ICecTransport.");
        }
        if (RuntimeInformation.ProcessArchitecture is Architecture.Ppc64le)
        {
            throw new PlatformNotSupportedException("CecAdapter does not know the ioctl encoding of this CPU architecture.");
        }
    }

    /// <summary>Opens a device node, mapping errno as <see cref="Open"/> documents.</summary>
    private static FileDescriptor OpenNode(string path, int flags)
    {
        var fd = new FileDescriptor(Libc.Open(path, flags));
        if (fd.IsInvalid)
        {
            var errno = Marshal.GetLastPInvokeError();
            fd.SetHandleAsInvalid();
            throw errno switch
            {
                Libc.ENoEnt => new FileNotFoundException($"cec: open {path}: {Libc.StrError(errno)}", path),
                Libc.EAcces => new UnauthorizedAccessException($"cec: open {path}: {Libc.StrError(errno)}"),
                _ => new CecException($"cec: open {path}: {Libc.StrError(errno)}", errno),
            };
        }
        return fd;
    }

    /// <summary>The device node this adapter was opened from.</summary>
    public string Path { get; }

    /// <summary>
    /// The OSD name claimed (after truncation and defaulting), which the
    /// kernel answers the TV's &lt;Give OSD Name&gt; with.
    /// </summary>
    public string OsdName { get; private init; } = "";

    /// <summary>
    /// Re-claims the adapter's logical address with the given vendor ID, which
    /// the kernel then broadcasts with &lt;Device Vendor ID&gt; and answers
    /// &lt;Give Device Vendor ID&gt; with. A <see cref="CecDevice"/> calls this
    /// for <see cref="CecDeviceOptions.MatchTvVendor"/>.
    /// </summary>
    /// <param name="vendorId">A 24-bit IEEE OUI (see <see cref="CecVendor"/>), or <c>0xFFFFFFFF</c> for none (what <see cref="Open"/> claims with).</param>
    /// <remarks>
    /// Setting the vendor ID the adapter already has does nothing. Otherwise
    /// the address is dropped and the kernel claims it again in the
    /// background; <see cref="CecStateChanged"/> items report the result (on
    /// vivid the claim may land on the next playback address, 8 instead of 4).
    /// The kernel refuses a new configuration while it is still claiming the
    /// last one, e.g. just after the cable is plugged in: that is retried for
    /// up to a second.
    /// </remarks>
    /// <exception cref="PlatformNotSupportedException">Not on Linux.</exception>
    /// <exception cref="CecException">The kernel refused the configuration.</exception>
    public void SetVendorId(uint vendorId)
    {
        ThrowIfUnsupported();
        ObjectDisposedException.ThrowIf(_disposed, this);
        lock (_claimLock)
        {
            if (vendorId == _vendorId)
            {
                return;
            }
            var deadline = DateTime.UtcNow + ClaimBusyTimeout;
            while (true)
            {
                try
                {
                    Claim(_fd, OsdName, vendorId);
                    _vendorId = vendorId;
                    return;
                }
                catch (CecException e) when (e.Errno == EBusy && DateTime.UtcNow < deadline)
                {
                    Thread.Sleep(20);
                }
            }
        }
    }

    private static string Claim(FileDescriptor fd, string? osdName, uint vendorId)
    {
        var name = OsdNameRules.Truncate(osdName);
        if (name.Length == 0)
        {
            // With no name the kernel feature-aborts <Give OSD Name>.
            name = OsdNameRules.Default;
        }
        var want = CecLogAddrs.Playback(Encoding.UTF8.GetBytes(name), vendorId);
        var cur = default(CecLogAddrs);
        Check(Libc.Ioctl(fd, CecAbi.AdapGLogAddrs, ref cur), "get log addrs");
        if (cur.SameConfigurationAs(want))
        {
            // Already set up this way: keep the claimed address rather than
            // dropping it and claiming again.
            return name;
        }
        if (cur.NumLogAddrs > 0)
        {
            var clear = default(CecLogAddrs);
            Check(Libc.Ioctl(fd, CecAbi.AdapSLogAddrs, ref clear), "clear log addrs");
        }
        // Non-blocking fd: the kernel claims the address in the background
        // and reports it with a state-change event.
        Check(Libc.Ioctl(fd, CecAbi.AdapSLogAddrs, ref want), "set log addrs");
        return name;
    }

    private static void Check(int errno, string what)
    {
        if (errno != 0)
        {
            throw new CecException($"cec: {what}: {Libc.StrError(errno)}", errno);
        }
    }

    /// <inheritdoc/>
    public CecState GetState()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var s = CecState.Disconnected;
        ushort phys = 0;
        if (Libc.Ioctl(_fd, CecAbi.AdapGPhysAddr, ref phys) == 0)
        {
            s = s with { Physical = new PhysicalAddress(phys) };
        }
        var la = default(CecLogAddrs);
        if (Libc.Ioctl(_fd, CecAbi.AdapGLogAddrs, ref la) == 0 && la.Primary is { } logical && logical <= 15)
        {
            s = s with { Logical = (LogicalAddress)logical };
        }
        return s;
    }

    /// <summary>Queues a message for the bus. Does not wait for it to be acknowledged.</summary>
    /// <exception cref="CecException">The kernel refused it (for example no address is claimed yet).</exception>
    public void Transmit(CecMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        ObjectDisposedException.ThrowIf(_disposed, this);
        var cm = default(CecMsg);
        cm.Len = (uint)message.Encode(cm.Msg);
        int errno;
        lock (_transmitLock)
        {
            errno = Libc.Ioctl(_fd, CecAbi.Transmit, ref cm);
        }
        Check(errno, $"transmit {message}");
    }

    /// <inheritdoc/>
    /// <remarks>
    /// The first call starts a background thread that waits on the device
    /// with <c>poll</c> and queues what arrives (up to 256 items; beyond that
    /// the kernel's own queue fills and it drops messages).
    /// </remarks>
    /// <exception cref="CecException">The device failed (for example it was unplugged).</exception>
    public async ValueTask<CecReceived> ReceiveAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        StartReader();
        try
        {
            return await _received.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (ChannelClosedException e) when (e.InnerException is not null)
        {
            ExceptionDispatchInfo.Throw(e.InnerException);
            throw;
        }
    }

    private void StartReader()
    {
        if (Volatile.Read(ref _reader) is not null)
        {
            return;
        }
        lock (_readerLock)
        {
            if (_reader is not null || _disposed)
            {
                return;
            }
            var t = new Thread(ReaderLoop) { IsBackground = true, Name = $"CecAdapter {Path}" };
            t.Start();
            Volatile.Write(ref _reader, t);
        }
    }

    private void ReaderLoop()
    {
        var fdRef = false;
        var wakeRef = false;
        try
        {
            // Keep both descriptors open while this thread uses their numbers.
            _fd.DangerousAddRef(ref fdRef);
            _wake.DangerousAddRef(ref wakeRef);
            while (ReadNext() is { } item)
            {
                while (!_received.Writer.TryWrite(item))
                {
                    // Full: wait for the consumer, or for Dispose to complete the channel.
                    if (!_received.Writer.WaitToWriteAsync().AsTask().GetAwaiter().GetResult())
                    {
                        return;
                    }
                }
            }
            _received.Writer.TryComplete(new ObjectDisposedException(nameof(CecAdapter)));
        }
#pragma warning disable CA1031 // Handed to the consumer through the channel.
        catch (Exception e)
#pragma warning restore CA1031
        {
            _received.Writer.TryComplete(_disposed ? new ObjectDisposedException(nameof(CecAdapter)) : e);
        }
        finally
        {
            if (wakeRef)
            {
                _wake.DangerousRelease();
            }
            if (fdRef)
            {
                _fd.DangerousRelease();
            }
        }
    }

    /// <summary>
    /// Waits for and reads the next message or state change. Returns null
    /// when woken by <see cref="Dispose"/>.
    /// </summary>
    private unsafe CecReceived? ReadNext()
    {
        var fds = stackalloc PollFd[2];
        while (true)
        {
            fds[0] = new PollFd { Fd = _fd.Fd, Events = Libc.PollIn | Libc.PollPri };
            fds[1] = new PollFd { Fd = _wake.Fd, Events = Libc.PollIn };
            var n = Libc.Poll(fds, 2, -1);
            if (n < 0)
            {
                var errno = Marshal.GetLastPInvokeError();
                if (errno == Libc.EIntr)
                {
                    continue;
                }
                throw new CecException($"cec: poll: {Libc.StrError(errno)}", errno);
            }
            if (fds[1].REvents != 0 || _disposed)
            {
                return null;
            }
            var (readEvent, readMessage) = ClassifyRevents(fds[0].REvents);
            if (readEvent && DequeueEvent() is { } state)
            {
                return state;
            }
            if (readMessage && ReceiveMessage() is { } message)
            {
                return message;
            }
        }
    }

    /// <summary>
    /// Decides what to do with one poll result for the CEC fd: dequeue an
    /// event (POLLPRI), read a message (POLLIN), or fail. POLLNVAL means the
    /// descriptor was closed under us; POLLERR or POLLHUP with nothing left to
    /// read is a device fault.
    /// </summary>
    internal static (bool Event, bool Message) ClassifyRevents(short revents)
    {
        if ((revents & Libc.PollNval) != 0)
        {
            throw new ObjectDisposedException(nameof(CecAdapter), "cec: receive: the CEC file descriptor is closed.");
        }
        var ev = (revents & Libc.PollPri) != 0;
        var msg = (revents & Libc.PollIn) != 0;
        if (!ev && !msg && (revents & (Libc.PollErr | Libc.PollHup)) != 0)
        {
            throw new CecException("cec: receive: device error");
        }
        return (ev, msg);
    }

    private CecStateChanged? DequeueEvent()
    {
        var ev = default(CecEventRaw);
        var errno = Libc.Ioctl(_fd, CecAbi.DqEvent, ref ev);
        if (errno == Libc.EAgain)
        {
            return null;
        }
        Check(errno, "dequeue event");
        switch (ev.Event)
        {
            case CecAbi.EventStateChange:
                // Read the logical address now; the physical address comes from the event.
                var st = GetState() with { Physical = new PhysicalAddress(ev.StateChangePhysAddr) };
                return new CecStateChanged(st);
            case CecAbi.EventLostMsgs:
                LogLostMessages(_logger);
                return null;
            default:
                return null;
        }
    }

    private CecMessageReceived? ReceiveMessage()
    {
        var cm = default(CecMsg);
        var errno = Libc.Ioctl(_fd, CecAbi.Receive, ref cm);
        if (errno == Libc.EAgain)
        {
            return null;
        }
        Check(errno, "receive");
        return ParseReceived(cm, _logger);
    }

    /// <summary>The message in a <c>struct cec_msg</c> filled by <c>CEC_RECEIVE</c>, or null if it is not one from the bus.</summary>
    internal static CecMessageReceived? ParseReceived(in CecMsg cm, ILogger logger)
    {
        if (cm.IsTransmitResult)
        {
            // The outcome of one of our transmits, not a message from the bus:
            // without this, StandbyTv() would see its own <Standby>.
            if ((cm.TxStatus & CecAbi.TxStatusOk) == 0 && logger.IsEnabled(LogLevel.Debug))
            {
                var len = (int)Math.Min(cm.Len, CecMessage.MaxLength);
                var frame = Convert.ToHexString(((ReadOnlySpan<byte>)cm.Msg)[..len]);
                LogTransmitResultFailed(logger, frame, cm.TxStatus);
            }
            return null;
        }
        if (cm.Len is 0 or > CecMessage.MaxLength)
        {
            return null;
        }
        return CecMessage.TryDecode(((ReadOnlySpan<byte>)cm.Msg)[..(int)cm.Len], out var m) ? new CecMessageReceived(m) : null;
    }

    /// <summary>
    /// Closes the adapter. Safe to call more than once and from any thread; a
    /// pending <see cref="ReceiveAsync"/> ends with an <see cref="ObjectDisposedException"/>.
    /// </summary>
    public void Dispose()
    {
        Thread? reader;
        lock (_readerLock)
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            reader = _reader;
        }
        _received.Writer.TryComplete(new ObjectDisposedException(nameof(CecAdapter)));
        Wake();
        if (reader is not null && reader != Thread.CurrentThread && !reader.Join(ReaderJoinTimeout))
        {
            LogReaderDidNotStop(_logger);
        }
        _wake.Dispose();
        _fd.Dispose();
    }

    /// <inheritdoc cref="Dispose"/>
    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }

    private unsafe void Wake()
    {
        ulong one = 1;
        _ = Libc.Write(_wake, &one, sizeof(ulong));
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "cec: the kernel dropped received messages (the receive queue was full)")]
    private static partial void LogLostMessages(ILogger logger);

    [LoggerMessage(Level = LogLevel.Debug, Message = "cec: transmit failed: {Frame}: tx_status 0x{TxStatus:x2}")]
    private static partial void LogTransmitResultFailed(ILogger logger, string frame, byte txStatus);

    [LoggerMessage(Level = LogLevel.Warning, Message = "cec: the receive thread did not stop within 5 s of Dispose")]
    private static partial void LogReaderDidNotStop(ILogger logger);
}
