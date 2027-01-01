using System.Globalization;
using System.Runtime.InteropServices;
using CecPlayback.Interop;

namespace CecPlayback.Tests.Vivid;

/// <summary>
/// Where the vivid nodes are, from the environment. See "Testing against
/// vivid" in the README.
/// </summary>
internal sealed record VividEnv(string Tv, string Playback, VividHotplug? Hotplug)
{
    /// <summary>
    /// The environment, or a skip (a failure with <c>CEC_TEST_REQUIRE</c> set)
    /// if <c>CEC_TEST_TV</c> and <c>CEC_TEST_PLAYBACK</c> are not given.
    /// </summary>
    public static VividEnv Get()
    {
        var tv = Environment.GetEnvironmentVariable("CEC_TEST_TV");
        var playback = Environment.GetEnvironmentVariable("CEC_TEST_PLAYBACK");
        if (string.IsNullOrEmpty(tv) || string.IsNullOrEmpty(playback) || !OperatingSystem.IsLinux())
        {
            Assert.True(
                string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CEC_TEST_REQUIRE")),
                "CEC_TEST_REQUIRE is set but CEC_TEST_TV/CEC_TEST_PLAYBACK are not (or this is not Linux)");
            Assert.Skip("set CEC_TEST_TV and CEC_TEST_PLAYBACK (on Linux) to run the vivid tests");
        }
        VividHotplug? hotplug = null;
        var video = Environment.GetEnvironmentVariable("CEC_TEST_VIDEO");
        var connect = Environment.GetEnvironmentVariable("CEC_TEST_CONNECT");
        if (!string.IsNullOrEmpty(video) && !string.IsNullOrEmpty(connect))
        {
            var ctrl = Environment.GetEnvironmentVariable("CEC_TEST_CTRL") ?? Environment.GetEnvironmentVariable("CEC_TEST_CONTROL");
            hotplug = new VividHotplug(
                video,
                string.IsNullOrEmpty(ctrl) ? VividHotplug.DefaultConnectedToCtrl : (uint)ParseInt(ctrl),
                (int)ParseInt(connect));
        }
        return new VividEnv(tv, playback, hotplug);
    }

    private static long ParseInt(string s) =>
        s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? long.Parse(s.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture)
            : long.Parse(s, CultureInfo.InvariantCulture);
}

/// <summary>vivid's HDMI input "is connected to" control: plugging and unplugging the cable.</summary>
internal sealed record VividHotplug(string Video, uint Ctrl, int Connect)
{
    /// <summary>vivid's <c>hdmi_000_0_is_connected_to</c> control on the first HDMI input.</summary>
    public const uint DefaultConnectedToCtrl = 0x00f0_f071;

    /// <summary>The "None" entry of that menu: nothing connected.</summary>
    public const int DisconnectValue = 1;

    /// <summary><c>VIDIOC_S_CTRL = _IOWR('V', 28, struct v4l2_control)</c>.</summary>
    public static readonly uint VidiocSCtrl = CecAbi.Ioc(CecAbi.IocRead | CecAbi.IocWrite, 'V', 28, 8);

    [StructLayout(LayoutKind.Sequential)]
    private struct V4l2Control
    {
        public uint Id;
        public int Value;
    }

    public void Plug() => Set(Connect);

    public void Unplug() => Set(DisconnectValue);

    public void Set(int value)
    {
        using var fd = new FileDescriptor(Libc.Open(Video, Libc.ORdWr | Libc.ONonBlock | Libc.OCloExec));
        Assert.False(fd.IsInvalid, $"open {Video}: {Libc.StrError(Marshal.GetLastPInvokeError())}");
        var c = new V4l2Control { Id = Ctrl, Value = value };
        var errno = Libc.Ioctl(fd, VidiocSCtrl, ref c);
        Assert.True(errno == 0, $"VIDIOC_S_CTRL 0x{Ctrl:x}={value}: {Libc.StrError(errno)}");
    }

    /// <summary>Plugs the cable back in when disposed, so a failing test does not break the next.</summary>
    public IDisposable Replug() => new Replugger(this);

    private sealed class Replugger(VividHotplug h) : IDisposable
    {
        public void Dispose() => h.Plug();
    }
}

/// <summary>
/// A minimal TV on the vivid HDMI input's adapter, driven with raw ioctls.
/// The fd is blocking, so <c>CEC_ADAP_S_LOG_ADDRS</c> returns once the
/// address is claimed and <c>CEC_TRANSMIT</c> once the frame was acked (or not).
/// </summary>
internal sealed unsafe class VividTv : IDisposable
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    private readonly FileDescriptor _fd;
    private readonly bool _audioSystem;
    private readonly uint _vendorId;

    private VividTv(FileDescriptor fd, bool audioSystem, uint vendorId)
    {
        _fd = fd;
        _audioSystem = audioSystem;
        _vendorId = vendorId;
    }

    /// <summary>Everything received so far, oldest first.</summary>
    public List<CecMessage> Seen { get; } = [];

    // From linux/cec.h; the library itself never claims an audio system.
    private const byte LogAddrTypeAudioSystem = 4;
    private const byte PrimDevtypeAudioSystem = 5;
    private const byte AllDevtypeAudioSystem = 0x08;

    /// <summary>
    /// Opens the TV. With <paramref name="audioSystem"/> the same adapter also
    /// claims logical address 5 (an audio system), so the bus has a soundbar
    /// on it; <see cref="Transmit"/> can then send from either address.
    /// With <paramref name="vendorId"/> the TV claims its address with that
    /// vendor ID: the kernel broadcasts it with &lt;Device Vendor ID&gt; and
    /// answers &lt;Give Device Vendor ID&gt; with it. Disposing the TV then
    /// claims its address again with no vendor ID, so later tests find a
    /// plain TV.
    /// </summary>
    public static VividTv Open(string path, bool audioSystem = false, uint vendorId = CecAbi.VendorIdNone)
    {
        var fd = OpenBlocking(path);
        var tv = new VividTv(fd, audioSystem, vendorId);
        var mode = CecAbi.ModeInitiator | CecAbi.ModeFollower;
        Check(Libc.Ioctl(fd, CecAbi.SMode, ref mode), "TV: set mode");
        tv.Claim(audioSystem, vendorId);
        return tv;
    }

    public static FileDescriptor OpenBlocking(string path)
    {
        var fd = new FileDescriptor(Libc.Open(path, Libc.ORdWr | Libc.OCloExec));
        Assert.False(fd.IsInvalid, $"open {path}: {Libc.StrError(Marshal.GetLastPInvokeError())}");
        return fd;
    }

    public static void Check(int errno, string what) => Assert.True(errno == 0, $"{what}: {Libc.StrError(errno)}");

    /// <summary>
    /// Claims logical address 0 as a TV, keeping it if an earlier run left
    /// it so. Claiming right after dropping an address can find it still
    /// answering polls on vivid, and the kernel then falls back to 14
    /// (Specific): reclaim until it lands on 0.
    /// </summary>
    private void Claim(bool audioSystem, uint vendorId)
    {
        var want = new CecLogAddrs
        {
            CecVersion = CecAbi.CecVersion14,
            NumLogAddrs = (byte)(audioSystem ? 2 : 1),
            VendorId = vendorId,
        };
        ((Span<byte>)want.LogAddr).Fill(CecAbi.LogAddrInvalid);
        "TV"u8.CopyTo(want.OsdName);
        want.PrimaryDeviceType[0] = CecAbi.PrimDevtypeTv;
        want.LogAddrType[0] = CecAbi.LogAddrTypeTv;
        want.AllDeviceTypes[0] = CecAbi.AllDevtypeTv;
        if (audioSystem)
        {
            want.PrimaryDeviceType[1] = PrimDevtypeAudioSystem;
            want.LogAddrType[1] = LogAddrTypeAudioSystem;
            want.AllDeviceTypes[1] = AllDevtypeAudioSystem;
        }
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        for (var claims = 0; ; claims++)
        {
            var cur = default(CecLogAddrs);
            Check(Libc.Ioctl(_fd, CecAbi.AdapGLogAddrs, ref cur), "TV: get addrs");
            if (cur.SameConfigurationAs(want) && cur.Primary == 0 && (!audioSystem || cur.LogAddr[1] == (byte)CecPlayback.LogicalAddress.AudioSystem))
            {
                if (claims > 0)
                {
                    // The claim returns before the kernel's announcements
                    // (<Report Physical Address> from each address, <Device
                    // Vendor ID>) are on the bus. Transmits go out in order,
                    // so a blocking poll of an unused address waits for them:
                    // a device opened next must not mistake them for replies
                    // (from address 5, say) to its own queries.
                    Transmit(CecMessage.Poll(CecPlayback.LogicalAddress.Tv, CecPlayback.LogicalAddress.Specific));
                }
                return;
            }
            Assert.True(DateTime.UtcNow < deadline, $"TV did not get logical address 0{(audioSystem ? " and 5" : "")} (last: {cur.Primary}, {cur.LogAddr[1]})");
            var none = default(CecLogAddrs);
            Check(Libc.Ioctl(_fd, CecAbi.AdapSLogAddrs, ref none), "TV: clear addrs");
            var la = want;
            // Blocking fd: returns when the claim is done.
            Check(Libc.Ioctl(_fd, CecAbi.AdapSLogAddrs, ref la), "TV: claim");
        }
    }

    public PhysicalAddress PhysicalAddress
    {
        get
        {
            ushort p = 0;
            Check(Libc.Ioctl(_fd, CecAbi.AdapGPhysAddr, ref p), "TV: get phys addr");
            return new PhysicalAddress(p);
        }
    }

    public byte? LogicalAddress
    {
        get
        {
            var la = default(CecLogAddrs);
            Check(Libc.Ioctl(_fd, CecAbi.AdapGLogAddrs, ref la), "TV: get log addrs");
            return la.Primary;
        }
    }

    /// <summary>Sends a message and waits for the bus result; true if acked.</summary>
    public bool Transmit(CecMessage message)
    {
        var cm = default(CecMsg);
        cm.Len = (uint)message.Encode(cm.Msg);
        Check(Libc.Ioctl(_fd, CecAbi.Transmit, ref cm), $"TV: transmit {message}");
        return (cm.TxStatus & CecAbi.TxStatusOk) != 0;
    }

    /// <summary>Sends a message from the TV and asserts it was acked.</summary>
    public void Send(Opcode op, LogicalAddress to, params byte[] operands)
    {
        var m = new CecMessage(CecPlayback.LogicalAddress.Tv, to, op, operands);
        Assert.True(Transmit(m), $"TV: {m} was not acked");
    }

    /// <summary>Waits until <paramref name="deadline"/> for one message; null on timeout.</summary>
    public CecMessage? Recv(DateTime deadline)
    {
        while (true)
        {
            var ms = (int)Math.Max(0, Math.Ceiling((deadline - DateTime.UtcNow).TotalMilliseconds));
            var pfd = new PollFd { Fd = _fd.Fd, Events = Libc.PollIn | Libc.PollPri };
            var n = Libc.Poll(&pfd, 1, ms);
            if (n < 0)
            {
                var errno = Marshal.GetLastPInvokeError();
                Assert.True(errno == Libc.EIntr, $"TV: poll: {Libc.StrError(errno)}");
                continue;
            }
            if (n == 0)
            {
                return null;
            }
            if ((pfd.REvents & Libc.PollPri) != 0)
            {
                var ev = default(CecEventRaw);
                _ = Libc.Ioctl(_fd, CecAbi.DqEvent, ref ev);
            }
            if ((pfd.REvents & Libc.PollIn) != 0)
            {
                var cm = default(CecMsg);
                Check(Libc.Ioctl(_fd, CecAbi.Receive, ref cm), "TV: receive");
                if (CecMessage.TryDecode(((ReadOnlySpan<byte>)cm.Msg)[..(int)Math.Min(cm.Len, 16)], out var m))
                {
                    Seen.Add(m);
                    return m;
                }
            }
        }
    }

    /// <summary>Waits for a message matching <paramref name="match"/>, skipping anything else (the kernel sends traffic of its own).</summary>
    public CecMessage Expect(Func<CecMessage, bool> match, string what)
    {
        var deadline = DateTime.UtcNow + Timeout;
        var skipped = new List<CecMessage>();
        while (Recv(deadline) is { } m)
        {
            if (match(m))
            {
                return m;
            }
            skipped.Add(m);
        }
        Assert.Fail($"TV: no {what} within {Timeout}; saw [{string.Join(", ", skipped)}]");
        return null!;
    }

    /// <summary>Waits for <paramref name="op"/> from <paramref name="from"/> to <paramref name="to"/>.</summary>
    public CecMessage Expect(LogicalAddress from, LogicalAddress to, Opcode op) =>
        Expect(m => m.Initiator == from && m.Destination == to && m.Opcode == op, $"{op} {(byte)from:X}->{(byte)to:X}");

    /// <summary>Discards whatever has arrived so far.</summary>
    public void Drain()
    {
        while (Recv(DateTime.UtcNow) is not null)
        {
        }
    }

    public void Dispose()
    {
        try
        {
            if (_vendorId != CecAbi.VendorIdNone)
            {
                Claim(_audioSystem, CecAbi.VendorIdNone);
            }
        }
        finally
        {
            _fd.Dispose();
        }
    }
}

/// <summary>Helpers that drive the playback adapter directly.</summary>
internal static class VividPlayback
{
    private const int Ebusy = 16;

    /// <summary>
    /// Leaves the playback adapter claimed at <paramref name="want"/> with
    /// exactly the configuration <see cref="CecAdapter.Open"/> asks for with
    /// <paramref name="osdName"/>, so an adapter opened that way keeps it and
    /// the test starts from a known address. Claiming afresh right after
    /// dropping an address can land on another one, so reclaim until it lands
    /// on <paramref name="want"/>.
    /// </summary>
    /// <returns>How many claims it took (0 if it was already so).</returns>
    public static int Configure(string path, string osdName, LogicalAddress want = LogicalAddress.Playback1)
    {
        var name = OsdNameRules.Truncate(osdName);
        var config = CecLogAddrs.Playback(System.Text.Encoding.UTF8.GetBytes(name.Length == 0 ? OsdNameRules.Default : name));
        using var fd = VividTv.OpenBlocking(path);
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        for (var claims = 0; ; claims++)
        {
            var cur = default(CecLogAddrs);
            VividTv.Check(Libc.Ioctl(fd, CecAbi.AdapGLogAddrs, ref cur), "playback: get log addrs");
            if (cur.SameConfigurationAs(config) && cur.Primary == (byte)want)
            {
                return claims;
            }
            Assert.True(DateTime.UtcNow < deadline, $"{path}: could not claim logical address {want}");
            var none = default(CecLogAddrs);
            var rc = Libc.Ioctl(fd, CecAbi.AdapSLogAddrs, ref none);
            if (rc == 0)
            {
                var la = config;
                rc = Libc.Ioctl(fd, CecAbi.AdapSLogAddrs, ref la);
            }
            if (rc == Ebusy)
            {
                // The kernel is still claiming, e.g. right after a replug.
                Thread.Sleep(50);
                continue;
            }
            VividTv.Check(rc, "playback: clear and claim log addrs");
        }
    }

    /// <summary>Drops whatever logical addresses the playback adapter has configured.</summary>
    public static void Clear(string path)
    {
        using var fd = VividTv.OpenBlocking(path);
        var none = default(CecLogAddrs);
        VividTv.Check(Libc.Ioctl(fd, CecAbi.AdapSLogAddrs, ref none), "playback: clear log addrs");
    }

    /// <summary>The playback adapter's logical address configuration, read on a fresh fd.</summary>
    public static CecLogAddrs LogAddrs(string path)
    {
        using var fd = VividTv.OpenBlocking(path);
        var cur = default(CecLogAddrs);
        VividTv.Check(Libc.Ioctl(fd, CecAbi.AdapGLogAddrs, ref cur), "playback: get log addrs");
        return cur;
    }

    /// <summary>The playback adapter's current primary logical address, read on a fresh fd.</summary>
    public static byte? Primary(string path)
    {
        using var fd = VividTv.OpenBlocking(path);
        var cur = default(CecLogAddrs);
        VividTv.Check(Libc.Ioctl(fd, CecAbi.AdapGLogAddrs, ref cur), "playback: get log addrs");
        return cur.Primary;
    }
}
