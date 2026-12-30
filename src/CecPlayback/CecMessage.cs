using System.Globalization;
using System.Text;

namespace CecPlayback;

/// <summary>
/// One CEC frame: a header (initiator and destination), an optional opcode and
/// up to 14 operand bytes. A message without an opcode is a poll.
/// </summary>
/// <remarks>Immutable; equality compares the addresses, the opcode and the operand bytes.</remarks>
public sealed class CecMessage : IEquatable<CecMessage>
{
    /// <summary>The longest frame in bytes: header, opcode and 14 operands.</summary>
    public const int MaxLength = 16;

    /// <summary>The most operands a message can carry.</summary>
    public const int MaxOperands = MaxLength - 2;

    private readonly byte[] _operands;

    /// <summary>A message with an opcode.</summary>
    /// <exception cref="ArgumentOutOfRangeException">An address above 15, or more than <see cref="MaxOperands"/> operands.</exception>
    public CecMessage(LogicalAddress initiator, LogicalAddress destination, Opcode opcode, params ReadOnlySpan<byte> operands)
        : this(initiator, destination, (Opcode?)opcode, operands)
    {
    }

    private CecMessage(LogicalAddress initiator, LogicalAddress destination, Opcode? opcode, ReadOnlySpan<byte> operands)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((byte)initiator, (byte)15, nameof(initiator));
        ArgumentOutOfRangeException.ThrowIfGreaterThan((byte)destination, (byte)15, nameof(destination));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(operands.Length, MaxOperands, nameof(operands));
        Initiator = initiator;
        Destination = destination;
        Opcode = opcode;
        _operands = operands.ToArray();
    }

    /// <summary>A poll: a header with no opcode, used to check whether an address is taken.</summary>
    public static CecMessage Poll(LogicalAddress initiator, LogicalAddress destination) =>
        new(initiator, destination, null, []);

    /// <summary>The sender.</summary>
    public LogicalAddress Initiator { get; }

    /// <summary>The recipient, or <see cref="LogicalAddress.Broadcast"/>.</summary>
    public LogicalAddress Destination { get; }

    /// <summary>The opcode, or null for a poll.</summary>
    public Opcode? Opcode { get; }

    /// <summary>The operand bytes after the opcode.</summary>
    public ReadOnlySpan<byte> Operands => _operands;

    /// <summary>Whether the message is addressed to every device.</summary>
    public bool IsBroadcast => Destination == LogicalAddress.Broadcast;

    /// <summary>Whether this is a poll (no opcode).</summary>
    public bool IsPoll => Opcode is null;

    /// <summary>The length of the encoded frame in bytes.</summary>
    public int EncodedLength => Opcode is null ? 1 : 2 + _operands.Length;

    /// <summary>Serialises the message to wire bytes.</summary>
    public byte[] Encode()
    {
        var b = new byte[EncodedLength];
        Encode(b);
        return b;
    }

    /// <summary>Serialises the message into <paramref name="destination"/>.</summary>
    /// <returns>The number of bytes written.</returns>
    /// <exception cref="ArgumentException"><paramref name="destination"/> is shorter than <see cref="EncodedLength"/>.</exception>
    public int Encode(Span<byte> destination)
    {
        if (destination.Length < EncodedLength)
        {
            throw new ArgumentException($"Need {EncodedLength} bytes.", nameof(destination));
        }
        destination[0] = (byte)(((byte)Initiator << 4) | (byte)Destination);
        if (Opcode is not { } op)
        {
            return 1;
        }
        destination[1] = (byte)op;
        _operands.CopyTo(destination[2..]);
        return EncodedLength;
    }

    /// <summary>Parses wire bytes.</summary>
    /// <exception cref="FormatException">Empty, or longer than <see cref="MaxLength"/>.</exception>
    public static CecMessage Decode(ReadOnlySpan<byte> frame) =>
        TryDecode(frame, out var m)
            ? m
            : throw new FormatException(frame.IsEmpty ? "Empty CEC message." : $"CEC message too long ({frame.Length} bytes).");

    /// <summary>Parses wire bytes.</summary>
    /// <returns>False if <paramref name="frame"/> is empty or longer than <see cref="MaxLength"/>.</returns>
    public static bool TryDecode(ReadOnlySpan<byte> frame, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out CecMessage? message)
    {
        if (frame.IsEmpty || frame.Length > MaxLength)
        {
            message = null;
            return false;
        }
        var from = (LogicalAddress)(frame[0] >> 4);
        var to = (LogicalAddress)(frame[0] & 0xf);
        message = frame.Length == 1
            ? Poll(from, to)
            : new CecMessage(from, to, (Opcode)frame[1], frame[2..]);
        return true;
    }

    /// <inheritdoc/>
    public bool Equals(CecMessage? other) =>
        other is not null
        && Initiator == other.Initiator
        && Destination == other.Destination
        && Opcode == other.Opcode
        && _operands.AsSpan().SequenceEqual(other._operands);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => Equals(obj as CecMessage);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var h = new HashCode();
        h.Add(Initiator);
        h.Add(Destination);
        h.Add(Opcode);
        h.AddBytes(_operands);
        return h.ToHashCode();
    }

    /// <summary>Equality.</summary>
    public static bool operator ==(CecMessage? left, CecMessage? right) => left?.Equals(right) ?? right is null;

    /// <summary>Inequality.</summary>
    public static bool operator !=(CecMessage? left, CecMessage? right) => !(left == right);

    /// <summary>For logs, e.g. <c>4->F ActiveSource 10 00</c> or <c>4->0 poll</c>.</summary>
    public override string ToString()
    {
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"{(byte)Initiator:X}->{(byte)Destination:X}");
        if (Opcode is not { } op)
        {
            return sb.Append(" poll").ToString();
        }
        sb.Append(' ');
        if (Enum.IsDefined(op))
        {
            sb.Append(op.ToString());
        }
        else
        {
            sb.Append(CultureInfo.InvariantCulture, $"op=0x{(byte)op:x2}");
        }
        foreach (var b in _operands)
        {
            sb.Append(CultureInfo.InvariantCulture, $" {b:x2}");
        }
        return sb.ToString();
    }
}
