namespace CecPlayback;

/// <summary>Configures a <see cref="CecDevice"/>.</summary>
public sealed record CecDeviceOptions
{
    /// <summary>
    /// The name the TV shows for this device, for transports that have no
    /// name of their own. At most 14 bytes of UTF-8; longer names are cut on a
    /// character boundary. CEC expects ASCII, so other characters may not display.
    /// </summary>
    /// <remarks>
    /// Leave it null with a <see cref="CecAdapter"/>: the kernel answers the
    /// TV's &lt;Give OSD Name&gt; with the name given to
    /// <see cref="CecAdapter.Open"/>, and the device takes that name from the
    /// transport (<see cref="ICecTransport.OsdName"/>). If both are set and
    /// differ, the transport's name wins, since it is the one the TV sees, and
    /// the device logs a warning. With a transport that has no name of its
    /// own, the device answers &lt;Give OSD Name&gt; with this name, or
    /// <c>Linux</c> if it is empty.
    /// </remarks>
    public string? OsdName { get; init; }

    /// <summary>
    /// Power the TV on and switch it to this input whenever a sink is
    /// connected (One Touch Play).
    /// </summary>
    public bool WakeTv { get; init; }

    /// <summary>
    /// How many events each <see cref="CecDevice.ReadEventsAsync"/> reader
    /// buffers before further events are dropped (with a warning). Default 64.
    /// </summary>
    public int EventBufferCapacity { get; init; } = 64;

    /// <summary>
    /// Where <see cref="CecDevice.VolumeUp"/>, <see cref="CecDevice.VolumeDown"/>
    /// and <see cref="CecDevice.Mute"/> send their keys. Default
    /// <see cref="CecPlayback.VolumeTarget.Auto"/>: the audio system if one has
    /// been seen on the bus, otherwise the TV.
    /// </summary>
    public VolumeTarget VolumeTarget { get; init; }
}

/// <summary>Where a <see cref="CecDevice"/> sends volume keys.</summary>
public enum VolumeTarget
{
    /// <summary>
    /// The audio system (logical address 5) if the device has seen one on the
    /// bus (<see cref="CecDevice.AudioSystemPresent"/>), otherwise the TV.
    /// </summary>
    Auto = 0,
    /// <summary>Always the TV (logical address 0).</summary>
    Tv = 1,
    /// <summary>Always the audio system (logical address 5).</summary>
    AudioSystem = 2,
}
