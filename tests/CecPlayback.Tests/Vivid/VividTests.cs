using System.Diagnostics;
using CecPlayback.Interop;
using Microsoft.Extensions.Logging;

namespace CecPlayback.Tests.Vivid;

[CollectionDefinition("vivid", DisableParallelization = true)]
public sealed class VividBus;

/// <summary>A <see cref="CecDevice"/> on the playback adapter, running.</summary>
internal sealed class Player : IAsyncDisposable
{
    private readonly CancellationTokenSource _cts = new();

    private Player(CecAdapter adapter, CecDevice device, EventLog events, ListLogger logger)
    {
        Adapter = adapter;
        Device = device;
        Events = events;
        Logger = logger;
    }

    public CecAdapter Adapter { get; }

    public CecDevice Device { get; }

    public EventLog Events { get; }

    public ListLogger Logger { get; }

    public Task Run { get; private set; } = Task.CompletedTask;

    /// <summary>Opens the playback adapter as <paramref name="name"/> and starts RunAsync (without waiting for the connection).</summary>
    public static Player Start(VividEnv env, string name, CecDeviceOptions? options = null)
    {
        var logger = new ListLogger();
        var adapter = CecAdapter.Open(env.Playback, name, logger);
        var device = new CecDevice(adapter, options, logger);
        var p = new Player(adapter, device, new EventLog(device), logger);
        p.Run = device.RunAsync(p._cts.Token);
        return p;
    }

    /// <summary>Stops RunAsync, checks it ended cleanly, and closes the adapter.</summary>
    public async ValueTask DisposeAsync()
    {
        await _cts.CancelAsync();
        try
        {
            await Run.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            await Adapter.DisposeAsync();
            _cts.Dispose();
        }
    }
}

/// <summary>
/// Integration tests against the kernel's vivid virtual CEC adapters:
/// vivid's HDMI input (the TV, played by <see cref="VividTv"/>) is wired to
/// its HDMI output (the playback device under test, a real
/// <see cref="CecAdapter"/>). Skipped unless CEC_TEST_TV and
/// CEC_TEST_PLAYBACK are set; the hotplug tests also need CEC_TEST_VIDEO and
/// CEC_TEST_CONNECT.
/// </summary>
/// <remarks>
/// The kernel CEC core on both adapters answers some messages itself and
/// announces itself when it claims an address, so the TV sees traffic the
/// tests did not ask for: the helpers wait for the frame they expect and skip
/// the rest.
/// </remarks>
[Collection("vivid")]
[Trait("Category", "Vivid")]
public sealed class VividTests
{
    private const LogicalAddress Me = LogicalAddress.Playback1;
    private const LogicalAddress Tv = LogicalAddress.Tv;
    private const LogicalAddress Bc = LogicalAddress.Broadcast;
    internal const string AdapterName = "vivid adapter";
    private const string OptionsName = "vivid options";
    private static readonly PhysicalAddress OurPhys = new(0x1000);
    private static readonly TimeSpan Timeout = VividTv.Timeout;

    /// <summary>
    /// Brings up the TV and a connected player whose adapter is opened as
    /// <paramref name="adapterName"/>, and clears out the claim traffic. The
    /// adapter is first left configured as <paramref name="claimedAs"/>
    /// (default <paramref name="adapterName"/>) at logical address 4.
    /// </summary>
    internal static (VividEnv Env, VividTv Tv, Player Player) Setup(string adapterName = AdapterName, CecDeviceOptions? options = null, string? claimedAs = null, bool audioSystem = false, uint vendorId = CecAbi.VendorIdNone)
    {
        var env = VividEnv.Get();
        env.Hotplug?.Plug(); // a failed hotplug test could have left it unplugged
        var tv = VividTv.Open(env.Tv, audioSystem, vendorId);
        try
        {
            VividPlayback.Configure(env.Playback, claimedAs ?? adapterName);
            var p = Player.Start(env, adapterName, options);
            p.Events.Expect(CecEvent.Connected, Timeout);
            tv.Drain();
            return (env, tv, p);
        }
        catch
        {
            tv.Dispose();
            throw;
        }
    }

    /// <summary>Waits until the device has handled everything sent before now: it answers a fresh query only after earlier traffic.</summary>
    internal static void Sync(VividTv tv, LogicalAddress at = Me)
    {
        tv.Drain();
        tv.Send(Opcode.GiveDevicePowerStatus, at);
        tv.Expect(at, Tv, Opcode.ReportPowerStatus);
    }

    /// <summary>Asks for the OSD name; returns every &lt;Set OSD Name&gt; before the answer to a following power status query (so a duplicate would show).</summary>
    private static List<string> AskOsdNames(VividTv tv)
    {
        tv.Send(Opcode.GiveOsdName, Me);
        tv.Send(Opcode.GiveDevicePowerStatus, Me);
        var names = new List<string>();
        var deadline = DateTime.UtcNow + Timeout;
        while (true)
        {
            var m = tv.Recv(deadline) ?? throw new TimeoutException("no <Report Power Status>");
            if (m.Initiator != Me)
            {
                continue;
            }
            if (m.Opcode == Opcode.SetOsdName)
            {
                names.Add(System.Text.Encoding.UTF8.GetString(m.Operands));
            }
            else if (m.Opcode == Opcode.ReportPowerStatus)
            {
                return names;
            }
        }
    }

    [Fact]
    public async Task Claims_a_playback_address_and_reports_connected()
    {
        var (_, tv, p) = Setup();
        using var _tv = tv;
        await using var _p = p;
        var want = new CecState(OurPhys, Me);
        Assert.Equal(want, p.Adapter.GetState());
        Assert.Equal(want, p.Device.State);
        Assert.Equal((byte)0, tv.LogicalAddress);
        Assert.Equal(new PhysicalAddress(0), tv.PhysicalAddress);
        // Answered by the kernel CEC core: 1.0.0.0, device type playback.
        tv.Send(Opcode.GivePhysicalAddress, Me);
        var m = tv.Expect(Me, Bc, Opcode.ReportPhysicalAddress);
        Assert.Equal(new byte[] { 0x10, 0x00, 0x04 }, m.Operands.ToArray());
    }

    /// <summary>
    /// ReadPhysicalAddress on both nodes: the TV is 0.0.0.0 and the playback
    /// node 1.0.0.0, read without claiming (its configuration is left empty).
    /// </summary>
    [Fact]
    public void ReadPhysicalAddress_reads_without_claiming()
    {
        var env = VividEnv.Get();
        env.Hotplug?.Plug();
        using var tv = VividTv.Open(env.Tv);
        VividPlayback.Clear(env.Playback);
        try
        {
            Assert.Equal(new PhysicalAddress(0), CecAdapter.ReadPhysicalAddress(env.Tv));
            Assert.Equal(OurPhys, CecAdapter.ReadPhysicalAddress(env.Playback));
            var after = VividPlayback.LogAddrs(env.Playback);
            Assert.Equal(0, after.NumLogAddrs);
            Assert.Equal(0, after.LogAddrMask);
        }
        finally
        {
            VividPlayback.Configure(env.Playback, AdapterName);
        }
    }

    /// <summary>With the cable out, the playback node reads f.f.f.f.</summary>
    [Fact]
    public void ReadPhysicalAddress_is_invalid_while_unplugged()
    {
        var env = VividEnv.Get();
        if (env.Hotplug is not { } h)
        {
            Assert.Skip("set CEC_TEST_VIDEO and CEC_TEST_CONNECT to run");
            return;
        }
        h.Plug();
        using (h.Replug())
        {
            h.Unplug();
            var deadline = DateTime.UtcNow + Timeout;
            var pa = CecAdapter.ReadPhysicalAddress(env.Playback);
            while (!pa.IsInvalid && DateTime.UtcNow < deadline)
            {
                Thread.Sleep(50);
                pa = CecAdapter.ReadPhysicalAddress(env.Playback);
            }
            Assert.Equal(PhysicalAddress.Invalid, pa);
        }
        // Plugging back in takes effect asynchronously: wait for the address
        // to return, so the next test does not find the kernel mid-claim.
        var back = DateTime.UtcNow + Timeout;
        while (CecAdapter.ReadPhysicalAddress(env.Playback).IsInvalid)
        {
            Assert.True(DateTime.UtcNow < back, "the playback node did not get its address back");
            Thread.Sleep(20);
        }
    }

    [Fact]
    public async Task Reopening_with_the_same_name_keeps_the_address()
    {
        var (env, tv, p) = Setup();
        using var _tv = tv;
        await p.DisposeAsync();
        tv.Drain();
        // The identical configuration is kept: no new claim (which would
        // announce itself with <Report Physical Address>), same address.
        await using var again = Player.Start(env, AdapterName);
        again.Events.Expect(CecEvent.Connected, Timeout);
        Assert.Equal(new CecState(OurPhys, Me), again.Device.State);
        Assert.Null(tv.Recv(DateTime.UtcNow + TimeSpan.FromMilliseconds(500)));
    }

    [Fact]
    public async Task A_new_name_claims_afresh()
    {
        var env = VividEnv.Get();
        env.Hotplug?.Plug();
        using var tv = VividTv.Open(env.Tv);
        VividPlayback.Configure(env.Playback, AdapterName);
        tv.Drain();
        const string Name = "renamed éééé"; // 16 bytes of UTF-8, cut to 14 on a character boundary
        await using var p = Player.Start(env, Name);
        p.Events.Expect(CecEvent.Connected, Timeout);
        var la = p.Device.State.Logical;
        Assert.Contains(la, new[] { LogicalAddress.Playback1, LogicalAddress.Playback2, LogicalAddress.Playback3 });
        Assert.Equal(OurPhys, p.Device.State.Physical);
        tv.Expect(m => m.Initiator == la && m.Opcode == Opcode.ReportPhysicalAddress, "Report Physical Address");
        tv.Send(Opcode.GiveOsdName, la);
        var reply = tv.Expect(m => m.Initiator == la && m.Opcode == Opcode.SetOsdName, "Set OSD Name");
        Assert.Equal("renamed ééé", System.Text.Encoding.UTF8.GetString(reply.Operands));
        Assert.Equal("renamed ééé", p.Adapter.OsdName);
        Assert.Equal("renamed ééé", p.Device.OsdName);
    }

    [Fact]
    public async Task Answers_power_and_menu_status_queries()
    {
        var (_, tv, p) = Setup();
        using var _tv = tv;
        await using var _p = p;
        tv.Send(Opcode.GiveDevicePowerStatus, Me);
        Assert.Equal(new byte[] { (byte)PowerStatus.On }, tv.Expect(Me, Tv, Opcode.ReportPowerStatus).Operands.ToArray());
        tv.Send(Opcode.MenuRequest, Me, 0x02); // query
        Assert.Equal(new byte[] { (byte)MenuState.Activated }, tv.Expect(Me, Tv, Opcode.MenuStatus).Operands.ToArray());
    }

    /// <summary>
    /// In follower mode the kernel answers &lt;Give OSD Name&gt; itself, with
    /// the name given at claim time, and doesn't pass the query on: exactly
    /// one reply, carrying the adapter's name, which the device also reports.
    /// </summary>
    [Fact]
    public async Task Osd_name_comes_from_the_adapter()
    {
        var (_, tv, p) = Setup();
        using var _tv = tv;
        await using var _p = p;
        Assert.Equal(AdapterName, p.Adapter.OsdName);
        Assert.Equal(AdapterName, p.Device.OsdName);
        Assert.Equal([AdapterName], AskOsdNames(tv));
        Assert.Empty(p.Logger.Warnings);
    }

    [Fact]
    public async Task A_different_option_name_is_overridden_with_a_warning()
    {
        var (_, tv, p) = Setup(options: new CecDeviceOptions { OsdName = OptionsName });
        using var _tv = tv;
        await using var _p = p;
        Assert.Contains(p.Logger.Warnings, w =>
            w.Contains("the TV sees the adapter's", StringComparison.Ordinal)
            && w.Contains(AdapterName, StringComparison.Ordinal)
            && w.Contains(OptionsName, StringComparison.Ordinal));
        Assert.Equal(AdapterName, p.Device.OsdName);
        Assert.Equal([AdapterName], AskOsdNames(tv));
    }

    /// <summary>With no name the adapter claims "Linux": with an empty name the kernel would feature-abort &lt;Give OSD Name&gt;.</summary>
    [Fact]
    public async Task An_empty_name_claims_the_default()
    {
        var (_, tv, p) = Setup(adapterName: "", claimedAs: "Linux");
        using var _tv = tv;
        await using var _p = p;
        Assert.Equal("Linux", p.Adapter.OsdName);
        Assert.Equal("Linux", p.Device.OsdName);
        Assert.Equal(["Linux"], AskOsdNames(tv));
    }

    [Fact]
    public async Task Remote_keys()
    {
        var (_, tv, p) = Setup();
        using var _tv = tv;
        await using var _p = p;
        tv.Send(Opcode.UserControlPressed, Me, (byte)CecKey.Up);
        Assert.Equal(new CecKeyEvent(CecKey.Up, true), p.Events.Next(Timeout));
        tv.Send(Opcode.UserControlReleased, Me);
        Assert.Equal(new CecKeyEvent(CecKey.Up, false), p.Events.Next(Timeout));
        // A different key without a release releases the first.
        tv.Send(Opcode.UserControlPressed, Me, (byte)CecKey.Select);
        tv.Send(Opcode.UserControlPressed, Me, (byte)CecKey.Down);
        tv.Send(Opcode.UserControlReleased, Me);
        Assert.Equal(new CecKeyEvent(CecKey.Select, true), p.Events.Next(Timeout));
        Assert.Equal(new CecKeyEvent(CecKey.Select, false), p.Events.Next(Timeout));
        Assert.Equal(new CecKeyEvent(CecKey.Down, true), p.Events.Next(Timeout));
        Assert.Equal(new CecKeyEvent(CecKey.Down, false), p.Events.Next(Timeout));
        // A code without a name arrives as its value.
        tv.Send(Opcode.UserControlPressed, Me, 0x5b);
        Assert.Equal(new CecKeyEvent((CecKey)0x5b, true), p.Events.Next(Timeout));
    }

    [Fact]
    public async Task Active_source_and_routing()
    {
        var (_, tv, p) = Setup();
        using var _tv = tv;
        await using var _p = p;

        // The TV selects our input.
        tv.Send(Opcode.SetStreamPath, Bc, 0x10, 0x00);
        Assert.Equal(CecEvent.ActiveSource, p.Events.Next(Timeout));
        Assert.Equal(new byte[] { 0x10, 0x00 }, tv.Expect(Me, Bc, Opcode.ActiveSource).Operands.ToArray());
        Assert.True(p.Device.IsActive);

        // Another source (sent by the TV on its behalf) takes over.
        tv.Send(Opcode.ActiveSource, Bc, 0x20, 0x00);
        Assert.Equal(CecEvent.InactiveSource, p.Events.Next(Timeout));
        Assert.False(p.Device.IsActive);

        // A switch routes to us, then away again.
        tv.Send(Opcode.RoutingChange, Bc, 0x20, 0x00, 0x10, 0x00);
        Assert.Equal(CecEvent.ActiveSource, p.Events.Next(Timeout));
        tv.Send(Opcode.RoutingChange, Bc, 0x10, 0x00, 0x30, 0x00);
        Assert.Equal(CecEvent.InactiveSource, p.Events.Next(Timeout));
        tv.Send(Opcode.RoutingInformation, Bc, 0x10, 0x00);
        Assert.Equal(CecEvent.ActiveSource, p.Events.Next(Timeout));

        // <Request Active Source> is answered while active, not after.
        tv.Drain();
        tv.Send(Opcode.RequestActiveSource, Bc);
        Assert.Equal(new byte[] { 0x10, 0x00 }, tv.Expect(Me, Bc, Opcode.ActiveSource).Operands.ToArray());
        tv.Send(Opcode.ActiveSource, Bc, 0x20, 0x00);
        Assert.Equal(CecEvent.InactiveSource, p.Events.Next(Timeout));
        Sync(tv);
        var before = tv.Seen.Count;
        tv.Send(Opcode.RequestActiveSource, Bc);
        Sync(tv);
        Assert.DoesNotContain(tv.Seen.Skip(before), m => m.Initiator == Me && m.Opcode == Opcode.ActiveSource);
    }

    [Theory]
    [InlineData(Me)]
    [InlineData(Bc)]
    public async Task Standby_from_the_tv(LogicalAddress to)
    {
        var (_, tv, p) = Setup();
        using var _tv = tv;
        await using var _p = p;
        tv.Send(Opcode.Standby, to);
        Assert.Equal(CecEvent.Standby, p.Events.Next(Timeout));
    }

    [Fact]
    public async Task One_touch_play()
    {
        var (_, tv, p) = Setup();
        using var _tv = tv;
        await using var _p = p;
        p.Device.OneTouchPlay();
        tv.Expect(Me, Tv, Opcode.ImageViewOn);
        Assert.Equal(new byte[] { 0x10, 0x00 }, tv.Expect(Me, Bc, Opcode.ActiveSource).Operands.ToArray());
        Assert.Equal(CecEvent.ActiveSource, p.Events.Next(Timeout));
        Assert.True(p.Device.IsActive);
    }

    /// <summary>
    /// With no audio system on the bus, volume keys go to the TV: a
    /// &lt;User Control Pressed&gt; with the key, then &lt;User Control Released&gt;.
    /// </summary>
    [Fact]
    public async Task Volume_keys_go_to_the_tv_without_an_audio_system()
    {
        var (_, tv, p) = Setup();
        using var _tv = tv;
        await using var _p = p;
        Assert.False(p.Device.AudioSystemPresent);
        foreach (var (send, key) in new (Action, CecKey)[] { (p.Device.VolumeUp, CecKey.VolumeUp), (p.Device.VolumeDown, CecKey.VolumeDown), (p.Device.Mute, CecKey.Mute) })
        {
            send();
            var pressed = tv.Expect(Me, Tv, Opcode.UserControlPressed);
            Assert.Equal(new byte[] { (byte)key }, pressed.Operands.ToArray());
            var released = tv.Expect(Me, Tv, Opcode.UserControlReleased);
            Assert.True(released.Operands.IsEmpty);
        }
        Assert.False(p.Device.AudioSystemPresent);
    }

    /// <summary>
    /// With an audio system on the bus (the TV's adapter also claims address
    /// 5): the device asks it for its status on connecting, its reply marks it
    /// present, and volume keys then go to it rather than the TV.
    /// </summary>
    [Fact]
    public async Task Volume_keys_go_to_the_audio_system_once_it_answers()
    {
        const LogicalAddress Audio = LogicalAddress.AudioSystem;
        var env = VividEnv.Get();
        env.Hotplug?.Plug();
        using var tv = VividTv.Open(env.Tv, audioSystem: true);
        VividPlayback.Configure(env.Playback, AdapterName);
        tv.Drain();
        await using var p = Player.Start(env, AdapterName);
        p.Events.Expect(CecEvent.Connected, Timeout);
        tv.Expect(Me, Audio, Opcode.GiveSystemAudioModeStatus);
        Assert.False(p.Device.AudioSystemPresent);
        Assert.True(tv.Transmit(new CecMessage(Audio, Me, Opcode.SystemAudioModeStatus, 0x01)), "audio system: status not acked");
        Sync(tv);
        Assert.True(p.Device.AudioSystemPresent);
        foreach (var (send, key) in new (Action, CecKey)[] { (p.Device.VolumeUp, CecKey.VolumeUp), (p.Device.VolumeDown, CecKey.VolumeDown), (p.Device.Mute, CecKey.Mute) })
        {
            send();
            Assert.Equal(new byte[] { (byte)key }, tv.Expect(Me, Audio, Opcode.UserControlPressed).Operands.ToArray());
            tv.Expect(Me, Audio, Opcode.UserControlReleased);
        }
        // Nothing was feature-aborted, and no key went to the TV.
        Sync(tv);
        Assert.DoesNotContain(tv.Seen, m => m.Initiator == Me && (m.Opcode == Opcode.FeatureAbort || (m.Destination == Tv && m.Opcode == Opcode.UserControlPressed)));
    }

    /// <summary>
    /// The kernel reports the result of our own &lt;Standby&gt; on the receive
    /// queue; it must not be taken for a &lt;Standby&gt; from the bus.
    /// </summary>
    [Fact]
    public async Task Standby_tv_raises_no_standby_of_its_own_and_stays_active()
    {
        var (_, tv, p) = Setup();
        using var _tv = tv;
        await using var _p = p;
        p.Device.OneTouchPlay();
        Assert.Equal(CecEvent.ActiveSource, p.Events.Next(Timeout));
        p.Device.StandbyTv();
        tv.Expect(Me, Tv, Opcode.Standby);
        Sync(tv); // a round trip through the device: it has processed the echo by now
        Assert.Empty(p.Events.Drain());
        Assert.True(p.Device.IsActive);
    }

    [Fact]
    public async Task Wake_tv_on_connect()
    {
        var env = VividEnv.Get();
        env.Hotplug?.Plug();
        using var tv = VividTv.Open(env.Tv);
        VividPlayback.Configure(env.Playback, AdapterName);
        tv.Drain();
        await using var p = Player.Start(env, AdapterName, new CecDeviceOptions { WakeTv = true });
        p.Events.Expect(CecEvent.Connected, Timeout);
        Assert.Equal(CecEvent.ActiveSource, p.Events.Next(Timeout));
        tv.Expect(Me, Tv, Opcode.ImageViewOn);
        tv.Expect(Me, Bc, Opcode.ActiveSource);
    }

    [Fact]
    public async Task Unsupported_opcodes_are_feature_aborted()
    {
        var (_, tv, p) = Setup();
        using var _tv = tv;
        await using var _p = p;
        // <Tuner Step Increment>: not something a playback device handles.
        tv.Send((Opcode)0x05, Me);
        Assert.Equal(new byte[] { 0x05, (byte)AbortReason.Unrecognized }, tv.Expect(Me, Tv, Opcode.FeatureAbort).Operands.ToArray());
        // <System Audio Mode Request> with operands.
        tv.Send((Opcode)0x70, Me, 0x10, 0x00);
        Assert.Equal(new byte[] { 0x70, (byte)AbortReason.Unrecognized }, tv.Expect(Me, Tv, Opcode.FeatureAbort).Operands.ToArray());
    }

    [Fact]
    public async Task Hotplug_disconnects_and_reconnects()
    {
        var (env, tv, p) = Setup();
        using var _tv = tv;
        await using var _p = p;
        if (env.Hotplug is not { } h)
        {
            Assert.Skip("set CEC_TEST_VIDEO and CEC_TEST_CONNECT to run");
            return;
        }
        using (h.Replug())
        {
            h.Unplug();
            Assert.Equal(CecEvent.Disconnected, p.Events.Next(Timeout));
            Assert.True(p.Adapter.GetState().Physical.IsInvalid);
        }
        Assert.Equal(CecEvent.Connected, p.Events.Next(Timeout));
        Assert.Equal(new CecState(OurPhys, Me), p.Adapter.GetState());
        // Twice, so the second round shows the first left things working.
        using (h.Replug())
        {
            h.Unplug();
            Assert.Equal(CecEvent.Disconnected, p.Events.Next(Timeout));
        }
        Assert.Equal(CecEvent.Connected, p.Events.Next(Timeout));
    }

    /// <summary>Opened while no sink is connected: the kernel keeps the configuration and claims once a sink appears.</summary>
    [Fact]
    public async Task Open_while_unplugged_connects_on_plug()
    {
        var env = VividEnv.Get();
        if (env.Hotplug is not { } h)
        {
            Assert.Skip("set CEC_TEST_VIDEO and CEC_TEST_CONNECT to run");
            return;
        }
        h.Plug();
        VividPlayback.Configure(env.Playback, AdapterName);
        using (h.Replug())
        {
            h.Unplug();
            await using var p = Player.Start(env, AdapterName);
            await Task.Delay(200);
            Assert.True(p.Adapter.GetState().Physical.IsInvalid);
            Assert.DoesNotContain(CecEvent.Connected, p.Events.Drain());
            h.Plug();
            p.Events.Expect(CecEvent.Connected, Timeout);
            Assert.Equal(new CecState(OurPhys, Me), p.Adapter.GetState());
        }
    }

    /// <summary>Disposing the adapter on another thread wakes the receive thread's poll at once.</summary>
    [Fact]
    public async Task Dispose_stops_RunAsync_promptly()
    {
        var (_, tv, p) = Setup();
        using var _tv = tv;
        await Task.Delay(100); // RunAsync is waiting in ReceiveAsync, the reader thread in poll
        var sw = Stopwatch.StartNew();
        await Task.Run(p.Adapter.Dispose);
        await p.Run.WaitAsync(TimeSpan.FromSeconds(2));
        sw.Stop();
        Assert.True(sw.Elapsed < TimeSpan.FromMilliseconds(500), $"RunAsync took {sw.Elapsed} to stop after Dispose");
        Assert.True(p.Run.IsCompletedSuccessfully);
        Assert.Throws<ObjectDisposedException>(() => p.Adapter.GetState());
        Assert.Throws<ObjectDisposedException>(() => p.Adapter.Transmit(new CecMessage(Me, Tv, Opcode.ImageViewOn)));
        await p.DisposeAsync(); // and disposing again is quiet
    }

    [Fact]
    public async Task Cancellation_stops_RunAsync_promptly()
    {
        var (_, tv, p) = Setup();
        using var _tv = tv;
        await Task.Delay(100);
        var sw = Stopwatch.StartNew();
        await p.DisposeAsync();
        sw.Stop();
        Assert.True(sw.Elapsed < TimeSpan.FromMilliseconds(500), $"stopping took {sw.Elapsed}");
    }

    [Fact]
    public async Task ReadEventsAsync_end_to_end()
    {
        var (_, tv, p) = Setup();
        using var _tv = tv;
        await using var _p = p;
        using var cts = new CancellationTokenSource(Timeout);
        await using var events = p.Device.ReadEventsAsync(cts.Token).GetAsyncEnumerator();
        var first = events.MoveNextAsync();
        tv.Send(Opcode.UserControlPressed, Me, (byte)CecKey.Play);
        tv.Send(Opcode.UserControlReleased, Me);
        Assert.True(await first);
        Assert.Equal(new CecKeyEvent(CecKey.Play, true), events.Current);
        Assert.True(await events.MoveNextAsync());
        Assert.Equal(new CecKeyEvent(CecKey.Play, false), events.Current);
    }

    /// <summary>
    /// Not a regression test: shows what happens on vivid when the playback
    /// adapter drops its address and claims the identical configuration again
    /// straight away, as the Go library does on every open. Run with
    /// CEC_TEST_PROBE_RECLAIM=1; prints the addresses it lands on.
    /// </summary>
    [Fact]
    public void Probe_clear_and_reclaim()
    {
        var env = VividEnv.Get();
        if (Environment.GetEnvironmentVariable("CEC_TEST_PROBE_RECLAIM") is not "1")
        {
            Assert.Skip("set CEC_TEST_PROBE_RECLAIM=1 to run");
        }
        env.Hotplug?.Plug();
        using var tv = VividTv.Open(env.Tv);
        VividPlayback.Configure(env.Playback, AdapterName);
        var config = CecLogAddrs.Playback(System.Text.Encoding.UTF8.GetBytes(AdapterName));
        var landed = new List<byte?>();
        for (var i = 0; i < 10; i++)
        {
            using var fd = VividTv.OpenBlocking(env.Playback);
            var none = default(CecLogAddrs);
            VividTv.Check(Libc.Ioctl(fd, CecAbi.AdapSLogAddrs, ref none), "clear");
            var la = config;
            VividTv.Check(Libc.Ioctl(fd, CecAbi.AdapSLogAddrs, ref la), "claim");
            landed.Add(la.Primary);
        }
        TestContext.Current.SendDiagnosticMessage($"clear+reclaim landed on: {string.Join(" ", landed)}");
        Console.Error.WriteLine($"PROBE clear+reclaim landed on: {string.Join(" ", landed)}");
        VividPlayback.Configure(env.Playback, AdapterName);
    }
}
