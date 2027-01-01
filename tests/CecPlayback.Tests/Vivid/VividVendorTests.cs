namespace CecPlayback.Tests.Vivid;

/// <summary>
/// vivid integration tests for the TV-brand quirks (a port of the Go
/// library's vivid_vendor_linux_test.go). The TV emulator claims its address
/// with a vendor ID, so the kernel on the TV's adapter answers the device's
/// &lt;Give Device Vendor ID&gt; with it. Each test leaves the TV with no
/// vendor ID, and the playback adapter at logical address 4 with none.
/// </summary>
[Collection("vivid")]
[Trait("Category", "Vivid")]
public sealed class VividVendorTests
{
    private const LogicalAddress Me = LogicalAddress.Playback1;
    private const LogicalAddress Tv = LogicalAddress.Tv;
    private const LogicalAddress Bc = LogicalAddress.Broadcast;
    private static readonly TimeSpan Timeout = VividTv.Timeout;
    private static readonly byte[] Caps = [0x10, 0x02, 0xff, 0xff, 0x00, 0x05, 0x05, 0x45, 0x55, 0x5c, 0x58, 0x32];

    /// <summary>Waits until the device has learned the TV's vendor ID.</summary>
    private static void WaitTvVendor(Player p, uint want)
    {
        var deadline = DateTime.UtcNow + Timeout;
        uint? v;
        while ((v = p.Device.TvVendorId) is null)
        {
            Assert.True(DateTime.UtcNow < deadline, $"TV vendor not known within {Timeout}");
            Thread.Sleep(20);
        }
        Assert.Equal(want, v);
    }

    private static Func<CecMessage, bool> IsMsg(LogicalAddress from, LogicalAddress to, Opcode op, byte[]? operands = null) =>
        m => m.Initiator == from && m.Destination == to && m.Opcode == op
            && (operands is null || m.Operands.SequenceEqual(operands));

    [Fact]
    public async Task Learns_the_tv_vendor()
    {
        var (_, tv, p) = VividTests.Setup(vendorId: CecVendor.LG);
        using var _tv = tv;
        await using var _p = p;
        WaitTvVendor(p, CecVendor.LG);
        VividTests.Sync(tv);
    }

    /// <summary>With no vendor ID the TV's kernel feature-aborts the query, and the vendor stays unknown.</summary>
    [Fact]
    public async Task Tv_vendor_stays_unknown_with_a_tv_that_has_none()
    {
        var (_, tv, p) = VividTests.Setup();
        using var _tv = tv;
        await using var _p = p;
        // The query and the TV kernel's Feature Abort are both done by the
        // time a second round trip completes.
        VividTests.Sync(tv);
        VividTests.Sync(tv);
        Assert.Null(p.Device.TvVendorId);
    }

    [Fact]
    public async Task Toshiba_keys()
    {
        var (_, tv, p) = VividTests.Setup(vendorId: CecVendor.Toshiba);
        using var _tv = tv;
        await using var _p = p;
        foreach (var (code, key) in new[] { ((byte)0x10, CecKey.TopMenu), ((byte)0x11, CecKey.DvdMenu) })
        {
            tv.Send(Opcode.VendorCommandWithId, Me, 0x00, 0x00, 0x39, 0x44, code);
            Assert.Equal(new CecKeyEvent(key, true), p.Events.Next(Timeout));
            tv.Send(Opcode.VendorCommandWithId, Me, 0x00, 0x00, 0x39, 0x45);
            Assert.Equal(new CecKeyEvent(key, false), p.Events.Next(Timeout));
        }
    }

    [Fact]
    public async Task Lg_simplink()
    {
        var (_, tv, p) = VividTests.Setup(vendorId: CecVendor.LG);
        using var _tv = tv;
        await using var _p = p;
        WaitTvVendor(p, CecVendor.LG);

        tv.Send(Opcode.VendorCommand, Me, 0x01);
        tv.Expect(IsMsg(Me, Tv, Opcode.VendorCommand, [0x02, 0x05]), "SimpLink init ack");

        tv.Send(Opcode.VendorCommand, Me, 0x04, 0x01);
        tv.Expect(IsMsg(Me, Tv, Opcode.VendorCommand, [0x05, 0x01]), "SimpLink device mode");

        tv.Send(Opcode.VendorCommand, Me, 0x03, 0x00);
        tv.Expect(IsMsg(Me, Bc, Opcode.ActiveSource, [0x10, 0x00]), "Active Source after power on");
        p.Events.Expect(CecEvent.ActiveSource, Timeout);
    }

    [Fact]
    public async Task Panasonic_capabilities()
    {
        var (_, tv, p) = VividTests.Setup(vendorId: CecVendor.Panasonic);
        using var _tv = tv;
        await using var _p = p;
        WaitTvVendor(p, CecVendor.Panasonic);

        tv.Send(Opcode.VendorCommand, Me, 0x10, 0x01, 0x05);
        tv.Expect(IsMsg(Me, Tv, Opcode.VendorCommand, Caps), "Panasonic capabilities");

        tv.Send(Opcode.VendorCommandWithId, Bc, 0x00, 0x80, 0x45, 0x20, 0x00);
        tv.Expect(IsMsg(Me, Tv, Opcode.VendorCommand, Caps), "Panasonic capabilities after power-up");
    }

    /// <summary>With a TV of another brand the same vendor commands get no answer.</summary>
    [Fact]
    public async Task Vendor_commands_are_ignored_for_other_tvs()
    {
        var (_, tv, p) = VividTests.Setup(vendorId: CecVendor.Samsung);
        using var _tv = tv;
        await using var _p = p;
        WaitTvVendor(p, CecVendor.Samsung);

        tv.Send(Opcode.VendorCommand, Me, 0x01);
        tv.Send(Opcode.VendorCommand, Me, 0x10, 0x01, 0x05);
        tv.Send(Opcode.GiveDevicePowerStatus, Me);
        tv.Expect(
            m =>
            {
                Assert.False(
                    m.Initiator == Me && m.Destination == Tv && m.Opcode is Opcode.VendorCommand or Opcode.FeatureAbort,
                    $"answered a vendor command for a Samsung TV: {m}");
                return IsMsg(Me, Tv, Opcode.ReportPowerStatus)(m);
            },
            "Report Power Status (sync)");
    }

    /// <summary>
    /// MatchTvVendor: the playback adapter re-claims its address with the TV's
    /// vendor ID, which the kernel then broadcasts, without the device
    /// reporting a disconnect.
    /// </summary>
    [Fact]
    public async Task Match_tv_vendor_reclaims_with_the_tvs_vendor()
    {
        var env = VividEnv.Get();
        env.Hotplug?.Plug();
        try
        {
            using var tv = VividTv.Open(env.Tv, vendorId: CecVendor.LG);
            VividPlayback.Configure(env.Playback, VividTests.AdapterName);
            tv.Drain();
            await using var p = Player.Start(env, VividTests.AdapterName, new CecDeviceOptions { MatchTvVendor = true });
            p.Events.Expect(CecEvent.Connected, Timeout);

            // The kernel broadcasts <Device Vendor ID> once it has claimed the
            // address again. vivid may hand out the next playback address (8)
            // on a claim made right after 4 was dropped.
            var m = tv.Expect(
                m => m.Initiator != Tv && m.Destination == Bc && m.Opcode == Opcode.DeviceVendorId
                    && m.Operands.SequenceEqual(new byte[] { 0x00, 0xe0, 0x91 }),
                "Device Vendor ID from the playback device");
            var la = VividPlayback.LogAddrs(env.Playback);
            Assert.Equal(CecVendor.LG, la.VendorId);
            Assert.Equal(1, la.NumLogAddrs);
            Assert.Equal((byte)m.Initiator, la.LogAddr[0]);

            // The device carries on at its (possibly new) address.
            var deadline = DateTime.UtcNow + Timeout;
            while (p.Adapter.GetState().Logical != m.Initiator)
            {
                Assert.True(DateTime.UtcNow < deadline, $"adapter state {p.Adapter.GetState()}, want logical {(byte)m.Initiator}");
                Thread.Sleep(20);
            }
            VividTests.Sync(tv, m.Initiator);
            Assert.DoesNotContain(p.Events.Drain(), e => e == CecEvent.Connected || e == CecEvent.Disconnected);
            Assert.Equal(CecVendor.LG, p.Device.TvVendorId);
            Assert.Contains(p.Logger.Entries, e => e.Message.Contains("claimed the TV's vendor ID (LG)", StringComparison.Ordinal));

            // And the LG handshake now reaches it.
            tv.Send(Opcode.VendorCommand, m.Initiator, 0x01);
            tv.Expect(IsMsg(m.Initiator, Tv, Opcode.VendorCommand, [0x02, 0x05]), "SimpLink init ack");
        }
        finally
        {
            // Back to logical address 4 with no vendor ID, after the player
            // has stopped and the TV has dropped its vendor ID.
            VividPlayback.Configure(env.Playback, VividTests.AdapterName);
        }
    }
}
