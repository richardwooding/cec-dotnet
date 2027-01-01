using Microsoft.Extensions.Logging;

namespace CecPlayback.Tests;

/// <summary>A <see cref="FakeTransport"/> that can set its vendor ID.</summary>
internal sealed class VendorTransport : FakeTransport, ICecVendorIdSetter
{
    private readonly List<uint> _calls = [];

    public Exception? SetError { get; set; }

    public List<uint> Calls
    {
        get
        {
            lock (_calls)
            {
                return [.. _calls];
            }
        }
    }

    public void SetVendorId(uint vendorId)
    {
        lock (_calls)
        {
            _calls.Add(vendorId);
        }
        if (SetError is { } e)
        {
            throw e;
        }
    }
}

/// <summary>The TV-brand quirks: a port of the Go library's vendor_test.go (v0.1.6).</summary>
public class VendorTests
{
    private const LogicalAddress Me = LogicalAddress.Playback1;
    private const LogicalAddress Tv = LogicalAddress.Tv;
    private const LogicalAddress Bc = LogicalAddress.Broadcast;
    private const byte VC = (byte)Opcode.VendorCommand;
    private const byte VCID = (byte)Opcode.VendorCommandWithId;
    private static readonly CecState Connected = new(new PhysicalAddress(0x1000), Me);
    private static readonly byte[] Us = [0x10, 0x00];
    private static readonly byte[] Caps = [0x10, 0x02, 0xff, 0xff, 0x00, 0x05, 0x05, 0x45, 0x55, 0x5c, 0x58, 0x32];

    private static CecMessage Frame(params byte[] bytes) => CecMessage.Decode(bytes);

    /// <summary>The TV's &lt;Device Vendor ID&gt; broadcast for <paramref name="vendor"/>.</summary>
    private static CecMessage VendorFrame(uint vendor) =>
        Frame(0x0f, (byte)Opcode.DeviceVendorId, (byte)(vendor >> 16), (byte)(vendor >> 8), (byte)vendor);

    /// <summary>
    /// A connected device whose TV has reported <paramref name="vendor"/>
    /// (none if 0), with the connect traffic and events drained.
    /// </summary>
    private static (CecDevice Device, T Transport, EventLog Events) NewDevice<T>(T transport, uint vendor = 0, CecDeviceOptions? options = null, ILogger? logger = null)
        where T : FakeTransport
    {
        transport.State = Connected;
        var d = new CecDevice(transport, options, logger);
        var ev = new EventLog(d);
        d.HandleState(transport.State);
        if (vendor != 0)
        {
            d.Handle(VendorFrame(vendor));
        }
        transport.Take();
        ev.Drain();
        return (d, transport, ev);
    }

    private static (CecDevice Device, FakeTransport Transport, EventLog Events) NewDevice(uint vendor = 0, CecDeviceOptions? options = null) =>
        NewDevice(new FakeTransport(), vendor, options);

    private static (CecDevice Device, VendorTransport Transport, EventLog Events) NewMatchDevice(CecDeviceOptions options, ILogger? logger = null) =>
        NewDevice(new VendorTransport(), 0, options, logger);

    private static CecMessage Msg(LogicalAddress from, LogicalAddress to, Opcode op, params byte[] operands) => new(from, to, op, operands);

    [Fact]
    public void Asks_the_tv_for_its_vendor_on_connect()
    {
        var t = new FakeTransport();
        var d = new CecDevice(t);
        d.HandleState(CecState.Disconnected);
        d.HandleState(Connected);
        Assert.Equal(
            [Msg(Me, LogicalAddress.AudioSystem, Opcode.GiveSystemAudioModeStatus), Msg(Me, Tv, Opcode.GiveDeviceVendorId)],
            t.Take());
    }

    [Fact]
    public void Tv_vendor_id()
    {
        var t = new FakeTransport();
        var d = new CecDevice(t);
        d.HandleState(Connected);
        Assert.Null(d.TvVendorId);
        // From another device: not the TV's.
        d.Handle(Frame(0x5f, (byte)Opcode.DeviceVendorId, 0x00, 0xe0, 0x91));
        Assert.Null(d.TvVendorId);
        // Too short.
        d.Handle(Frame(0x0f, (byte)Opcode.DeviceVendorId, 0x00, 0xe0));
        Assert.Null(d.TvVendorId);
        d.Handle(Frame(0x04, (byte)Opcode.DeviceVendorId, 0x00, 0xe0, 0x91)); // the reply to our query
        Assert.Equal(CecVendor.LG, d.TvVendorId);
        Assert.Equal(2, t.Take().Count); // only the connect queries
        // Forgotten on disconnect.
        d.HandleState(CecState.Disconnected);
        Assert.Null(d.TvVendorId);
    }

    [Fact]
    public void Toshiba_vendor_keys()
    {
        // No TV-vendor check: the message names its vendor.
        var (d, t, ev) = NewDevice();
        d.Handle(Frame(0x04, VCID, 0x00, 0x00, 0x39, 0x44, 0x10));
        d.Handle(Frame(0x04, VCID, 0x00, 0x00, 0x39, 0x45));
        d.Handle(Frame(0x04, VCID, 0x00, 0x00, 0x39, 0x44, 0x11));
        d.Handle(Frame(0x04, VCID, 0x00, 0x00, 0x39, 0x45));
        Assert.Equal(
            [
                new CecKeyEvent(CecKey.TopMenu, true),
                new CecKeyEvent(CecKey.TopMenu, false),
                new CecKeyEvent(CecKey.DvdMenu, true),
                new CecKeyEvent(CecKey.DvdMenu, false),
            ],
            ev.Drain());
        // Other keys, wrong lengths and other vendors' IDs are ignored, and
        // vendor commands are never feature-aborted.
        foreach (var f in new byte[][]
        {
            [0x04, VCID, 0x00, 0x00, 0x39, 0x44, 0x01],
            [0x04, VCID, 0x00, 0x00, 0x39, 0x44, 0x10, 0x00],
            [0x04, VCID, 0x00, 0x00, 0x39, 0x44],
            [0x04, VCID, 0x00, 0x00, 0x39],
            [0x04, VCID, 0x00, 0x00, 0xf0, 0x44, 0x10],
            [0x04, VCID, 0x00, 0x80, 0x45, 0x44, 0x10],
        })
        {
            d.Handle(Frame(f));
        }
        Assert.Empty(ev.Drain());
        Assert.Empty(t.Take());
        Assert.Equal("MediaTopMenu", CecKey.TopMenu.GetName());
        Assert.Equal("MediaContextMenu", CecKey.DvdMenu.GetName());
    }

    [Fact]
    public void Philips_repeats()
    {
        var (d, _, ev) = NewDevice(CecVendor.Philips);
        void Press(CecKey k) => d.Handle(Frame(0x04, (byte)Opcode.UserControlPressed, (byte)k));
        void Release() => d.Handle(Frame(0x04, (byte)Opcode.UserControlReleased));

        // Held navigation, digit, colour and Exit keys: a release before each repeat.
        foreach (var k in new[] { CecKey.Up, CecKey.LeftDown, CecKey.Digit5, CecKey.Blue, CecKey.F5, CecKey.Exit })
        {
            Press(k);
            Press(k);
            Release();
            Assert.Equal(
                [new CecKeyEvent(k, true), new CecKeyEvent(k, false), new CecKeyEvent(k, true), new CecKeyEvent(k, false)],
                ev.Drain());
        }
        // Any other key: repeats are dropped (Info "sticks" on a Philips).
        foreach (var k in new[] { CecKey.DisplayInfo, CecKey.Play, CecKey.RootMenu, CecKey.Back })
        {
            Press(k);
            Press(k);
            Press(k);
            Release();
            Assert.Equal([new CecKeyEvent(k, true), new CecKeyEvent(k, false)], ev.Drain());
        }
        // After a release the same key is a new press.
        Press(CecKey.Play);
        Release();
        Press(CecKey.Play);
        Release();
        Assert.Equal(4, ev.Drain().Count);
    }

    /// <summary>Other TVs keep the plain behaviour: a repeated press is another press event.</summary>
    [Theory]
    [InlineData(0u)]
    [InlineData(CecVendor.Samsung)]
    [InlineData(CecVendor.LG)]
    public void Repeats_unchanged_for_other_tvs(uint vendor)
    {
        var (d, _, ev) = NewDevice(vendor);
        d.Handle(Frame(0x04, (byte)Opcode.UserControlPressed, (byte)CecKey.DisplayInfo));
        d.Handle(Frame(0x04, (byte)Opcode.UserControlPressed, (byte)CecKey.DisplayInfo));
        d.Handle(Frame(0x04, (byte)Opcode.UserControlPressed, (byte)CecKey.Up));
        d.Handle(Frame(0x04, (byte)Opcode.UserControlPressed, (byte)CecKey.Up));
        Assert.Equal(
            [
                new CecKeyEvent(CecKey.DisplayInfo, true),
                new CecKeyEvent(CecKey.DisplayInfo, true),
                new CecKeyEvent(CecKey.DisplayInfo, false),
                new CecKeyEvent(CecKey.Up, true),
                new CecKeyEvent(CecKey.Up, true),
            ],
            ev.Drain());
    }

    [Fact]
    public void Lg_simplink()
    {
        var (d, t, ev) = NewDevice(CecVendor.LG);

        d.Handle(Frame(0x04, VC, 0x01));
        Assert.Equal([Msg(Me, Tv, Opcode.VendorCommand, 0x02, 0x05)], t.Take());

        d.Handle(Frame(0x04, VC, 0x04, 0x01));
        Assert.Equal([Msg(Me, Tv, Opcode.VendorCommand, 0x05, 0x01)], t.Take());

        d.Handle(Frame(0x04, VC, 0x0b));
        d.Handle(Frame(0x04, VC, 0xa0));
        Assert.Equal(
            [Msg(Me, Tv, Opcode.ReportPowerStatus, (byte)PowerStatus.On), Msg(Me, Tv, Opcode.ReportPowerStatus, (byte)PowerStatus.On)],
            t.Take());

        Assert.False(d.IsActive);
        d.Handle(Frame(0x04, VC, 0x03, 0x00));
        Assert.Equal([Msg(Me, Bc, Opcode.ActiveSource, Us)], t.Take());
        Assert.True(d.IsActive);
        Assert.Equal([CecEvent.ActiveSource], ev.Drain());

        // Broadcast init, connect and power-status requests have no one to
        // answer for; unknown commands, wrong lengths and other initiators
        // are ignored.
        foreach (var f in new byte[][]
        {
            [0x0f, VC, 0x01],
            [0x0f, VC, 0x04, 0x01],
            [0x0f, VC, 0xa0],
            [0x04, VC, 0x01, 0x00],
            [0x04, VC, 0x04],
            [0x04, VC, 0x42],
            [0x54, VC, 0x01],
        })
        {
            d.Handle(Frame(f));
        }
        Assert.Empty(t.Take());
    }

    [Fact]
    public void Panasonic_capabilities()
    {
        var (d, t, _) = NewDevice(CecVendor.Panasonic);
        var caps = Msg(Me, Tv, Opcode.VendorCommand, Caps);
        var active = Msg(Me, Bc, Opcode.ActiveSource, Us);

        d.Handle(Frame(0x04, VC, 0x10, 0x01, 0x05));
        Assert.Equal([caps], t.Take());

        // Power-up broadcast: capabilities, and Active Source only while active.
        d.Handle(Frame(0x0f, VCID, 0x00, 0x80, 0x45, 0x20, 0x00));
        Assert.Equal([caps], t.Take());

        d.OneTouchPlay();
        t.Take();
        d.Handle(Frame(0x0f, VCID, 0x00, 0x80, 0x45, 0x20, 0x00));
        Assert.Equal([caps, active], t.Take());
        d.Handle(Frame(0x04, VC, 0x10, 0x01, 0x03));
        Assert.Equal([caps, active], t.Take());

        foreach (var f in new byte[][]
        {
            [0x0f, VC, 0x10, 0x01, 0x05],                         // broadcast
            [0x04, VC, 0x10, 0x01],                               // short
            [0x04, VC, 0x10, 0x02, 0x05],                         // not a request
            [0x0f, VCID, 0x00, 0x80, 0x45, 0x20, 0x01],           // powered down
            [0x04, VCID, 0x00, 0x80, 0x45, 0x20, 0x00],           // not broadcast
            [0x5f, VCID, 0x00, 0x80, 0x45, 0x20, 0x00],           // not the TV
            [0x0f, VCID, 0x00, 0xe0, 0x91, 0x20, 0x00],           // LG's ID
            [0x54, VC, 0x10, 0x01, 0x05],                         // not the TV
            [0x04, VCID, 0x00, 0x80, 0x45],                       // nothing after the ID
            [0x04, VCID, 0x00, 0x80],                             // short ID
            [0x0f, VCID, 0x00, 0x80, 0x45, 0x06, 0x05],           // VL_UNKNOWN1: ignored
            [0x04, VC, 0x10, 0x01, 0x05, 0x00],                   // long
            [0x04, VC, 0x01],                                     // LG init
            [0x04, VC, 0x03, 0x00],                               // LG power on
            [0x04, VCID, 0x00, 0x80, 0x45, 0x44, 0x10],           // Toshiba keys, Panasonic ID
            [0x0f, VCID, 0x00, 0x80, 0x45, 0x20],                 // short power change
            [0x04, VCID, 0x00, 0x80, 0x45, 0x20, 0x00, 0x00],     // directed
            [0x0f, VCID, 0x00, 0x80, 0x44, 0x20, 0x00],           // wrong ID
            [0x0f, VCID, 0x00, 0x80, 0x45, 0x21, 0x00],           // not a power change
            [0x04, VC, 0x11, 0x01, 0x05],                         // not a request
            [0x04, VCID],                                         // empty
            [0x0f, VCID, 0x00, 0x80, 0x45, 0x20, 0x00, 0x00],     // long power change: answered
        })
        {
            d.Handle(Frame(f));
        }
        // Only the last one (a power-up with a trailing byte) is answered.
        Assert.Equal([caps, active], t.Take());
    }

    public static TheoryData<uint, bool> OtherTvs => new()
    {
        { 0u, true }, { CecVendor.Samsung, true }, { CecVendor.Panasonic, true }, { CecVendor.Philips, true },
        { 0u, false }, { CecVendor.Samsung, false }, { CecVendor.LG, false }, { CecVendor.Toshiba, false },
    };

    /// <summary>The LG and Panasonic replies need the TV to have reported that vendor.</summary>
    [Theory]
    [MemberData(nameof(OtherTvs))]
    public void Vendor_replies_only_for_that_tv(uint tv, bool lgFrames)
    {
        byte[][] lg =
        [
            [0x04, VC, 0x01],
            [0x04, VC, 0x04, 0x01],
            [0x04, VC, 0x03, 0x00],
            [0x04, VC, 0x0b],
            [0x04, VC, 0xa0],
        ];
        byte[][] panasonic =
        [
            [0x04, VC, 0x10, 0x01, 0x05],
            [0x0f, VCID, 0x00, 0x80, 0x45, 0x20, 0x00],
        ];
        var (d, t, ev) = NewDevice(tv);
        foreach (var f in lgFrames ? lg : panasonic)
        {
            d.Handle(Frame(f));
        }
        Assert.Empty(t.Take());
        Assert.Empty(ev.Drain());
        Assert.False(d.IsActive);
    }

    [Fact]
    public void Match_tv_vendor()
    {
        var (d, vt, ev) = NewMatchDevice(new CecDeviceOptions { MatchTvVendor = true, WakeTv = true });
        d.Handle(VendorFrame(CecVendor.LG));
        Assert.Equal([CecVendor.LG], vt.Calls);
        // The re-claim drops the address and claims it again: no disconnect,
        // no connect, no second One Touch Play, and the vendor is kept.
        d.HandleState(new CecState(new PhysicalAddress(0x1000), LogicalAddress.Unregistered));
        d.HandleState(Connected);
        Assert.Empty(ev.Drain());
        Assert.Empty(vt.Take());
        Assert.Equal(CecVendor.LG, d.TvVendorId);
        // The kernel answers the same vendor again: no second re-claim.
        d.Handle(VendorFrame(CecVendor.LG));
        Assert.Single(vt.Calls);
        // A real unplug during a later re-claim is still reported.
        d.Handle(VendorFrame(CecVendor.Panasonic));
        d.HandleState(CecState.Disconnected);
        Assert.Equal([CecEvent.Disconnected], ev.Drain());
        // After reconnecting to the LG TV again, it is claimed again.
        d.HandleState(Connected);
        d.Handle(VendorFrame(CecVendor.LG));
        Assert.Equal([CecVendor.LG, CecVendor.Panasonic, CecVendor.LG], vt.Calls);
    }

    [Theory]
    [InlineData(CecVendor.LG, true)]
    [InlineData(CecVendor.Panasonic, true)]
    [InlineData(CecVendor.Toshiba, true)]
    [InlineData(CecVendor.Philips, true)]
    [InlineData(CecVendor.Samsung, false)]
    [InlineData(0x080046u, false)] // Sony
    [InlineData(0x123456u, false)]
    public void Match_tv_vendor_only_for_imitated_brands(uint vendor, bool claimed)
    {
        var (d, vt, _) = NewMatchDevice(new CecDeviceOptions { MatchTvVendor = true });
        d.Handle(VendorFrame(vendor));
        Assert.Equal(claimed ? [vendor] : [], vt.Calls);
    }

    [Fact]
    public void Match_tv_vendor_is_off_by_default()
    {
        var (d, vt, _) = NewMatchDevice(new CecDeviceOptions());
        d.Handle(VendorFrame(CecVendor.LG));
        Assert.Empty(vt.Calls);
        Assert.Empty(vt.Take());
    }

    [Fact]
    public void Match_tv_vendor_error()
    {
        var log = new ListLogger();
        var (d, vt, ev) = NewMatchDevice(new CecDeviceOptions { MatchTvVendor = true }, log);
        vt.SetError = new CecException("busy", 16);
        d.Handle(VendorFrame(CecVendor.LG));
        Assert.Contains(log.Warnings, w => w.Contains("could not claim the TV's vendor ID (LG)", StringComparison.Ordinal));
        // Not re-claiming: a lost address is a disconnect as usual.
        d.HandleState(new CecState(new PhysicalAddress(0x1000), LogicalAddress.Unregistered));
        Assert.Equal([CecEvent.Disconnected], ev.Drain());
        // And it tries again next time.
        vt.SetError = null;
        d.HandleState(Connected);
        d.Handle(VendorFrame(CecVendor.LG));
        Assert.Equal(2, vt.Calls.Count);
    }

    /// <summary>A transport without <see cref="ICecVendorIdSetter"/>: the option does nothing (and logs).</summary>
    [Fact]
    public void Match_tv_vendor_without_a_setter()
    {
        var log = new ListLogger();
        var (d, t, ev) = NewDevice(new FakeTransport(), 0, new CecDeviceOptions { MatchTvVendor = true }, log);
        d.Handle(VendorFrame(CecVendor.LG));
        Assert.Contains(log.Warnings, w => w.Contains("ICecVendorIdSetter", StringComparison.Ordinal));
        d.HandleState(new CecState(new PhysicalAddress(0x1000), LogicalAddress.Unregistered));
        Assert.Equal([CecEvent.Disconnected], ev.Drain());
        Assert.Empty(t.Take());
    }

    [Theory]
    [InlineData(CecVendor.LG, "LG")]
    [InlineData(CecVendor.Samsung, "Samsung")]
    [InlineData(CecVendor.Toshiba, "Toshiba")]
    [InlineData(CecVendor.Philips, "Philips")]
    [InlineData(CecVendor.Panasonic, "Panasonic")]
    [InlineData(0x080046u, "0x080046")]
    public void Vendor_names(uint vendor, string name) => Assert.Equal(name, CecVendor.GetName(vendor));

    [Fact]
    public void Vendor_ids_match_the_go_library()
    {
        Assert.Equal(0x0000f0u, CecVendor.Samsung);
        Assert.Equal(0x000039u, CecVendor.Toshiba);
        Assert.Equal(0x00903eu, CecVendor.Philips);
        Assert.Equal(0x00e091u, CecVendor.LG);
        Assert.Equal(0x008045u, CecVendor.Panasonic);
    }
}
