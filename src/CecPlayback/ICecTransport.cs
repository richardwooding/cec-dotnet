namespace CecPlayback;

/// <summary>
/// A configured CEC adapter: <see cref="CecAdapter"/> on Linux, or your own
/// implementation (for example in tests).
/// </summary>
/// <remarks>
/// <see cref="Transmit"/> and <see cref="GetState"/> may be called from any
/// thread while a <see cref="ReceiveAsync"/> is pending, for example by
/// <see cref="CecDevice.OneTouchPlay"/>.
/// </remarks>
public interface ICecTransport : IDisposable
{
    /// <summary>Waits for a message from the bus or a change of the adapter's addresses.</summary>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    /// <exception cref="ObjectDisposedException">The transport was disposed, before or during the wait.</exception>
    ValueTask<CecReceived> ReceiveAsync(CancellationToken cancellationToken = default);

    /// <summary>Sends a message.</summary>
    void Transmit(CecMessage message);

    /// <summary>The current addresses.</summary>
    CecState GetState();

    /// <summary>
    /// The OSD name the adapter itself answers &lt;Give OSD Name&gt; with, if
    /// it does (the kernel does for <see cref="CecAdapter"/>). A
    /// <see cref="CecDevice"/> uses it in preference to
    /// <see cref="CecDeviceOptions.OsdName"/>, since it is the name the TV sees.
    /// The default is null: the device answers the query itself.
    /// </summary>
    string? OsdName => null;
}

/// <summary>Something an <see cref="ICecTransport"/> received: a <see cref="CecMessageReceived"/> or a <see cref="CecStateChanged"/>.</summary>
public abstract record CecReceived
{
    private protected CecReceived()
    {
    }
}

/// <summary>A message from the bus.</summary>
/// <param name="Message">The message.</param>
public sealed record CecMessageReceived(CecMessage Message) : CecReceived;

/// <summary>The adapter's addresses changed.</summary>
/// <param name="State">The new addresses.</param>
public sealed record CecStateChanged(CecState State) : CecReceived;
