using System.Collections.Concurrent;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;

namespace CecPlayback.Tests;

/// <summary>An in-memory transport: tests feed it received items and read what the device sent.</summary>
internal class FakeTransport : ICecTransport
{
    private readonly Channel<CecReceived> _incoming = Channel.CreateUnbounded<CecReceived>();
    private readonly ConcurrentQueue<CecMessage> _sent = new();

    public CecState State { get; set; } = CecState.Disconnected;

    public Exception? TransmitError { get; set; }

    public bool Disposed { get; private set; }

    public virtual string? OsdName => null;

    public void Feed(CecReceived item) => _incoming.Writer.TryWrite(item);

    public void Fail(Exception e) => _incoming.Writer.TryComplete(e);

    /// <summary>Returns and clears what was sent so far.</summary>
    public List<CecMessage> Take()
    {
        var list = new List<CecMessage>();
        while (_sent.TryDequeue(out var m))
        {
            list.Add(m);
        }
        return list;
    }

    public async ValueTask<CecReceived> ReceiveAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Disposed, this);
        try
        {
            return await _incoming.Reader.ReadAsync(cancellationToken);
        }
        catch (ChannelClosedException e) when (e.InnerException is not null)
        {
            throw e.InnerException;
        }
    }

    public void Transmit(CecMessage message)
    {
        if (TransmitError is { } e)
        {
            throw e;
        }
        _sent.Enqueue(message);
    }

    public CecState GetState() => State;

    public void Dispose()
    {
        Disposed = true;
        _incoming.Writer.TryComplete(new ObjectDisposedException(nameof(FakeTransport)));
    }
}

/// <summary>A transport whose adapter answers &lt;Give OSD Name&gt; itself.</summary>
internal sealed class NamedTransport(string? name) : FakeTransport
{
    public override string? OsdName => name;
}

/// <summary>Records log entries.</summary>
internal sealed class ListLogger : ILogger
{
    private readonly ConcurrentQueue<(LogLevel Level, string Message)> _entries = new();

    public IReadOnlyList<(LogLevel Level, string Message)> Entries => [.. _entries];

    public IEnumerable<string> Warnings => Entries.Where(e => e.Level == LogLevel.Warning).Select(e => e.Message);

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        _entries.Enqueue((logLevel, formatter(state, exception)));
}

/// <summary>Collects a device's events from <see cref="CecDevice.EventRaised"/>.</summary>
internal sealed class EventLog
{
    private readonly Channel<CecEvent> _events = Channel.CreateUnbounded<CecEvent>();

    public EventLog(CecDevice device) => device.EventRaised += (_, e) => _events.Writer.TryWrite(e);

    /// <summary>Returns and clears the events so far.</summary>
    public List<CecEvent> Drain()
    {
        var list = new List<CecEvent>();
        while (_events.Reader.TryRead(out var e))
        {
            list.Add(e);
        }
        return list;
    }

    /// <summary>The next event, waiting up to <paramref name="timeout"/>.</summary>
    public CecEvent Next(TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
        try
        {
            return _events.Reader.ReadAsync(cts.Token).AsTask().GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
            throw new TimeoutException($"no event within {timeout}");
        }
    }

    /// <summary>Waits for <paramref name="want"/>, skipping other events.</summary>
    public void Expect(CecEvent want, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        var skipped = new List<CecEvent>();
        while (true)
        {
            var left = deadline - DateTime.UtcNow;
            if (left <= TimeSpan.Zero)
            {
                throw new TimeoutException($"no {want} within {timeout}; saw [{string.Join(", ", skipped)}]");
            }
            CecEvent e;
            try
            {
                e = Next(left);
            }
            catch (TimeoutException)
            {
                throw new TimeoutException($"no {want} within {timeout}; saw [{string.Join(", ", skipped)}]");
            }
            if (e == want)
            {
                return;
            }
            skipped.Add(e);
        }
    }
}
