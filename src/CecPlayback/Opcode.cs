using System.Diagnostics.CodeAnalysis;

namespace CecPlayback;

/// <summary>
/// A CEC opcode (HDMI-CEC 1.4b / 2.0). The ones a playback device deals with
/// are named; any other byte value is still a valid <see cref="Opcode"/> and
/// survives decoding.
/// </summary>
[SuppressMessage("Design", "CA1028:Enum storage should be Int32", Justification = "An opcode is one byte on the wire.")]
public enum Opcode : byte
{
    /// <summary>&lt;Feature Abort&gt;</summary>
    FeatureAbort = 0x00,
    /// <summary>&lt;Image View On&gt;</summary>
    ImageViewOn = 0x04,
    /// <summary>&lt;Text View On&gt;</summary>
    TextViewOn = 0x0d,
    /// <summary>&lt;Standby&gt;</summary>
    Standby = 0x36,
    /// <summary>&lt;User Control Pressed&gt;</summary>
    UserControlPressed = 0x44,
    /// <summary>&lt;User Control Released&gt;</summary>
    UserControlReleased = 0x45,
    /// <summary>&lt;Give OSD Name&gt;</summary>
    GiveOsdName = 0x46,
    /// <summary>&lt;Set OSD Name&gt;</summary>
    SetOsdName = 0x47,
    /// <summary>&lt;Set System Audio Mode&gt;</summary>
    SetSystemAudioMode = 0x72,
    /// <summary>&lt;Give System Audio Mode Status&gt;</summary>
    GiveSystemAudioModeStatus = 0x7d,
    /// <summary>&lt;System Audio Mode Status&gt;</summary>
    SystemAudioModeStatus = 0x7e,
    /// <summary>&lt;Routing Change&gt;</summary>
    RoutingChange = 0x80,
    /// <summary>&lt;Routing Information&gt;</summary>
    RoutingInformation = 0x81,
    /// <summary>&lt;Active Source&gt;</summary>
    ActiveSource = 0x82,
    /// <summary>&lt;Give Physical Address&gt;</summary>
    GivePhysicalAddress = 0x83,
    /// <summary>&lt;Report Physical Address&gt;</summary>
    ReportPhysicalAddress = 0x84,
    /// <summary>&lt;Request Active Source&gt;</summary>
    RequestActiveSource = 0x85,
    /// <summary>&lt;Set Stream Path&gt;</summary>
    SetStreamPath = 0x86,
    /// <summary>&lt;Device Vendor ID&gt;</summary>
    DeviceVendorId = 0x87,
    /// <summary>&lt;Vendor Command&gt;</summary>
    VendorCommand = 0x89,
    /// <summary>&lt;Vendor Remote Button Down&gt;</summary>
    VendorRemoteButtonDown = 0x8a,
    /// <summary>&lt;Vendor Remote Button Up&gt;</summary>
    VendorRemoteButtonUp = 0x8b,
    /// <summary>&lt;Give Device Vendor ID&gt;</summary>
    GiveDeviceVendorId = 0x8c,
    /// <summary>&lt;Menu Request&gt;</summary>
    MenuRequest = 0x8d,
    /// <summary>&lt;Menu Status&gt;</summary>
    MenuStatus = 0x8e,
    /// <summary>&lt;Give Device Power Status&gt;</summary>
    GiveDevicePowerStatus = 0x8f,
    /// <summary>&lt;Report Power Status&gt;</summary>
    ReportPowerStatus = 0x90,
    /// <summary>&lt;Inactive Source&gt;</summary>
    InactiveSource = 0x9d,
    /// <summary>&lt;CEC Version&gt;</summary>
    CecVersion = 0x9e,
    /// <summary>&lt;Get CEC Version&gt;</summary>
    GetCecVersion = 0x9f,
    /// <summary>&lt;Vendor Command With ID&gt;</summary>
    VendorCommandWithId = 0xa0,
    /// <summary>&lt;Give Features&gt; (CEC 2.0)</summary>
    GiveFeatures = 0xa5,
    /// <summary>&lt;Report Features&gt; (CEC 2.0)</summary>
    ReportFeatures = 0xa6,
    /// <summary>&lt;Abort&gt;</summary>
    Abort = 0xff,
}

/// <summary>The reason operand of &lt;Feature Abort&gt;.</summary>
[SuppressMessage("Design", "CA1028:Enum storage should be Int32", Justification = "One byte on the wire.")]
public enum AbortReason : byte
{
    /// <summary>Unrecognized opcode.</summary>
    Unrecognized = 0,
    /// <summary>Not in the correct mode to respond.</summary>
    NotInCorrectMode = 1,
    /// <summary>Cannot provide source.</summary>
    CannotProvideSource = 2,
    /// <summary>Invalid operand.</summary>
    InvalidOperand = 3,
    /// <summary>Refused.</summary>
    Refused = 4,
    /// <summary>Unable to determine.</summary>
    UnableToDetermine = 5,
}

/// <summary>The operand of &lt;Report Power Status&gt;.</summary>
[SuppressMessage("Design", "CA1028:Enum storage should be Int32", Justification = "One byte on the wire.")]
public enum PowerStatus : byte
{
    /// <summary>On.</summary>
    On = 0,
    /// <summary>Standby.</summary>
    Standby = 1,
    /// <summary>In transition from standby to on.</summary>
    TransitionToOn = 2,
    /// <summary>In transition from on to standby.</summary>
    TransitionToStandby = 3,
}

/// <summary>The operand of &lt;Menu Status&gt;.</summary>
[SuppressMessage("Design", "CA1028:Enum storage should be Int32", Justification = "One byte on the wire.")]
public enum MenuState : byte
{
    /// <summary>The device's menu is active: many TVs only forward remote keys in this state.</summary>
    Activated = 0,
    /// <summary>The menu is not active.</summary>
    Deactivated = 1,
}
