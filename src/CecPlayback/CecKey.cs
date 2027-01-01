using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace CecPlayback;

/// <summary>
/// A remote-control button: the UI command code carried by
/// &lt;User Control Pressed&gt; (HDMI-CEC 1.4b, table 27; CEC 2.0 adds a few).
/// </summary>
/// <remarks>
/// Codes without a named member still arrive, as their numeric value; use
/// <see cref="CecKeyExtensions.GetName"/> for the name from the CEC
/// specification, the same names the Go and Rust libraries use
/// (<c>Select</c>, <c>Up</c>, <c>RootMenu</c>, <c>0</c>…), or <c>Key(0x5b)</c>
/// for an unnamed code.
/// </remarks>
[SuppressMessage("Design", "CA1028:Enum storage should be Int32", Justification = "A UI command code is one byte on the wire.")]
[SuppressMessage("Naming", "CA1720:Identifier contains type name", Justification = "Names from the CEC specification.")]
public enum CecKey : byte
{
    /// <summary><c>Select</c> (0x00).</summary>
    Select = 0x00,
    /// <summary><c>Up</c> (0x01).</summary>
    Up = 0x01,
    /// <summary><c>Down</c> (0x02).</summary>
    Down = 0x02,
    /// <summary><c>Left</c> (0x03).</summary>
    Left = 0x03,
    /// <summary><c>Right</c> (0x04).</summary>
    Right = 0x04,
    /// <summary><c>RightUp</c> (0x05).</summary>
    RightUp = 0x05,
    /// <summary><c>RightDown</c> (0x06).</summary>
    RightDown = 0x06,
    /// <summary><c>LeftUp</c> (0x07).</summary>
    LeftUp = 0x07,
    /// <summary><c>LeftDown</c> (0x08).</summary>
    LeftDown = 0x08,
    /// <summary><c>RootMenu</c> (0x09).</summary>
    RootMenu = 0x09,
    /// <summary><c>SetupMenu</c> (0x0a).</summary>
    SetupMenu = 0x0a,
    /// <summary><c>ContentsMenu</c> (0x0b).</summary>
    ContentsMenu = 0x0b,
    /// <summary><c>FavoriteMenu</c> (0x0c).</summary>
    FavoriteMenu = 0x0c,
    /// <summary><c>Exit</c> (0x0d).</summary>
    Exit = 0x0d,
    /// <summary><c>MediaTopMenu</c> (0x10).</summary>
    MediaTopMenu = 0x10,
    /// <summary><c>MediaContextMenu</c> (0x11).</summary>
    MediaContextMenu = 0x11,
    /// <summary>
    /// libcec's name for 0x10, the same value as <see cref="MediaTopMenu"/>. A
    /// Toshiba TV sends its Top Menu button as a vendor command, which arrives
    /// as this key; <see cref="CecKeyExtensions.GetName"/> names it <c>MediaTopMenu</c>.
    /// </summary>
    TopMenu = MediaTopMenu,
    /// <summary>
    /// libcec's name for 0x11, the same value as <see cref="MediaContextMenu"/>.
    /// A Toshiba TV sends its DVD Menu button as a vendor command, which
    /// arrives as this key; <see cref="CecKeyExtensions.GetName"/> names it <c>MediaContextMenu</c>.
    /// </summary>
    DvdMenu = MediaContextMenu,
    /// <summary><c>NumberEntryMode</c> (0x1d).</summary>
    NumberEntryMode = 0x1d,
    /// <summary><c>Number11</c> (0x1e).</summary>
    Number11 = 0x1e,
    /// <summary><c>Number12</c> (0x1f).</summary>
    Number12 = 0x1f,
    /// <summary><c>0</c> (0x20).</summary>
    Digit0 = 0x20,
    /// <summary><c>1</c> (0x21).</summary>
    Digit1 = 0x21,
    /// <summary><c>2</c> (0x22).</summary>
    Digit2 = 0x22,
    /// <summary><c>3</c> (0x23).</summary>
    Digit3 = 0x23,
    /// <summary><c>4</c> (0x24).</summary>
    Digit4 = 0x24,
    /// <summary><c>5</c> (0x25).</summary>
    Digit5 = 0x25,
    /// <summary><c>6</c> (0x26).</summary>
    Digit6 = 0x26,
    /// <summary><c>7</c> (0x27).</summary>
    Digit7 = 0x27,
    /// <summary><c>8</c> (0x28).</summary>
    Digit8 = 0x28,
    /// <summary><c>9</c> (0x29).</summary>
    Digit9 = 0x29,
    /// <summary><c>Dot</c> (0x2a).</summary>
    Dot = 0x2a,
    /// <summary><c>Enter</c> (0x2b).</summary>
    Enter = 0x2b,
    /// <summary><c>Clear</c> (0x2c).</summary>
    Clear = 0x2c,
    /// <summary><c>NextFavorite</c> (0x2f).</summary>
    NextFavorite = 0x2f,
    /// <summary><c>ChannelUp</c> (0x30).</summary>
    ChannelUp = 0x30,
    /// <summary><c>ChannelDown</c> (0x31).</summary>
    ChannelDown = 0x31,
    /// <summary><c>PreviousChannel</c> (0x32).</summary>
    PreviousChannel = 0x32,
    /// <summary><c>SoundSelect</c> (0x33).</summary>
    SoundSelect = 0x33,
    /// <summary><c>InputSelect</c> (0x34).</summary>
    InputSelect = 0x34,
    /// <summary><c>DisplayInfo</c> (0x35).</summary>
    DisplayInfo = 0x35,
    /// <summary><c>Help</c> (0x36).</summary>
    Help = 0x36,
    /// <summary><c>PageUp</c> (0x37).</summary>
    PageUp = 0x37,
    /// <summary><c>PageDown</c> (0x38).</summary>
    PageDown = 0x38,
    /// <summary><c>Power</c> (0x40).</summary>
    Power = 0x40,
    /// <summary><c>VolumeUp</c> (0x41).</summary>
    VolumeUp = 0x41,
    /// <summary><c>VolumeDown</c> (0x42).</summary>
    VolumeDown = 0x42,
    /// <summary><c>Mute</c> (0x43).</summary>
    Mute = 0x43,
    /// <summary><c>Play</c> (0x44).</summary>
    Play = 0x44,
    /// <summary><c>Stop</c> (0x45).</summary>
    Stop = 0x45,
    /// <summary><c>Pause</c> (0x46).</summary>
    Pause = 0x46,
    /// <summary><c>Record</c> (0x47).</summary>
    Record = 0x47,
    /// <summary><c>Rewind</c> (0x48).</summary>
    Rewind = 0x48,
    /// <summary><c>FastForward</c> (0x49).</summary>
    FastForward = 0x49,
    /// <summary><c>Eject</c> (0x4a).</summary>
    Eject = 0x4a,
    /// <summary><c>Forward</c> (0x4b).</summary>
    Forward = 0x4b,
    /// <summary><c>Backward</c> (0x4c).</summary>
    Backward = 0x4c,
    /// <summary><c>StopRecord</c> (0x4d).</summary>
    StopRecord = 0x4d,
    /// <summary><c>PauseRecord</c> (0x4e).</summary>
    PauseRecord = 0x4e,
    /// <summary><c>Angle</c> (0x50).</summary>
    Angle = 0x50,
    /// <summary><c>SubPicture</c> (0x51).</summary>
    SubPicture = 0x51,
    /// <summary><c>VideoOnDemand</c> (0x52).</summary>
    VideoOnDemand = 0x52,
    /// <summary><c>EPG</c> (0x53).</summary>
    Epg = 0x53,
    /// <summary><c>TimerProgramming</c> (0x54).</summary>
    TimerProgramming = 0x54,
    /// <summary><c>InitialConfig</c> (0x55).</summary>
    InitialConfig = 0x55,
    /// <summary><c>SelectBroadcastType</c> (0x56).</summary>
    SelectBroadcast = 0x56,
    /// <summary><c>SelectSoundPresentation</c> (0x57).</summary>
    SelectSoundPres = 0x57,
    /// <summary><c>AudioDescription</c> (0x58).</summary>
    AudioDescription = 0x58,
    /// <summary><c>Internet</c> (0x59).</summary>
    Internet = 0x59,
    /// <summary><c>3DMode</c> (0x5a).</summary>
    ThreeDMode = 0x5a,
    /// <summary><c>PlayFunction</c> (0x60).</summary>
    PlayFunction = 0x60,
    /// <summary><c>PausePlayFunction</c> (0x61).</summary>
    PausePlay = 0x61,
    /// <summary><c>RecordFunction</c> (0x62).</summary>
    RecordFunction = 0x62,
    /// <summary><c>PauseRecordFunction</c> (0x63).</summary>
    PauseRecordFunc = 0x63,
    /// <summary><c>StopFunction</c> (0x64).</summary>
    StopFunction = 0x64,
    /// <summary><c>MuteFunction</c> (0x65).</summary>
    MuteFunction = 0x65,
    /// <summary><c>RestoreVolumeFunction</c> (0x66).</summary>
    RestoreVolume = 0x66,
    /// <summary><c>TuneFunction</c> (0x67).</summary>
    Tune = 0x67,
    /// <summary><c>SelectMediaFunction</c> (0x68).</summary>
    SelectMedia = 0x68,
    /// <summary><c>SelectAVInputFunction</c> (0x69).</summary>
    SelectAvInput = 0x69,
    /// <summary><c>SelectAudioInputFunction</c> (0x6a).</summary>
    SelectAudioInput = 0x6a,
    /// <summary><c>PowerToggleFunction</c> (0x6b).</summary>
    PowerToggle = 0x6b,
    /// <summary><c>PowerOffFunction</c> (0x6c).</summary>
    PowerOff = 0x6c,
    /// <summary><c>PowerOnFunction</c> (0x6d).</summary>
    PowerOn = 0x6d,
    /// <summary><c>Blue</c> (0x71).</summary>
    Blue = 0x71,
    /// <summary><c>Red</c> (0x72).</summary>
    Red = 0x72,
    /// <summary><c>Green</c> (0x73).</summary>
    Green = 0x73,
    /// <summary><c>Yellow</c> (0x74).</summary>
    Yellow = 0x74,
    /// <summary><c>F5</c> (0x75).</summary>
    F5 = 0x75,
    /// <summary><c>Data</c> (0x76).</summary>
    Data = 0x76,
    /// <summary><c>Back</c> (0x91).</summary>
    Back = 0x91,
}

/// <summary>Names for <see cref="CecKey"/> values.</summary>
public static class CecKeyExtensions
{
    /// <summary>
    /// The key's name from the CEC specification (<c>Select</c>, <c>RootMenu</c>,
    /// <c>0</c>, <c>SelectBroadcastType</c>…), or <c>Key(0x5b)</c> for a code
    /// without a name. These match the Go and Rust libraries.
    /// </summary>
    public static string GetName(this CecKey key) => TryGetName(key) ?? string.Create(CultureInfo.InvariantCulture, $"Key(0x{(byte)key:x2})");

    /// <summary>The key's name from the CEC specification, or null for a code without one.</summary>
    public static string? TryGetName(this CecKey key) => key switch
    {
        CecKey.Select => "Select",
        CecKey.Up => "Up",
        CecKey.Down => "Down",
        CecKey.Left => "Left",
        CecKey.Right => "Right",
        CecKey.RightUp => "RightUp",
        CecKey.RightDown => "RightDown",
        CecKey.LeftUp => "LeftUp",
        CecKey.LeftDown => "LeftDown",
        CecKey.RootMenu => "RootMenu",
        CecKey.SetupMenu => "SetupMenu",
        CecKey.ContentsMenu => "ContentsMenu",
        CecKey.FavoriteMenu => "FavoriteMenu",
        CecKey.Exit => "Exit",
        CecKey.MediaTopMenu => "MediaTopMenu",
        CecKey.MediaContextMenu => "MediaContextMenu",
        CecKey.NumberEntryMode => "NumberEntryMode",
        CecKey.Number11 => "Number11",
        CecKey.Number12 => "Number12",
        CecKey.Digit0 => "0",
        CecKey.Digit1 => "1",
        CecKey.Digit2 => "2",
        CecKey.Digit3 => "3",
        CecKey.Digit4 => "4",
        CecKey.Digit5 => "5",
        CecKey.Digit6 => "6",
        CecKey.Digit7 => "7",
        CecKey.Digit8 => "8",
        CecKey.Digit9 => "9",
        CecKey.Dot => "Dot",
        CecKey.Enter => "Enter",
        CecKey.Clear => "Clear",
        CecKey.NextFavorite => "NextFavorite",
        CecKey.ChannelUp => "ChannelUp",
        CecKey.ChannelDown => "ChannelDown",
        CecKey.PreviousChannel => "PreviousChannel",
        CecKey.SoundSelect => "SoundSelect",
        CecKey.InputSelect => "InputSelect",
        CecKey.DisplayInfo => "DisplayInfo",
        CecKey.Help => "Help",
        CecKey.PageUp => "PageUp",
        CecKey.PageDown => "PageDown",
        CecKey.Power => "Power",
        CecKey.VolumeUp => "VolumeUp",
        CecKey.VolumeDown => "VolumeDown",
        CecKey.Mute => "Mute",
        CecKey.Play => "Play",
        CecKey.Stop => "Stop",
        CecKey.Pause => "Pause",
        CecKey.Record => "Record",
        CecKey.Rewind => "Rewind",
        CecKey.FastForward => "FastForward",
        CecKey.Eject => "Eject",
        CecKey.Forward => "Forward",
        CecKey.Backward => "Backward",
        CecKey.StopRecord => "StopRecord",
        CecKey.PauseRecord => "PauseRecord",
        CecKey.Angle => "Angle",
        CecKey.SubPicture => "SubPicture",
        CecKey.VideoOnDemand => "VideoOnDemand",
        CecKey.Epg => "EPG",
        CecKey.TimerProgramming => "TimerProgramming",
        CecKey.InitialConfig => "InitialConfig",
        CecKey.SelectBroadcast => "SelectBroadcastType",
        CecKey.SelectSoundPres => "SelectSoundPresentation",
        CecKey.AudioDescription => "AudioDescription",
        CecKey.Internet => "Internet",
        CecKey.ThreeDMode => "3DMode",
        CecKey.PlayFunction => "PlayFunction",
        CecKey.PausePlay => "PausePlayFunction",
        CecKey.RecordFunction => "RecordFunction",
        CecKey.PauseRecordFunc => "PauseRecordFunction",
        CecKey.StopFunction => "StopFunction",
        CecKey.MuteFunction => "MuteFunction",
        CecKey.RestoreVolume => "RestoreVolumeFunction",
        CecKey.Tune => "TuneFunction",
        CecKey.SelectMedia => "SelectMediaFunction",
        CecKey.SelectAvInput => "SelectAVInputFunction",
        CecKey.SelectAudioInput => "SelectAudioInputFunction",
        CecKey.PowerToggle => "PowerToggleFunction",
        CecKey.PowerOff => "PowerOffFunction",
        CecKey.PowerOn => "PowerOnFunction",
        CecKey.Blue => "Blue",
        CecKey.Red => "Red",
        CecKey.Green => "Green",
        CecKey.Yellow => "Yellow",
        CecKey.F5 => "F5",
        CecKey.Data => "Data",
        CecKey.Back => "Back",
        _ => null,
    };

    /// <summary>Whether the code has a name (a member of <see cref="CecKey"/>).</summary>
    public static bool IsNamed(this CecKey key) => key.TryGetName() is not null;
}
