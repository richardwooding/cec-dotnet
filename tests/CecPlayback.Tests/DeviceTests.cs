using Microsoft.Extensions.Logging;

namespace CecPlayback.Tests;

public class DeviceTests
{
    private static readonly CecState Connected = new(new PhysicalAddress(0x1000), LogicalAddress.Playback1);
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    private static (CecDevice Device, FakeTransport Transport, EventLog Events) NewDevice(CecDeviceOptions? options = null, FakeTransport? transport = null, ILogger? logger = null)
    {
        transport ??= new FakeTransport();
        transport.State = Connected;
        var device = new CecDevice(transport, options, logger);
        var events = new EventLog(device);
        device.HandleState(transport.State);
        events.Drain();
        transport.Take();
        return (device, transport, events);
    }

    // Frames as captured from a Samsung TV (initiator 0, us at 4).
    private static CecMessage Frame(params byte[] bytes) => CecMessage.Decode(bytes);

    [Fact]
    public void Key_press_and_release()
    {
        var (d, _, ev) = NewDevice();
        d.Handle(Frame(0x04, (byte)Opcode.UserControlPressed, 0x01));
        d.Handle(Frame(0x04, (byte)Opcode.UserControlReleased));
        Assert.Equal([new CecKeyEvent(CecKey.Up, true), new CecKeyEvent(CecKey.Up, false)], ev.Drain());
    }

    [Fact]
    public void Release_without_press_is_ignored()
    {
        var (d, _, ev) = NewDevice();
        d.Handle(Frame(0x04, (byte)Opcode.UserControlReleased));
        d.Handle(Frame(0x04, (byte)Opcode.UserControlPressed)); // no operand: ignored
        Assert.Empty(ev.Drain());
    }

    /// <summary>
    /// A Samsung TV sends Return as &lt;Vendor Remote Button Down&gt; 0x91 (seen
    /// on a 2020s Samsung 4K set, with the Go library), and sometimes no Up at all.
    /// </summary>
    [Fact]
    public void Samsung_vendor_remote_buttons_are_keys()
    {
        var (d, _, ev) = NewDevice();
        d.Handle(Frame(0x04, (byte)Opcode.VendorRemoteButtonDown, 0x91));
        d.Handle(Frame(0x04, (byte)Opcode.VendorRemoteButtonUp));
        d.Handle(Frame(0x04, (byte)Opcode.VendorRemoteButtonDown, 0x91));
        d.Handle(Frame(0x04, (byte)Opcode.UserControlPressed, 0x03)); // Left, no Up before it
        Assert.Equal(
            [
                new CecKeyEvent(CecKey.Back, true),
                new CecKeyEvent(CecKey.Back, false),
                new CecKeyEvent(CecKey.Back, true),
                new CecKeyEvent(CecKey.Back, false),
                new CecKeyEvent(CecKey.Left, true),
            ],
            ev.Drain());
    }

    [Fact]
    public void Key_change_without_release_releases_previous()
    {
        var (d, _, ev) = NewDevice();
        d.Handle(Frame(0x04, (byte)Opcode.UserControlPressed, 0x03)); // Left
        d.Handle(Frame(0x04, (byte)Opcode.UserControlPressed, 0x00)); // Select
        d.Handle(Frame(0x04, (byte)Opcode.UserControlReleased));
        Assert.Equal(
            [
                new CecKeyEvent(CecKey.Left, true),
                new CecKeyEvent(CecKey.Left, false),
                new CecKeyEvent(CecKey.Select, true),
                new CecKeyEvent(CecKey.Select, false),
            ],
            ev.Drain());
    }

    [Fact]
    public void Repeated_press_of_the_same_key_is_not_released()
    {
        var (d, _, ev) = NewDevice();
        d.Handle(Frame(0x04, (byte)Opcode.UserControlPressed, 0x01));
        d.Handle(Frame(0x04, (byte)Opcode.UserControlPressed, 0x01));
        Assert.Equal([new CecKeyEvent(CecKey.Up, true), new CecKeyEvent(CecKey.Up, true)], ev.Drain());
    }

    [Fact]
    public void Unknown_key_codes_are_delivered()
    {
        var (d, _, ev) = NewDevice();
        d.Handle(Frame(0x04, (byte)Opcode.UserControlPressed, 0x5b));
        Assert.Equal([new CecKeyEvent((CecKey)0x5b, true)], ev.Drain());
    }

    [Fact]
    public void Replies_to_queries()
    {
        var (d, t, _) = NewDevice(new CecDeviceOptions { OsdName = "Living room" });
        d.Handle(Frame(0x04, (byte)Opcode.GiveOsdName));
        d.Handle(Frame(0x04, (byte)Opcode.GiveDevicePowerStatus));
        d.Handle(Frame(0x04, (byte)Opcode.MenuRequest, 0x02));
        Assert.Equal(
            [
                new CecMessage(LogicalAddress.Playback1, LogicalAddress.Tv, Opcode.SetOsdName, "Living room"u8),
                new CecMessage(LogicalAddress.Playback1, LogicalAddress.Tv, Opcode.ReportPowerStatus, (byte)PowerStatus.On),
                new CecMessage(LogicalAddress.Playback1, LogicalAddress.Tv, Opcode.MenuStatus, (byte)MenuState.Activated),
            ],
            t.Take());
    }

    [Fact]
    public void Replies_go_to_the_initiator()
    {
        var (d, t, _) = NewDevice();
        d.Handle(Frame(0x54, (byte)Opcode.GiveDevicePowerStatus)); // from the audio system
        var sent = Assert.Single(t.Take());
        Assert.Equal(LogicalAddress.AudioSystem, sent.Destination);
    }

    [Fact]
    public void Set_stream_path_makes_us_active_and_another_source_makes_us_inactive()
    {
        var (d, t, ev) = NewDevice();
        d.Handle(Frame(0x0f, (byte)Opcode.SetStreamPath, 0x10, 0x00));
        Assert.True(d.IsActive);
        Assert.Equal([new CecMessage(LogicalAddress.Playback1, LogicalAddress.Broadcast, Opcode.ActiveSource, 0x10, 0x00)], t.Take());
        d.Handle(Frame(0x8f, (byte)Opcode.ActiveSource, 0x20, 0x00));
        Assert.False(d.IsActive);
        Assert.Equal([CecEvent.ActiveSource, CecEvent.InactiveSource], ev.Drain());
    }

    [Fact]
    public void Set_stream_path_to_another_input_is_ignored()
    {
        var (d, t, ev) = NewDevice();
        d.Handle(Frame(0x0f, (byte)Opcode.SetStreamPath, 0x20, 0x00));
        d.Handle(Frame(0x0f, (byte)Opcode.SetStreamPath, 0x10)); // short operand
        Assert.False(d.IsActive);
        Assert.Empty(t.Take());
        Assert.Empty(ev.Drain());
    }

    [Fact]
    public void Our_own_active_source_address_does_not_make_us_inactive()
    {
        var (d, _, ev) = NewDevice();
        d.OneTouchPlay();
        ev.Drain();
        d.Handle(Frame(0x0f, (byte)Opcode.ActiveSource, 0x10, 0x00));
        Assert.True(d.IsActive);
        Assert.Empty(ev.Drain());
    }

    [Fact]
    public void Routing_change_and_information_and_request_active_source()
    {
        var (d, t, ev) = NewDevice();
        d.Handle(Frame(0x0f, (byte)Opcode.RoutingChange, 0x20, 0x00, 0x10, 0x00));
        Assert.True(d.IsActive);
        d.Handle(Frame(0x0f, (byte)Opcode.RoutingChange, 0x10, 0x00, 0x30, 0x00));
        Assert.False(d.IsActive);
        d.Handle(Frame(0x0f, (byte)Opcode.RoutingChange, 0x10, 0x00)); // too short
        d.Handle(Frame(0x0f, (byte)Opcode.RoutingInformation, 0x10, 0x00));
        Assert.True(d.IsActive);
        Assert.Equal([CecEvent.ActiveSource, CecEvent.InactiveSource, CecEvent.ActiveSource], ev.Drain());
        Assert.Empty(t.Take());

        // <Request Active Source> is answered only while active.
        d.Handle(Frame(0x0f, (byte)Opcode.RequestActiveSource));
        Assert.Equal([new CecMessage(LogicalAddress.Playback1, LogicalAddress.Broadcast, Opcode.ActiveSource, 0x10, 0x00)], t.Take());
        d.Handle(Frame(0x0f, (byte)Opcode.RoutingInformation, 0x20, 0x00));
        d.Handle(Frame(0x0f, (byte)Opcode.RequestActiveSource));
        Assert.Empty(t.Take());
    }

    [Theory]
    [InlineData((byte)0x04)] // to us
    [InlineData((byte)0x0f)] // broadcast
    public void Standby_from_the_tv_raises_standby_and_makes_us_inactive(byte header)
    {
        var (d, _, ev) = NewDevice();
        d.OneTouchPlay();
        ev.Drain();
        d.Handle(Frame(header, (byte)Opcode.Standby));
        Assert.False(d.IsActive);
        Assert.Equal([CecEvent.InactiveSource, CecEvent.Standby], ev.Drain());
    }

    [Fact]
    public void Unknown_directed_opcode_is_feature_aborted()
    {
        var (d, t, _) = NewDevice();
        d.Handle(Frame(0x04, 0x33)); // <Clear Analogue Timer>: not supported
        Assert.Equal([new CecMessage(LogicalAddress.Playback1, LogicalAddress.Tv, Opcode.FeatureAbort, 0x33, (byte)AbortReason.Unrecognized)], t.Take());
        d.Handle(Frame(0x0f, 0x33)); // broadcast: never aborted
        d.Handle(Frame(0x08, 0x33)); // to someone else
        Assert.Empty(t.Take());
    }

    [Fact]
    public void Informational_messages_are_not_aborted()
    {
        var (d, t, ev) = NewDevice();
        foreach (var op in new[] { Opcode.FeatureAbort, Opcode.ReportPowerStatus, Opcode.SetOsdName, Opcode.VendorCommand, Opcode.GivePhysicalAddress, Opcode.GetCecVersion, Opcode.ImageViewOn })
        {
            d.Handle(new CecMessage(LogicalAddress.Tv, LogicalAddress.Playback1, op, 0x00));
        }
        d.Handle(CecMessage.Poll(LogicalAddress.Tv, LogicalAddress.Playback1));
        Assert.Empty(t.Take());
        Assert.Empty(ev.Drain());
    }

    [Fact]
    public void One_touch_play_wakes_the_tv_and_announces_us()
    {
        var (d, t, ev) = NewDevice();
        d.OneTouchPlay();
        Assert.Equal(
            [
                new CecMessage(LogicalAddress.Playback1, LogicalAddress.Tv, Opcode.ImageViewOn),
                new CecMessage(LogicalAddress.Playback1, LogicalAddress.Broadcast, Opcode.ActiveSource, 0x10, 0x00),
            ],
            t.Take());
        Assert.Equal([CecEvent.ActiveSource], ev.Drain());
        Assert.True(d.IsActive);
    }

    [Fact]
    public void Standby_tv_sends_standby_and_keeps_us_active()
    {
        var (d, t, ev) = NewDevice();
        d.OneTouchPlay();
        t.Take();
        ev.Drain();
        d.StandbyTv();
        Assert.Equal([new CecMessage(LogicalAddress.Playback1, LogicalAddress.Tv, Opcode.Standby)], t.Take());
        Assert.Empty(ev.Drain());
        Assert.True(d.IsActive);
    }

    [Fact]
    public void Wake_tv_on_connect()
    {
        var t = new FakeTransport();
        var d = new CecDevice(t, new CecDeviceOptions { WakeTv = true });
        var ev = new EventLog(d);
        d.HandleState(CecState.Disconnected);
        Assert.Empty(t.Take());
        d.HandleState(Connected);
        // The audio system and TV vendor queries, then One Touch Play.
        Assert.Equal([Opcode.GiveSystemAudioModeStatus, Opcode.GiveDeviceVendorId, Opcode.ImageViewOn, Opcode.ActiveSource], t.Take().Select(m => m.Opcode!.Value));
        Assert.Equal([CecEvent.Connected, CecEvent.ActiveSource], ev.Drain());
        d.HandleState(Connected); // no transition: nothing
        Assert.Empty(t.Take());
    }

    [Fact]
    public void Connect_and_disconnect_events()
    {
        var t = new FakeTransport();
        var d = new CecDevice(t);
        var ev = new EventLog(d);
        d.HandleState(CecState.Disconnected);
        d.HandleState(new CecState(new PhysicalAddress(0x1000), LogicalAddress.Unregistered)); // claim pending
        d.HandleState(Connected);
        d.HandleState(new CecState(PhysicalAddress.Invalid, LogicalAddress.Playback1));
        d.HandleState(CecState.Disconnected);
        Assert.Equal([CecEvent.Connected, CecEvent.Disconnected], ev.Drain());
        Assert.Equal(CecState.Disconnected, d.State);
    }

    [Fact]
    public void Transmit_and_handler_errors_do_not_stop_the_device()
    {
        var logger = new ListLogger();
        var (d, t, ev) = NewDevice(logger: logger);
        d.EventRaised += (_, _) => throw new InvalidOperationException("handler bug");
        t.TransmitError = new CecException("no ack");
        d.Handle(Frame(0x04, (byte)Opcode.GiveDevicePowerStatus));
        d.Handle(Frame(0x04, (byte)Opcode.UserControlPressed, 0x01));
        Assert.Equal([new CecKeyEvent(CecKey.Up, true)], ev.Drain());
        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Debug && e.Message.Contains("transmit failed", StringComparison.Ordinal));
        Assert.Contains(logger.Warnings, w => w.Contains("event handler failed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RunAsync_processes_until_cancelled()
    {
        var t = new FakeTransport { State = Connected };
        var d = new CecDevice(t);
        var ev = new EventLog(d);
        using var cts = new CancellationTokenSource();
        var run = d.RunAsync(cts.Token);
        Assert.Equal(CecEvent.Connected, ev.Next(Timeout));
        t.Feed(new CecMessageReceived(Frame(0x04, (byte)Opcode.UserControlPressed, 0x09)));
        Assert.Equal(new CecKeyEvent(CecKey.RootMenu, true), ev.Next(Timeout));
        t.Feed(new CecStateChanged(CecState.Disconnected));
        Assert.Equal(CecEvent.Disconnected, ev.Next(Timeout));
        await cts.CancelAsync();
        await run.WaitAsync(Timeout); // completes normally
    }

    [Fact]
    public async Task RunAsync_ends_when_the_transport_is_disposed()
    {
        var t = new FakeTransport { State = Connected };
        var d = new CecDevice(t);
        var run = d.RunAsync();
        t.Dispose();
        await run.WaitAsync(Timeout);
    }

    [Fact]
    public async Task RunAsync_propagates_transport_errors()
    {
        var t = new FakeTransport();
        var d = new CecDevice(t);
        t.Fail(new CecException("device error"));
        var e = await Assert.ThrowsAsync<CecException>(() => d.RunAsync().WaitAsync(Timeout));
        Assert.Equal("device error", e.Message);
    }

    [Fact]
    public async Task RunAsync_twice_at_once_is_refused()
    {
        var t = new FakeTransport();
        var d = new CecDevice(t);
        using var cts = new CancellationTokenSource();
        var run = d.RunAsync(cts.Token);
        await Assert.ThrowsAsync<InvalidOperationException>(() => d.RunAsync());
        await cts.CancelAsync();
        await run.WaitAsync(Timeout);
        // And it can run again afterwards.
        using var cts2 = new CancellationTokenSource();
        var again = d.RunAsync(cts2.Token);
        await cts2.CancelAsync();
        await again.WaitAsync(Timeout);
    }

    [Fact]
    public async Task ReadEventsAsync_yields_events_and_ends_with_RunAsync()
    {
        var t = new FakeTransport { State = CecState.Disconnected };
        var d = new CecDevice(t);
        var log = new EventLog(d);
        var seen = new List<CecEvent>();
        var started = new TaskCompletionSource();
        var reader = Task.Run(async () =>
        {
            await using var e = d.ReadEventsAsync().GetAsyncEnumerator();
            var first = e.MoveNextAsync(); // subscribes
            started.SetResult();
            if (!await first)
            {
                return;
            }
            do
            {
                seen.Add(e.Current);
            }
            while (await e.MoveNextAsync());
        });
        await started.Task.WaitAsync(Timeout);
        await Task.Delay(50); // let the first MoveNextAsync reach its await
        using var cts = new CancellationTokenSource();
        var run = d.RunAsync(cts.Token);
        t.Feed(new CecStateChanged(Connected));
        t.Feed(new CecMessageReceived(Frame(0x04, (byte)Opcode.UserControlPressed, 0x00)));
        t.Feed(new CecMessageReceived(Frame(0x04, (byte)Opcode.UserControlReleased)));
        log.Expect(new CecKeyEvent(CecKey.Select, false), Timeout);
        t.Dispose();
        await run.WaitAsync(Timeout);
        await reader.WaitAsync(Timeout);
        Assert.Equal([CecEvent.Connected, new CecKeyEvent(CecKey.Select, true), new CecKeyEvent(CecKey.Select, false)], seen);
    }

    [Fact]
    public async Task ReadEventsAsync_rethrows_RunAsync_errors()
    {
        var t = new FakeTransport();
        var d = new CecDevice(t);
        var enumerator = d.ReadEventsAsync().GetAsyncEnumerator();
        var next = enumerator.MoveNextAsync().AsTask();
        await Task.Delay(50);
        t.Fail(new CecException("gone"));
        await Assert.ThrowsAsync<CecException>(() => d.RunAsync());
        await Assert.ThrowsAsync<CecException>(() => next.WaitAsync(Timeout));
        await enumerator.DisposeAsync();
    }

    [Fact]
    public async Task ReadEventsAsync_drops_events_for_a_slow_reader_with_a_warning()
    {
        var logger = new ListLogger();
        var (d, _, _) = NewDevice(new CecDeviceOptions { EventBufferCapacity = 2 }, logger: logger);
        await using var e = d.ReadEventsAsync().GetAsyncEnumerator();
        var first = e.MoveNextAsync();
        await Task.Delay(50);
        for (byte k = 0; k < 4; k++)
        {
            d.Handle(Frame(0x04, (byte)Opcode.UserControlPressed, k));
        }
        Assert.True(await first);
        Assert.Equal(new CecKeyEvent(CecKey.Select, true), e.Current);
        Assert.Contains(logger.Warnings, w => w.Contains("event dropped", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ReadEventsAsync_stops_on_cancellation()
    {
        var (d, _, _) = NewDevice();
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var _ in d.ReadEventsAsync(cts.Token))
            {
            }
        });
    }
}
