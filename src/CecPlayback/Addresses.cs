using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace CecPlayback;

/// <summary>A CEC logical address (0–15).</summary>
[SuppressMessage("Design", "CA1028:Enum storage should be Int32", Justification = "A CEC logical address is a 4-bit value on the wire.")]
[SuppressMessage("Design", "CA1069:Enums values should not be duplicated", Justification = "15 is Unregistered as an initiator and Broadcast as a destination.")]
public enum LogicalAddress : byte
{
    /// <summary>The TV.</summary>
    Tv = 0,
    /// <summary>Recording device 1.</summary>
    Recorder1 = 1,
    /// <summary>Recording device 2.</summary>
    Recorder2 = 2,
    /// <summary>Tuner 1.</summary>
    Tuner1 = 3,
    /// <summary>Playback device 1: the address a playback device tries first.</summary>
    Playback1 = 4,
    /// <summary>Audio system.</summary>
    AudioSystem = 5,
    /// <summary>Tuner 2.</summary>
    Tuner2 = 6,
    /// <summary>Tuner 3.</summary>
    Tuner3 = 7,
    /// <summary>Playback device 2.</summary>
    Playback2 = 8,
    /// <summary>Recording device 3.</summary>
    Recorder3 = 9,
    /// <summary>Tuner 4.</summary>
    Tuner4 = 10,
    /// <summary>Playback device 3.</summary>
    Playback3 = 11,
    /// <summary>Backup 1.</summary>
    Backup1 = 12,
    /// <summary>Backup 2.</summary>
    Backup2 = 13,
    /// <summary>Specific use.</summary>
    Specific = 14,
    /// <summary>A device that has not claimed an address (as an initiator). Same value as <see cref="Broadcast"/>.</summary>
    Unregistered = 15,
    /// <summary>Every device (as a destination). Same value as <see cref="Unregistered"/>.</summary>
    Broadcast = 15,
}

/// <summary>A CEC physical address such as 1.0.0.0, encoded as <c>0x1000</c>.</summary>
/// <param name="Value">The address as a 16-bit number, one nibble per level.</param>
public readonly record struct PhysicalAddress(ushort Value) : ISpanFormattable
{
    /// <summary>Reported while no HDMI sink is connected (f.f.f.f).</summary>
    public static PhysicalAddress Invalid { get; } = new(0xffff);

    /// <summary>Whether this is <see cref="Invalid"/>.</summary>
    public bool IsInvalid => Value == 0xffff;

    /// <summary>Reads an address from the first two operands of a message (big-endian).</summary>
    /// <returns>False if there are fewer than two.</returns>
    public static bool TryRead(ReadOnlySpan<byte> operands, out PhysicalAddress address)
    {
        if (operands.Length < 2)
        {
            address = default;
            return false;
        }
        address = new PhysicalAddress((ushort)((operands[0] << 8) | operands[1]));
        return true;
    }

    /// <summary>The address as two message operands (big-endian).</summary>
    public byte[] ToOperands() => [(byte)(Value >> 8), (byte)Value];

    /// <summary>Parses dotted notation such as <c>1.0.0.0</c>.</summary>
    /// <exception cref="FormatException">Not four hexadecimal digits separated by dots.</exception>
    public static PhysicalAddress Parse(string s)
    {
        ArgumentNullException.ThrowIfNull(s);
        var parts = s.Split('.');
        if (parts.Length != 4)
        {
            throw new FormatException($"Not a physical address: \"{s}\".");
        }
        var v = 0;
        foreach (var part in parts)
        {
            if (part.Length != 1 || !int.TryParse(part, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var nibble))
            {
                throw new FormatException($"Not a physical address: \"{s}\".");
            }
            v = (v << 4) | nibble;
        }
        return new PhysicalAddress((ushort)v);
    }

    /// <summary>Dotted notation, e.g. <c>1.0.0.0</c>.</summary>
    public override string ToString() => ToString(null, null);

    /// <inheritdoc/>
    public string ToString(string? format, IFormatProvider? formatProvider) =>
        string.Create(CultureInfo.InvariantCulture, $"{Value >> 12:x}.{(Value >> 8) & 0xf:x}.{(Value >> 4) & 0xf:x}.{Value & 0xf:x}");

    /// <inheritdoc/>
    public bool TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format, IFormatProvider? provider) =>
        destination.TryWrite(CultureInfo.InvariantCulture, $"{Value >> 12:x}.{(Value >> 8) & 0xf:x}.{(Value >> 4) & 0xf:x}.{Value & 0xf:x}", out charsWritten);
}

/// <summary>An adapter's address state.</summary>
/// <param name="Physical">The physical address; <see cref="PhysicalAddress.Invalid"/> while no sink is connected.</param>
/// <param name="Logical">The logical address; <see cref="LogicalAddress.Unregistered"/> while none is claimed.</param>
public readonly record struct CecState(PhysicalAddress Physical, LogicalAddress Logical)
{
    /// <summary>No sink connected and no address claimed.</summary>
    public static CecState Disconnected { get; } = new(PhysicalAddress.Invalid, LogicalAddress.Unregistered);

    /// <summary>Whether a sink with a valid physical address is present and a logical address is claimed.</summary>
    public bool IsConnected => !Physical.IsInvalid && Logical != LogicalAddress.Unregistered;

    /// <inheritdoc/>
    public override string ToString() => $"{Physical} logical {(byte)Logical}";
}
