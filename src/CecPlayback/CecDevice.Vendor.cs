using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Logging;

namespace CecPlayback;

// TV brands: the vendor-specific messages some TVs use in place of, or on top
// of, standard CEC. Everything here follows libcec's vendor command handlers
// (src/libcec/implementations/*CommandHandler.cpp in
// github.com/Pulse-Eight/libcec), trimmed to what a playback device needs, as
// the Go library (v0.1.5, v0.1.6) does. Only Samsung has been tried on real
// hardware (with the Go library).
public sealed partial class CecDevice
{
    // Toshiba (RLCommandHandler.cpp): Top Menu and DVD Menu arrive as
    // <Vendor Command With ID> 00 00 39, then 44 <key> for the press and 45
    // for the release.
    private const byte ToshibaKeyPressed = 0x44; // RL: CEC_OPCODE_USER_CONTROL_PRESSED
    private const byte ToshibaKeyReleased = 0x45; // RL: CEC_OPCODE_USER_CONTROL_RELEASE
    private const byte ToshibaTopMenu = 0x10; // RL_KEY_TOP_MENU
    private const byte ToshibaDvdMenu = 0x11; // RL_KEY_DVD_MENU

    // LG SimpLink (SLCommandHandler.cpp), carried in <Vendor Command>.
    private const byte LgInit = 0x01; // SL_COMMAND_INIT
    private const byte LgAckInit = 0x02; // SL_COMMAND_ACK_INIT
    private const byte LgPowerOn = 0x03; // SL_COMMAND_POWER_ON
    private const byte LgConnectRequest = 0x04; // SL_COMMAND_CONNECT_REQUEST
    private const byte LgSetDeviceMode = 0x05; // SL_COMMAND_SET_DEVICE_MODE
    private const byte LgRequestReconnect = 0x0b; // SL_COMMAND_REQUEST_RECONNECT
    private const byte LgRequestPowerStatus = 0xa0; // SL_COMMAND_REQUEST_POWER_STATUS
    private const byte LgTypeHddRecorder = 0x05; // SL_COMMAND_TYPE_HDDRECORDER, sent with the init ack
    private const byte LgDeviceTypeRecorder = 0x01; // CEC_DEVICE_TYPE_RECORDING_DEVICE, sent as the device mode

    // Panasonic (VLCommandHandler.cpp).
    private const byte PanasonicPowerChange = 0x20; // VL_POWER_CHANGE
    private const byte PanasonicPoweredUp = 0x00; // VL_POWERED_UP

    /// <summary>
    /// The &lt;Vendor Command&gt; libcec sends a Panasonic TV in
    /// SendVendorCommandCapabilities, "vendor command voodoo that will enable
    /// more buttons on the remote".
    /// </summary>
    private static ReadOnlySpan<byte> PanasonicCapabilities => [0x10, 0x02, 0xff, 0xff, 0x00, 0x05, 0x05, 0x45, 0x55, 0x5c, 0x58, 0x32];

    /// <summary>
    /// Whether a Philips TV's repeated press of <paramref name="key"/> (the TV
    /// repeats &lt;User Control Pressed&gt; with no release while a key is
    /// held) is a key held down, rather than a repeat to drop: the "device
    /// menu control" keys of CEC 1.3a table 27, as PHCommandHandler.cpp's
    /// HandleUserControlPressed lists them.
    /// </summary>
    private static bool PhilipsRepeatable(CecKey key) =>
        key <= CecKey.LeftDown || key == CecKey.Exit
        || key is >= CecKey.Digit0 and <= CecKey.Digit9
        || key is >= CecKey.Blue and <= CecKey.F5;

    /// <summary>
    /// Reports a key press: from &lt;User Control Pressed&gt;, a Samsung
    /// &lt;Vendor Remote Button Down&gt; or a Toshiba vendor command.
    /// </summary>
    private void KeyDown(CecKey key)
    {
        CecKey prev;
        bool prevHeld, repeat;
        lock (_lock)
        {
            (prev, prevHeld) = (_lastKey, _keyHeld);
            // A Philips TV repeats <User Control Pressed> with no release
            // while a key is held, and some keys (Info) keep repeating after
            // one press. Like libcec's PHCommandHandler, release and press
            // again for the keys that may be held, and drop the repeat of any
            // other.
            repeat = prevHeld && prev == key && _tvVendor == CecVendor.Philips;
            if (repeat && !PhilipsRepeatable(key))
            {
                return;
            }
            (_lastKey, _keyHeld) = (key, true);
        }
        if (prevHeld && (prev != key || repeat))
        {
            // A different key (or a Philips repeat) without a release in
            // between: release the old one.
            Emit(new CecKeyEvent(prev, Pressed: false));
        }
        Emit(new CecKeyEvent(key, Pressed: true));
    }

    /// <summary>Reports the release of the key held, if any.</summary>
    private void KeyUp()
    {
        CecKey last;
        bool held;
        lock (_lock)
        {
            (last, held) = (_lastKey, _keyHeld);
            _keyHeld = false;
        }
        if (held)
        {
            Emit(new CecKeyEvent(last, Pressed: false));
        }
    }

    /// <summary>Handles &lt;Vendor Command With ID&gt;.</summary>
    private void HandleVendorCommandWithId(CecMessage message, CecState s)
    {
        var all = message.Operands;
        if (!CecVendor.TryRead(all, out var vendor) || all.Length < 4)
        {
            return;
        }
        var ops = all[3..];
        switch (vendor)
        {
            case CecVendor.Toshiba:
                // The message names its vendor, so this needs no TV-vendor check.
                if (ops[0] == ToshibaKeyPressed && ops.Length == 2 && ops[1] == ToshibaTopMenu)
                {
                    KeyDown(CecKey.TopMenu);
                }
                else if (ops[0] == ToshibaKeyPressed && ops.Length == 2 && ops[1] == ToshibaDvdMenu)
                {
                    KeyDown(CecKey.DvdMenu);
                }
                else if (ops[0] == ToshibaKeyReleased)
                {
                    KeyUp();
                }
                break;

            case CecVendor.Panasonic:
                // The TV broadcasts 20 00 once it has powered up; libcec
                // answers with the capabilities and a fresh <Active Source> if
                // it is the active source, so the TV switches to it.
                if (message.Initiator == LogicalAddress.Tv && message.IsBroadcast && TvVendorId == CecVendor.Panasonic
                    && ops.Length >= 2 && ops[0] == PanasonicPowerChange && ops[1] == PanasonicPoweredUp)
                {
                    Send(new CecMessage(s.Logical, LogicalAddress.Tv, Opcode.VendorCommand, PanasonicCapabilities));
                    ReannounceIfActive(s);
                }
                break;
        }
    }

    /// <summary>
    /// Handles &lt;Vendor Command&gt;, which carries no vendor ID: it is read
    /// by the TV's vendor.
    /// </summary>
    private void HandleVendorCommand(CecMessage message, CecState s)
    {
        if (message.Initiator != LogicalAddress.Tv)
        {
            return;
        }
        var ops = message.Operands;
        if (TvVendorId is not { } vendor || ops.IsEmpty)
        {
            return;
        }
        var me = s.Logical;
        var direct = message.Destination == me;
        switch (vendor)
        {
            case CecVendor.LG:
                if (direct && ops.Length == 1 && ops[0] == LgInit)
                {
                    // The TV starts SimpLink when it powers on.
                    Send(new CecMessage(me, LogicalAddress.Tv, Opcode.VendorCommand, LgAckInit, LgTypeHddRecorder));
                }
                else if (direct && ops.Length == 2 && ops[0] == LgConnectRequest)
                {
                    Send(new CecMessage(me, LogicalAddress.Tv, Opcode.VendorCommand, LgSetDeviceMode, LgDeviceTypeRecorder));
                }
                else if (ops.Length == 2 && ops[0] == LgPowerOn)
                {
                    // The TV powers on the source it wants to show: become it.
                    // libcec waits 3 s for the TV to switch inputs first; this
                    // answers at once.
                    SetActive(true);
                    Send(new CecMessage(me, LogicalAddress.Broadcast, Opcode.ActiveSource, s.Physical.ToOperands()));
                }
                else if (direct && ops.Length == 1 && ops[0] is LgRequestReconnect or LgRequestPowerStatus)
                {
                    Send(new CecMessage(me, LogicalAddress.Tv, Opcode.ReportPowerStatus, (byte)PowerStatus.On));
                }
                break;

            case CecVendor.Panasonic:
                if (direct && ops.Length == 3 && ops[0] == 0x10 && ops[1] == 0x01)
                {
                    Send(new CecMessage(me, LogicalAddress.Tv, Opcode.VendorCommand, PanasonicCapabilities));
                    ReannounceIfActive(s);
                }
                break;
        }
    }

    /// <summary>Broadcasts &lt;Active Source&gt; if this device is it.</summary>
    private void ReannounceIfActive(CecState s)
    {
        if (IsActive)
        {
            Send(new CecMessage(s.Logical, LogicalAddress.Broadcast, Opcode.ActiveSource, s.Physical.ToOperands()));
        }
    }

    /// <summary>
    /// Records the TV's vendor ID and, with
    /// <see cref="CecDeviceOptions.MatchTvVendor"/>, re-claims the logical
    /// address with it.
    /// </summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A failed re-claim is logged; the device carries on with its own vendor ID.")]
    private void OnTvVendor(uint vendor)
    {
        bool match;
        lock (_lock)
        {
            _tvVendor = vendor;
            match = _matchTvVendor && CecVendor.IsImitated(vendor) && _ownVendor != vendor;
        }
        LogTvVendor(_logger, new VendorName(vendor));
        if (!match)
        {
            return;
        }
        if (_transport is not ICecVendorIdSetter setter)
        {
            LogNoVendorIdSetter(_logger);
            return;
        }
        // The re-claim drops the logical address and claims it again; the
        // state changes it causes are not reported as a disconnect.
        lock (_lock)
        {
            _reclaiming = true;
        }
        try
        {
            setter.SetVendorId(vendor);
        }
        catch (Exception e)
        {
            lock (_lock)
            {
                _reclaiming = false;
            }
            LogVendorClaimFailed(_logger, new VendorName(vendor), e);
            return;
        }
        lock (_lock)
        {
            _ownVendor = vendor;
        }
        LogVendorClaimed(_logger, new VendorName(vendor));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "cec: TV vendor: {Vendor}")]
    private static partial void LogTvVendor(ILogger logger, VendorName vendor);

    [LoggerMessage(Level = LogLevel.Warning, Message = "cec: MatchTvVendor is set but the transport does not implement ICecVendorIdSetter")]
    private static partial void LogNoVendorIdSetter(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "cec: could not claim the TV's vendor ID ({Vendor})")]
    private static partial void LogVendorClaimFailed(ILogger logger, VendorName vendor, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "cec: claimed the TV's vendor ID ({Vendor})")]
    private static partial void LogVendorClaimed(ILogger logger, VendorName vendor);

    /// <summary>A vendor ID that logs as its name, formatted only if the entry is written.</summary>
    private readonly record struct VendorName(uint Id)
    {
        public override string ToString() => CecVendor.GetName(Id);
    }
}
