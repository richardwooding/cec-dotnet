using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CecPlayback;

/// <summary>
/// Runs the playback-device side of the CEC protocol over an
/// <see cref="ICecTransport"/>: remote keys, One Touch Play, standby, active
/// source tracking, volume keys sent to the TV or audio system, and answers to
/// the TV's power and menu status queries.
/// </summary>
/// <remarks>
/// <para>
/// Call <see cref="RunAsync"/> to process what the transport receives, and
/// observe events through <see cref="EventRaised"/> or
/// <see cref="ReadEventsAsync"/> (or both). The device itself does no I/O
/// other than through the transport and is independent of the OS, so it can
/// be tested with a fake transport on any platform.
/// </para>
/// <para>
/// All members are thread-safe. <see cref="EventRaised"/> handlers run on the
/// thread that produced the event: <see cref="RunAsync"/>'s for received
/// messages, or the caller's for <see cref="OneTouchPlay"/>. An exception
/// from a handler is logged and does not stop the device.
/// </para>
/// </remarks>
public sealed partial class CecDevice
{
    private readonly ICecTransport _transport;
    private readonly ILogger _logger;
    private readonly bool _wakeTv;
    private readonly int _eventBufferCapacity;
    private readonly VolumeTarget _volumeTarget;
    private readonly bool _matchTvVendor;
    private readonly byte[] _osdNameBytes;
    private readonly Lock _lock = new();
    private readonly List<ChannelWriter<CecEvent>> _readers = [];

    private CecState _state = CecState.Disconnected;
    private bool _active;
    private bool _connected;
    private bool _audioSystemPresent;
    private CecKey _lastKey;
    private bool _keyHeld;
    private int _running;

    // The TV's vendor ID: set from a <Device Vendor ID> from logical address
    // 0, cleared on disconnect.
    private uint? _tvVendor;

    // The vendor ID last claimed through ICecVendorIdSetter, and whether that
    // claim is under way (see CecDeviceOptions.MatchTvVendor).
    private uint? _ownVendor;
    private bool _reclaiming;

    /// <summary>Wraps a transport.</summary>
    /// <param name="transport">The adapter, usually a <see cref="CecAdapter"/>.</param>
    /// <param name="options">Options; null for the defaults.</param>
    /// <param name="logger">Where to log; null for none.</param>
    public CecDevice(ICecTransport transport, CecDeviceOptions? options = null, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(transport);
        options ??= new CecDeviceOptions();
        ArgumentOutOfRangeException.ThrowIfLessThan(options.EventBufferCapacity, 1, nameof(options));
        _transport = transport;
        _logger = logger ?? NullLogger.Instance;
        _wakeTv = options.WakeTv;
        _eventBufferCapacity = options.EventBufferCapacity;
        _volumeTarget = options.VolumeTarget;
        _matchTvVendor = options.MatchTvVendor;
        OsdName = ResolveOsdName(transport.OsdName, options.OsdName);
        _osdNameBytes = Encoding.UTF8.GetBytes(OsdName);
    }

    /// <summary>
    /// Raised for every event. Handlers run synchronously on the thread that
    /// produced the event and should return quickly.
    /// </summary>
    public event EventHandler<CecEvent>? EventRaised;

    /// <summary>The transport this device runs on.</summary>
    public ICecTransport Transport => _transport;

    /// <summary>
    /// The name the TV shows for this device: the transport's
    /// (<see cref="ICecTransport.OsdName"/>) if it has one, else
    /// <see cref="CecDeviceOptions.OsdName"/>, else <c>Linux</c>; cut to 14 bytes.
    /// </summary>
    public string OsdName { get; }

    /// <summary>Whether this device is the active source (the TV is showing its input).</summary>
    public bool IsActive
    {
        get
        {
            lock (_lock)
            {
                return _active;
            }
        }
    }

    /// <summary>The last address state seen.</summary>
    public CecState State
    {
        get
        {
            lock (_lock)
            {
                return _state;
            }
        }
    }

    /// <summary>
    /// Whether an audio system (logical address 5) has been seen on the bus
    /// since the device last connected: any message from address 5, including
    /// the reply to the &lt;Give System Audio Mode Status&gt; the device sends it
    /// on connecting. Cleared when the HDMI link goes (no physical address).
    /// With <see cref="VolumeTarget.Auto"/>, volume keys go to the audio system
    /// while this is true and to the TV otherwise.
    /// </summary>
    public bool AudioSystemPresent
    {
        get
        {
            lock (_lock)
            {
                return _audioSystemPresent;
            }
        }
    }

    /// <summary>
    /// The TV's vendor ID (see <see cref="CecVendor"/>), once the TV has
    /// reported it with &lt;Device Vendor ID&gt;; null until then. The device
    /// asks for it each time it connects, and forgets it on disconnect. It
    /// drives the TV-brand quirks: see "TV brands" in the README.
    /// </summary>
    public uint? TvVendorId
    {
        get
        {
            lock (_lock)
            {
                return _tvVendor;
            }
        }
    }

    /// <summary>
    /// Processes what the transport receives until
    /// <paramref name="cancellationToken"/> is cancelled or the transport is
    /// disposed; either way the task then completes normally.
    /// </summary>
    /// <remarks>
    /// Starts by reading the transport's current state, so a device on an
    /// adapter that is already connected reports <see cref="CecEvent.Connected"/>
    /// straight away. When it ends, every <see cref="ReadEventsAsync"/>
    /// enumeration ends too. Only one <see cref="RunAsync"/> may run at a time.
    /// </remarks>
    /// <exception cref="CecException">The adapter failed (for example the device went away).</exception>
    /// <exception cref="InvalidOperationException">Already running.</exception>
    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _running, 1) != 0)
        {
            throw new InvalidOperationException("RunAsync is already running.");
        }
        Exception? error = null;
        try
        {
            HandleState(_transport.GetState());
            while (true)
            {
                CecReceived received;
                try
                {
                    received = await _transport.ReceiveAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    return;
                }
                catch (ObjectDisposedException)
                {
                    return;
                }
                Dispatch(received);
            }
        }
        catch (Exception e)
        {
            error = e;
            throw;
        }
        finally
        {
            CompleteReaders(error);
            Volatile.Write(ref _running, 0);
        }
    }

    /// <summary>
    /// Yields this device's events as they happen, until
    /// <paramref name="cancellationToken"/> is cancelled or
    /// <see cref="RunAsync"/> ends (rethrowing its error, if it failed).
    /// </summary>
    /// <remarks>
    /// Each enumeration has its own buffer of
    /// <see cref="CecDeviceOptions.EventBufferCapacity"/> events and sees the
    /// events raised after it starts (its first <c>MoveNextAsync</c>). If a
    /// reader falls that far behind, newer events are dropped for it and a
    /// warning is logged.
    /// </remarks>
    public async IAsyncEnumerable<CecEvent> ReadEventsAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var channel = Channel.CreateBounded<CecEvent>(new BoundedChannelOptions(_eventBufferCapacity)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.Wait,
        });
        lock (_lock)
        {
            _readers.Add(channel.Writer);
        }
        try
        {
            await foreach (var ev in channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                yield return ev;
            }
        }
        finally
        {
            lock (_lock)
            {
                _readers.Remove(channel.Writer);
            }
        }
    }

    /// <summary>
    /// Wakes the TV and makes this device the active source, so the TV
    /// switches to its input (One Touch Play): sends &lt;Image View On&gt; and
    /// a broadcast &lt;Active Source&gt;, and raises <see cref="CecEvent.ActiveSource"/>.
    /// </summary>
    public void OneTouchPlay()
    {
        CecState s;
        lock (_lock)
        {
            s = _state;
            _active = true;
        }
        Send(new CecMessage(s.Logical, LogicalAddress.Tv, Opcode.ImageViewOn));
        Send(new CecMessage(s.Logical, LogicalAddress.Broadcast, Opcode.ActiveSource, s.Physical.ToOperands()));
        Emit(CecEvent.ActiveSource);
    }

    /// <summary>
    /// Asks the TV to go to standby. This device stays the active source and
    /// raises no <see cref="CecEvent.Standby"/> for its own request.
    /// </summary>
    public void StandbyTv()
    {
        var s = State;
        Send(new CecMessage(s.Logical, LogicalAddress.Tv, Opcode.Standby));
    }

    /// <summary>
    /// Presses and releases Volume Up on the volume target: the audio system
    /// if one is present (see <see cref="AudioSystemPresent"/> and
    /// <see cref="CecDeviceOptions.VolumeTarget"/>), otherwise the TV.
    /// </summary>
    public void VolumeUp() => SendVolumeKey(CecKey.VolumeUp);

    /// <summary>Presses and releases Volume Down on the volume target (see <see cref="VolumeUp"/>).</summary>
    public void VolumeDown() => SendVolumeKey(CecKey.VolumeDown);

    /// <summary>
    /// Presses and releases Mute on the volume target (see <see cref="VolumeUp"/>).
    /// Mute is a toggle, as on a remote: there is no separate unmute.
    /// </summary>
    public void Mute() => SendVolumeKey(CecKey.Mute);

    /// <summary>
    /// Processes one received message. <see cref="RunAsync"/> calls this; it
    /// is public for tests and custom receive loops.
    /// </summary>
    public void Handle(CecMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (message.Initiator == LogicalAddress.AudioSystem)
        {
            lock (_lock)
            {
                _audioSystemPresent = true;
            }
        }
        if (message.Opcode is not { } op)
        {
            return;
        }
        var s = State;
        var me = s.Logical;
        var operands = message.Operands;

        switch (op)
        {
            // Samsung TVs (Anynet+) send some remote buttons, Return among
            // them, as <Vendor Remote Button Down/Up> with a key code in place
            // of <User Control Pressed/Released>; libcec reads them the same way.
            case Opcode.UserControlPressed or Opcode.VendorRemoteButtonDown:
                if (!operands.IsEmpty)
                {
                    KeyDown((CecKey)operands[0]);
                }
                break;

            case Opcode.UserControlReleased or Opcode.VendorRemoteButtonUp:
                KeyUp();
                break;

            case Opcode.VendorCommandWithId:
                HandleVendorCommandWithId(message, s);
                break;

            case Opcode.VendorCommand:
                HandleVendorCommand(message, s);
                break;

            case Opcode.DeviceVendorId:
                if (CecVendor.TryRead(operands, out var vendor) && message.Initiator == LogicalAddress.Tv)
                {
                    OnTvVendor(vendor);
                }
                break;

            case Opcode.GiveOsdName:
                // The kernel answers this itself for a CecAdapter in follower
                // mode; this reply is for transports that pass it on.
                Send(new CecMessage(me, message.Initiator, Opcode.SetOsdName, _osdNameBytes));
                break;

            case Opcode.GiveDevicePowerStatus:
                Send(new CecMessage(me, message.Initiator, Opcode.ReportPowerStatus, (byte)PowerStatus.On));
                break;

            case Opcode.MenuRequest:
                // Many TVs only forward remote keys while the menu is "activated".
                Send(new CecMessage(me, message.Initiator, Opcode.MenuStatus, (byte)MenuState.Activated));
                break;

            case Opcode.RequestActiveSource:
                if (IsActive)
                {
                    Send(new CecMessage(me, LogicalAddress.Broadcast, Opcode.ActiveSource, s.Physical.ToOperands()));
                }
                break;

            case Opcode.SetStreamPath:
                if (PhysicalAddress.TryRead(operands, out var path) && path == s.Physical)
                {
                    SetActive(true);
                    Send(new CecMessage(me, LogicalAddress.Broadcast, Opcode.ActiveSource, s.Physical.ToOperands()));
                }
                break;

            case Opcode.RoutingChange:
                // Operands: original address, new address.
                if (operands.Length >= 4 && PhysicalAddress.TryRead(operands[2..], out var to))
                {
                    SetActive(to == s.Physical);
                }
                break;

            case Opcode.RoutingInformation:
                if (PhysicalAddress.TryRead(operands, out var route))
                {
                    SetActive(route == s.Physical);
                }
                break;

            case Opcode.ActiveSource:
                if (PhysicalAddress.TryRead(operands, out var source) && source != s.Physical)
                {
                    SetActive(false);
                }
                break;

            case Opcode.Standby:
                SetActive(false);
                Emit(CecEvent.Standby);
                break;

            case Opcode.FeatureAbort or Opcode.Abort or Opcode.ReportPowerStatus or Opcode.ReportPhysicalAddress
                or Opcode.CecVersion or Opcode.SetOsdName or Opcode.MenuStatus
                or Opcode.InactiveSource or Opcode.ImageViewOn or Opcode.TextViewOn or Opcode.ReportFeatures
                or Opcode.GivePhysicalAddress or Opcode.GiveDeviceVendorId
                or Opcode.GetCecVersion or Opcode.GiveFeatures
                or Opcode.SetSystemAudioMode or Opcode.SystemAudioModeStatus:
                // Informational, or answered by the kernel CEC core.
                break;

            default:
                if (!message.IsBroadcast && message.Destination == me)
                {
                    Send(new CecMessage(me, message.Initiator, Opcode.FeatureAbort, (byte)op, (byte)AbortReason.Unrecognized));
                }
                break;
        }
    }

    /// <summary>
    /// Processes a change of the adapter's addresses, raising
    /// <see cref="CecEvent.Connected"/> or <see cref="CecEvent.Disconnected"/>
    /// on a transition. On connection it also sends &lt;Give System Audio Mode
    /// Status&gt; to the audio system (see <see cref="AudioSystemPresent"/>) and
    /// &lt;Give Device Vendor ID&gt; to the TV (see <see cref="TvVendorId"/>),
    /// and wakes the TV with <see cref="CecDeviceOptions.WakeTv"/>. While a
    /// <see cref="CecDeviceOptions.MatchTvVendor"/> re-claim is under way, a
    /// lost logical address with the physical address still valid is not a
    /// disconnect. <see cref="RunAsync"/> calls this; it is public for tests
    /// and custom receive loops.
    /// </summary>
    public void HandleState(CecState state)
    {
        bool wasConnected, nowConnected, reclaiming;
        lock (_lock)
        {
            _state = state;
            wasConnected = _connected;
            nowConnected = state.IsConnected;
            reclaiming = _reclaiming && !state.Physical.IsInvalid;
            if (reclaiming)
            {
                // The transport is re-claiming the logical address with the
                // TV's vendor ID: the link is still up, so report nothing and
                // keep what is known about the bus. The re-claim is over once
                // an address is claimed again.
                _reclaiming = !nowConnected;
            }
            else
            {
                _reclaiming = false;
                _connected = nowConnected;
                if (state.Physical.IsInvalid)
                {
                    _audioSystemPresent = false;
                }
                if (!nowConnected)
                {
                    _tvVendor = null;
                }
            }
        }
        if (reclaiming)
        {
            LogAdapterStateReclaiming(_logger, state.Physical, (byte)state.Logical, !nowConnected);
            return;
        }
        LogAdapterState(_logger, state.Physical, (byte)state.Logical);
        if (nowConnected && !wasConnected)
        {
            Emit(CecEvent.Connected);
            // Ask the audio system, if there is one, to make itself known: its
            // reply (or anything else from address 5) sets AudioSystemPresent.
            // Transmit results arrive asynchronously, so an ack isn't used.
            Send(new CecMessage(state.Logical, LogicalAddress.AudioSystem, Opcode.GiveSystemAudioModeStatus));
            // Ask the TV for its vendor ID, for the TV-brand quirks
            // (CecDevice.Vendor.cs). Its <Device Vendor ID> reply is handled in Handle.
            Send(new CecMessage(state.Logical, LogicalAddress.Tv, Opcode.GiveDeviceVendorId));
            if (_wakeTv)
            {
                OneTouchPlay();
            }
        }
        else if (wasConnected && !nowConnected)
        {
            Emit(CecEvent.Disconnected);
        }
    }

    private void Dispatch(CecReceived received)
    {
        switch (received)
        {
            case CecMessageReceived m:
                Handle(m.Message);
                break;
            case CecStateChanged s:
                HandleState(s.State);
                break;
        }
    }

    private void SendVolumeKey(CecKey key)
    {
        CecState s;
        bool audio;
        lock (_lock)
        {
            s = _state;
            audio = _audioSystemPresent;
        }
        var to = _volumeTarget switch
        {
            VolumeTarget.Tv => LogicalAddress.Tv,
            VolumeTarget.AudioSystem => LogicalAddress.AudioSystem,
            _ => audio ? LogicalAddress.AudioSystem : LogicalAddress.Tv,
        };
        Send(new CecMessage(s.Logical, to, Opcode.UserControlPressed, (byte)key));
        Send(new CecMessage(s.Logical, to, Opcode.UserControlReleased));
    }

    private void SetActive(bool active)
    {
        bool changed;
        lock (_lock)
        {
            changed = _active != active;
            _active = active;
        }
        if (changed)
        {
            Emit(active ? CecEvent.ActiveSource : CecEvent.InactiveSource);
        }
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A failed transmit is logged; the protocol carries on.")]
    private void Send(CecMessage message)
    {
        try
        {
            _transport.Transmit(message);
        }
        catch (Exception e)
        {
            LogTransmitFailed(_logger, message, e);
        }
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A failing handler must not stop the device.")]
    private void Emit(CecEvent ev)
    {
        if (EventRaised is { } handlers)
        {
            foreach (var d in handlers.GetInvocationList())
            {
                try
                {
                    ((EventHandler<CecEvent>)d)(this, ev);
                }
                catch (Exception e)
                {
                    LogHandlerFailed(_logger, ev, e);
                }
            }
        }
        ChannelWriter<CecEvent>[] readers;
        lock (_lock)
        {
            if (_readers.Count == 0)
            {
                return;
            }
            readers = [.. _readers];
        }
        foreach (var w in readers)
        {
            if (!w.TryWrite(ev))
            {
                LogEventDropped(_logger, ev);
            }
        }
    }

    private void CompleteReaders(Exception? error)
    {
        ChannelWriter<CecEvent>[] readers;
        lock (_lock)
        {
            readers = [.. _readers];
            _readers.Clear();
        }
        foreach (var w in readers)
        {
            w.TryComplete(error);
        }
    }

    private string ResolveOsdName(string? transportName, string? optionName)
    {
        var own = OsdNameRules.Truncate(transportName);
        var want = OsdNameRules.Truncate(optionName);
        if (own.Length > 0 && want.Length > 0 && own != want)
        {
            LogOsdNameMismatch(_logger, own, want);
        }
        return own.Length > 0 ? own : want.Length > 0 ? want : OsdNameRules.Default;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "cec: the device's OsdName \"{Options}\" differs from the adapter's OSD name \"{Adapter}\"; the TV sees the adapter's")]
    private static partial void LogOsdNameMismatch(ILogger logger, string adapter, string options);

    [LoggerMessage(Level = LogLevel.Information, Message = "cec: adapter state: physical {Physical} logical {Logical}")]
    private static partial void LogAdapterState(ILogger logger, PhysicalAddress physical, byte logical);

    [LoggerMessage(Level = LogLevel.Information, Message = "cec: adapter state: physical {Physical} logical {Logical} (re-claiming with the TV's vendor ID: {Reclaiming})")]
    private static partial void LogAdapterStateReclaiming(ILogger logger, PhysicalAddress physical, byte logical, bool reclaiming);

    [LoggerMessage(Level = LogLevel.Debug, Message = "cec: transmit failed: {Message}")]
    private static partial void LogTransmitFailed(ILogger logger, CecMessage message, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "cec: event handler failed for {Event}")]
    private static partial void LogHandlerFailed(ILogger logger, CecEvent @event, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "cec: event dropped: {Event} (a ReadEventsAsync reader is not keeping up)")]
    private static partial void LogEventDropped(ILogger logger, CecEvent @event);
}
