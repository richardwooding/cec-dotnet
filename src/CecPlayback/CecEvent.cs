namespace CecPlayback;

/// <summary>What a <see cref="CecEvent"/> reports.</summary>
public enum CecEventKind
{
    /// <summary>A remote key went down or up: the event is a <see cref="CecKeyEvent"/>.</summary>
    Key,
    /// <summary>This device became the active source.</summary>
    ActiveSource,
    /// <summary>Another device became the active source.</summary>
    InactiveSource,
    /// <summary>The TV (directly or by broadcast) asked devices to go to standby.</summary>
    Standby,
    /// <summary>A sink with a valid physical address is present and a logical address is claimed.</summary>
    Connected,
    /// <summary>The sink went away or the logical address was lost.</summary>
    Disconnected,
}

/// <summary>
/// Something that happened to a <see cref="CecDevice"/>. Key presses and
/// releases are <see cref="CecKeyEvent"/>s; the other kinds are the shared
/// instances such as <see cref="Connected"/>, so they compare equal.
/// </summary>
/// <example>
/// <code>
/// switch (ev)
/// {
///     case CecKeyEvent { Pressed: true } key:
///         Console.WriteLine($"pressed {key.Key.GetName()}");
///         break;
///     case { Kind: CecEventKind.Standby }:
///         Console.WriteLine("the TV went to standby");
///         break;
/// }
/// </code>
/// </example>
public record CecEvent
{
    private protected CecEvent(CecEventKind kind) => Kind = kind;

    /// <summary>What happened.</summary>
    public CecEventKind Kind { get; }

    /// <summary>This device became the active source.</summary>
    public static CecEvent ActiveSource { get; } = new(CecEventKind.ActiveSource);

    /// <summary>Another device became the active source.</summary>
    public static CecEvent InactiveSource { get; } = new(CecEventKind.InactiveSource);

    /// <summary>The TV asked devices to go to standby.</summary>
    public static CecEvent Standby { get; } = new(CecEventKind.Standby);

    /// <summary>A sink is present and a logical address is claimed.</summary>
    public static CecEvent Connected { get; } = new(CecEventKind.Connected);

    /// <summary>The sink went away or the logical address was lost.</summary>
    public static CecEvent Disconnected { get; } = new(CecEventKind.Disconnected);

    /// <summary>The kind, e.g. <c>Connected</c>.</summary>
    public override string ToString() => Kind.ToString();
}

/// <summary>
/// A remote-control key went down (<see cref="Pressed"/> true) or up. Every
/// press is followed by a release, even if the TV sends another key first.
/// </summary>
/// <param name="Key">The key; codes without a name are kept as their value.</param>
/// <param name="Pressed">True for a press, false for a release.</param>
public sealed record CecKeyEvent(CecKey Key, bool Pressed) : CecEvent(CecEventKind.Key)
{
    /// <summary>E.g. <c>Key Up pressed</c>.</summary>
    public override string ToString() => $"Key {Key.GetName()} {(Pressed ? "pressed" : "released")}";
}
