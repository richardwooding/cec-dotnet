// Prints the keys pressed on the TV's remote control.
//
//   dotnet run --project examples/Remote -- --wake
//   dotnet publish examples/Remote -r linux-arm64   # NativeAOT, on a Linux arm64 machine
//
// The user running it needs read/write access to the CEC device (on
// Raspberry Pi OS, membership of the "video" group).

using CecPlayback;

var dev = "/dev/cec0";
var name = ".NET remote";
var wake = false;
for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--dev" when i + 1 < args.Length:
            dev = args[++i];
            break;
        case "--name" when i + 1 < args.Length:
            name = args[++i];
            break;
        case "--wake":
            wake = true;
            break;
        default:
            Console.Error.WriteLine("usage: Remote [--dev /dev/cec0] [--name \"name shown on the TV\" (max 14 bytes)] [--wake]");
            return args[i] is "-h" or "--help" ? 0 : 2;
    }
}

if (!OperatingSystem.IsLinux())
{
    Console.Error.WriteLine("Remote needs Linux and a CEC device (/dev/cecN).");
    return 1;
}

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};

CecAdapter adapter;
try
{
    adapter = CecAdapter.Open(dev, name);
}
catch (Exception e) when (e is IOException or UnauthorizedAccessException)
{
    Console.Error.WriteLine(e.Message);
    return 1;
}

await using (adapter)
{
    var device = new CecDevice(adapter, new CecDeviceOptions { WakeTv = wake });
    var run = device.RunAsync(cts.Token);

    Console.WriteLine($"Showing as \"{device.OsdName}\". Press keys on the TV remote (Ctrl-C to stop).");
    try
    {
        await foreach (var ev in device.ReadEventsAsync(cts.Token))
        {
            Console.WriteLine(ev switch
            {
                CecKeyEvent { Pressed: true } k => $"down {k.Key.GetName()}",
                CecKeyEvent k => $"up   {k.Key.GetName()}",
                _ => ev.Kind.ToString(),
            });
        }
    }
    catch (OperationCanceledException)
    {
    }
    catch (CecException e)
    {
        Console.Error.WriteLine(e.Message);
        return 1;
    }
    await run;
}
return 0;
