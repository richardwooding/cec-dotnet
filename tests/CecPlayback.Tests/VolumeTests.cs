namespace CecPlayback.Tests;

public class VolumeTests
{
    private const LogicalAddress Me = LogicalAddress.Playback1;
    private static readonly CecState Connected = new(new PhysicalAddress(0x1000), Me);

    private static (CecDevice Device, FakeTransport Transport) NewDevice(CecDeviceOptions? options = null)
    {
        var transport = new FakeTransport { State = Connected };
        var device = new CecDevice(transport, options);
        device.HandleState(transport.State);
        transport.Take();
        return (device, transport);
    }

    private static CecMessage[] KeyFrames(LogicalAddress to, CecKey key) =>
    [
        new(Me, to, Opcode.UserControlPressed, (byte)key),
        new(Me, to, Opcode.UserControlReleased),
    ];

    public static TheoryData<string, CecKey> Methods => new()
    {
        { nameof(CecDevice.VolumeUp), CecKey.VolumeUp },
        { nameof(CecDevice.VolumeDown), CecKey.VolumeDown },
        { nameof(CecDevice.Mute), CecKey.Mute },
    };

    private static void Call(CecDevice d, string method)
    {
        switch (method)
        {
            case nameof(CecDevice.VolumeUp):
                d.VolumeUp();
                break;
            case nameof(CecDevice.VolumeDown):
                d.VolumeDown();
                break;
            case nameof(CecDevice.Mute):
                d.Mute();
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(method));
        }
    }

    [Theory]
    [MemberData(nameof(Methods))]
    public void Sends_pressed_then_released_to_the_tv_without_an_audio_system(string method, CecKey key)
    {
        var (d, t) = NewDevice();
        Assert.False(d.AudioSystemPresent);
        Call(d, method);
        var sent = t.Take();
        Assert.Equal(KeyFrames(LogicalAddress.Tv, key), sent);
        // The exact bytes: header 0x40, opcode, key; then header 0x40, 0x45.
        Assert.Equal(new byte[] { 0x40, 0x44, (byte)key }, sent[0].Encode());
        Assert.Equal(new byte[] { 0x40, 0x45 }, sent[1].Encode());
    }

    [Fact]
    public void Key_codes_are_the_cec_volume_keys()
    {
        Assert.Equal(0x41, (byte)CecKey.VolumeUp);
        Assert.Equal(0x42, (byte)CecKey.VolumeDown);
        Assert.Equal(0x43, (byte)CecKey.Mute);
    }

    [Theory]
    [MemberData(nameof(Methods))]
    public void Sends_to_the_audio_system_once_one_is_seen(string method, CecKey key)
    {
        var (d, t) = NewDevice();
        // A broadcast <Report Physical Address> from an audio system.
        d.Handle(new CecMessage(LogicalAddress.AudioSystem, LogicalAddress.Broadcast, Opcode.ReportPhysicalAddress, 0x20, 0x00, 0x05));
        Assert.True(d.AudioSystemPresent);
        Call(d, method);
        Assert.Equal(KeyFrames(LogicalAddress.AudioSystem, key), t.Take());
    }

    [Fact]
    public void Any_message_from_address_5_marks_the_audio_system_present()
    {
        foreach (var m in new[]
        {
            new CecMessage(LogicalAddress.AudioSystem, Me, Opcode.SystemAudioModeStatus, 0x01),
            new CecMessage(LogicalAddress.AudioSystem, LogicalAddress.Broadcast, Opcode.SetSystemAudioMode, 0x01),
            new CecMessage(LogicalAddress.AudioSystem, LogicalAddress.Broadcast, Opcode.ActiveSource, 0x20, 0x00),
            new CecMessage(LogicalAddress.AudioSystem, Me, Opcode.FeatureAbort, 0x7d, 0x00),
        })
        {
            var (d, _) = NewDevice();
            d.Handle(m);
            Assert.True(d.AudioSystemPresent, m.ToString());
        }
        // Not from the TV.
        var (tvOnly, _) = NewDevice();
        tvOnly.Handle(new CecMessage(LogicalAddress.Tv, LogicalAddress.Broadcast, Opcode.SetSystemAudioMode, 0x01));
        Assert.False(tvOnly.AudioSystemPresent);
    }

    [Fact]
    public void System_audio_messages_to_us_are_not_feature_aborted()
    {
        var (d, t) = NewDevice();
        d.Handle(new CecMessage(LogicalAddress.AudioSystem, Me, Opcode.SystemAudioModeStatus, 0x01));
        d.Handle(new CecMessage(LogicalAddress.AudioSystem, Me, Opcode.SetSystemAudioMode, 0x01));
        Assert.Empty(t.Take());
    }

    [Fact]
    public void Asks_the_audio_system_for_its_status_each_time_it_connects()
    {
        var t = new FakeTransport();
        var d = new CecDevice(t);
        d.HandleState(CecState.Disconnected);
        d.HandleState(new CecState(new PhysicalAddress(0x1000), LogicalAddress.Unregistered)); // claim pending
        Assert.Empty(t.Take());
        var query = new CecMessage(Me, LogicalAddress.AudioSystem, Opcode.GiveSystemAudioModeStatus);
        var vendorQuery = new CecMessage(Me, LogicalAddress.Tv, Opcode.GiveDeviceVendorId); // see VendorTests
        d.HandleState(Connected);
        Assert.Equal([query, vendorQuery], t.Take());
        Assert.Equal(new byte[] { 0x45, 0x7d }, query.Encode());
        d.HandleState(Connected); // no transition: not again
        Assert.Empty(t.Take());
        d.HandleState(CecState.Disconnected);
        d.HandleState(Connected);
        Assert.Equal([query, vendorQuery], t.Take());
    }

    [Fact]
    public void Disconnecting_clears_the_audio_system()
    {
        var (d, t) = NewDevice();
        d.Handle(new CecMessage(LogicalAddress.AudioSystem, Me, Opcode.SystemAudioModeStatus, 0x01));
        Assert.True(d.AudioSystemPresent);
        d.HandleState(new CecState(PhysicalAddress.Invalid, Me));
        Assert.False(d.AudioSystemPresent);
        d.HandleState(Connected);
        t.Take();
        d.VolumeUp();
        Assert.Equal(KeyFrames(LogicalAddress.Tv, CecKey.VolumeUp), t.Take());
    }

    [Fact]
    public void Tv_override_ignores_the_audio_system()
    {
        var (d, t) = NewDevice(new CecDeviceOptions { VolumeTarget = VolumeTarget.Tv });
        d.Handle(new CecMessage(LogicalAddress.AudioSystem, Me, Opcode.SystemAudioModeStatus, 0x01));
        Assert.True(d.AudioSystemPresent);
        d.Mute();
        Assert.Equal(KeyFrames(LogicalAddress.Tv, CecKey.Mute), t.Take());
    }

    [Fact]
    public void Audio_system_override_sends_there_without_seeing_one()
    {
        var (d, t) = NewDevice(new CecDeviceOptions { VolumeTarget = VolumeTarget.AudioSystem });
        Assert.False(d.AudioSystemPresent);
        d.VolumeDown();
        Assert.Equal(KeyFrames(LogicalAddress.AudioSystem, CecKey.VolumeDown), t.Take());
    }

    [Fact]
    public void Default_target_is_auto()
    {
        Assert.Equal(VolumeTarget.Auto, new CecDeviceOptions().VolumeTarget);
    }

    /// <summary>Like OneTouchPlay and StandbyTv: sent whatever the state, from the current logical address.</summary>
    [Fact]
    public void Disconnected_device_sends_like_the_other_send_methods()
    {
        var t = new FakeTransport();
        var d = new CecDevice(t);
        d.VolumeUp();
        d.StandbyTv();
        Assert.Equal(
            [
                new CecMessage(LogicalAddress.Unregistered, LogicalAddress.Tv, Opcode.UserControlPressed, (byte)CecKey.VolumeUp),
                new CecMessage(LogicalAddress.Unregistered, LogicalAddress.Tv, Opcode.UserControlReleased),
                new CecMessage(LogicalAddress.Unregistered, LogicalAddress.Tv, Opcode.Standby),
            ],
            t.Take());
    }

    [Fact]
    public void Transmit_errors_are_logged_not_thrown()
    {
        var logger = new ListLogger();
        var t = new FakeTransport { State = Connected, TransmitError = new CecException("no ack") };
        var d = new CecDevice(t, null, logger);
        d.VolumeUp();
        d.VolumeDown();
        d.Mute();
        Assert.Contains(logger.Entries, e => e.Message.Contains("transmit failed", StringComparison.Ordinal));
    }

    [Fact]
    public void Received_volume_keys_are_still_key_events()
    {
        var (d, _) = NewDevice();
        var ev = new EventLog(d);
        d.Handle(new CecMessage(LogicalAddress.Tv, Me, Opcode.UserControlPressed, (byte)CecKey.VolumeUp));
        d.Handle(new CecMessage(LogicalAddress.Tv, Me, Opcode.UserControlReleased));
        Assert.Equal([new CecKeyEvent(CecKey.VolumeUp, true), new CecKeyEvent(CecKey.VolumeUp, false)], ev.Drain());
    }
}
