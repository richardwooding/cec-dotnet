# CecPlayback

[![CI](https://github.com/richardwooding/cec-dotnet/actions/workflows/ci.yml/badge.svg)](https://github.com/richardwooding/cec-dotnet/actions/workflows/ci.yml)
[![vivid](https://github.com/richardwooding/cec-dotnet/actions/workflows/vivid.yml/badge.svg)](https://github.com/richardwooding/cec-dotnet/actions/workflows/vivid.yml)
[![NuGet](https://img.shields.io/nuget/v/CecPlayback.svg)](https://www.nuget.org/packages/CecPlayback)

A small HDMI-CEC playback device for Linux, in pure managed C#: no libcec
and no native library of its own. It drives the kernel's CEC framework
(`/dev/cecN`) with ioctls through source-generated P/Invoke into libc, so
it is trimming- and NativeAOT-compatible and works with any adapter that has
a kernel driver: the Raspberry Pi's HDMI ports, other single-board
computers, and Pulse-Eight USB adapters (`pulse8-cec`).

It is a port of the Go library [cec](https://github.com/richardwooding/cec)
(v0.1.2), with the same behaviour as its Rust and Python siblings. The
other .NET CEC packages (LibCecSharp, AleRoe.CecSharp) wrap libcec.

```sh
dotnet add package CecPlayback
```

## What it does

A `CecDevice` claims a playback logical address and handles what a media
player needs:

- **Remote keys:** the TV forwards its remote's buttons; you get a press and
  a release event for each, as a `CecKey` (`Select`, `Up`, `RootMenu`,
  `Back`, `Play`…). Codes without a name arrive as their value. Samsung TVs
  send some buttons, Return among them, as vendor remote buttons; those
  arrive as keys too, as do a few other brands' quirks (see
  [TV brands](#tv-brands)).
- **One Touch Play:** wake the TV and switch it to your input, on demand
  (`OneTouchPlay()`) or automatically when the TV is connected
  (`CecDeviceOptions.WakeTv`).
- **Standby:** put the TV to sleep (`StandbyTv()`), and get a `Standby`
  event when the TV goes to standby.
- **Volume:** turn the volume up or down or toggle mute (`VolumeUp()`,
  `VolumeDown()`, `Mute()`) on the TV, or on an audio system if there is
  one. See [Volume](#volume).
- **Active source:** `ActiveSource` / `InactiveSource` events when the TV
  switches to or away from your input; `IsActive` reports the current state.
- **Connection:** `Connected` / `Disconnected` events as the HDMI link comes
  and goes (the TV is turned off and on, the cable is replugged).
- Answers the TV's queries: OSD name (the name the TV shows for your
  device), power status and menu status, and feature-aborts the rest.

It isn't a full libcec replacement: no recording devices, tuners or bus
scanning. Audio-system support is limited to sending volume keys: no System
Audio Mode control, no audio status or volume level, no ARC.

## Example

```csharp
using CecPlayback;

await using var adapter = CecAdapter.Open("/dev/cec0", "Living room");
var device = new CecDevice(adapter, new CecDeviceOptions { WakeTv = true });

using var cts = new CancellationTokenSource();
var run = device.RunAsync(cts.Token);

await foreach (var ev in device.ReadEventsAsync(cts.Token))
{
    switch (ev)
    {
        case CecKeyEvent { Pressed: true } key:
            Console.WriteLine($"pressed {key.Key.GetName()}");
            break;
        case { Kind: CecEventKind.Standby }:
            Console.WriteLine("the TV went to standby");
            break;
    }
}
```

Events come two ways; use either or both:

- `ReadEventsAsync()` is an `IAsyncEnumerable<CecEvent>` backed by a
  bounded channel per reader. It ends when `RunAsync` ends (rethrowing its
  error if it failed). A reader that falls more than
  `CecDeviceOptions.EventBufferCapacity` (64) events behind loses the newer
  ones, with a logged warning.
- `EventRaised` is a standard .NET event, raised synchronously on the thread
  that produced the event: `RunAsync`'s for received messages, the caller's
  for `OneTouchPlay()`.

`RunAsync` completes normally when its token is cancelled or the adapter is
disposed, and throws `CecException` if the device fails. Disposing the
adapter from any thread stops it at once: an eventfd wakes the receive
thread's `poll`. Pass an `ILogger` (Microsoft.Extensions.Logging) to
`CecAdapter.Open` and `CecDevice` to see what they do.

### The OSD name

The name passed to `CecAdapter.Open` (at most 14 bytes of UTF-8, cut on a
character boundary; default `Linux`) is the name the TV shows: the kernel
answers the TV's `<Give OSD Name>` with it, and the `CecDevice` takes it
from the adapter, so you give it once. `CecDeviceOptions.OsdName` is for
your own `ICecTransport`s; if you set it to something else with a
`CecAdapter`, the adapter's name still wins and the device logs a warning.
An empty name claims `Linux`, because with an empty name the kernel would
feature-abort `<Give OSD Name>`.

### Volume

`VolumeUp()`, `VolumeDown()` and `Mute()` each send `<User Control
Pressed>` with the key (Volume Up, Volume Down, Mute) followed by `<User
Control Released>`, as a remote does. Mute is a toggle; there is no separate
unmute, and the device can't tell whether the sound is muted.

Where the keys go depends on `CecDeviceOptions.VolumeTarget`:

- `VolumeTarget.Auto` (the default): to the audio system (logical address
  5) if the device has seen one, otherwise to the TV (address 0). The CEC
  specification sends volume keys to the audio system when there is one; a
  TV with a soundbar on ARC usually passes them on itself.
- `VolumeTarget.Tv`: always to the TV.
- `VolumeTarget.AudioSystem`: always to the audio system.

The device counts an audio system as present once it receives any message
from address 5, such as its `<Report Physical Address>`, `<Set System Audio
Mode>` or `<Active Source>` broadcasts. Each time it connects it also sends
`<Give System Audio Mode Status>` to address 5, so a soundbar that is
already on announces itself with its reply. Unplugging (no physical address)
forgets it. `AudioSystemPresent` reports what the device currently believes.

Like `OneTouchPlay()` and `StandbyTv()`, these send without waiting: a
failed transmit is logged, not thrown, and nothing confirms the TV or
soundbar acted on the key.

**Caveat:** this follows the CEC specification and is tested against
vivid's virtual adapters, but it hasn't been tried with a real TV or
soundbar yet. TVs and soundbars differ in which of these messages they
accept, so if volume doesn't change, try the other `VolumeTarget`.
Reports are welcome.

### Which HDMI port?

A board can have more than one HDMI port, each with its own CEC device (a
Raspberry Pi 4 has `/dev/cec0` and `/dev/cec1`).
`CecAdapter.ReadPhysicalAddress(path)` reads a device's physical address
without claiming anything or sending on the bus; it is
`PhysicalAddress.Invalid` (f.f.f.f) when no TV is connected to that port:

```csharp
foreach (var path in Directory.GetFiles("/dev", "cec*"))
{
    try
    {
        if (CecAdapter.ReadPhysicalAddress(path) is { IsInvalid: false } pa)
        {
            Console.WriteLine($"the TV is on {path} at {pa}");
        }
    }
    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
    {
        // Not readable, or not a CEC adapter: skip it.
    }
}
```

It throws what `CecAdapter.Open` throws when the node can't be opened
(`FileNotFoundException`, `UnauthorizedAccessException`, or a `CecException`
with the errno), and a `CecException` starting `cec: read physical address:`
when the ioctl fails, for example on a node that isn't a CEC adapter.
The Go library's version of this was checked on a Raspberry Pi 4 with the TV
on the second port; this port is tested against vivid.

### TV brands

Some TVs send remote keys, or expect a handshake, in their own
vendor-specific way. The `CecDevice` asks the TV for its vendor ID each time
it connects (`TvVendorId` reports it, as `CecVendor.LG`,
`CecVendor.Samsung` and so on, or null until the TV answers) and handles
these, following [libcec](https://github.com/Pulse-Eight/libcec)'s vendor
handlers, as the Go library does:

| TV | What the `CecDevice` does | Automatic? |
| --- | --- | --- |
| Samsung (Anynet+) | Reads `<Vendor Remote Button Down/Up>` as key presses and releases: Return arrives as `CecKey.Back`. | Yes |
| Toshiba | Reads the Top Menu and DVD Menu buttons, which arrive as vendor commands, as `CecKey.TopMenu` and `CecKey.DvdMenu` (libcec's names for `MediaTopMenu` and `MediaContextMenu`, which `GetName()` still reports). | Yes |
| Philips | The TV repeats a held key's press without a release, and some keys (Info) keep repeating after one press. For navigation, number, colour and Exit keys a repeat becomes a release and a new press; repeats of other keys are dropped. | Yes, when the TV reports Philips |
| LG (SimpLink) | Answers the SimpLink handshake: init, connect and power-status requests. When the TV asks to power the device on, it becomes the active source. | When the TV reports LG; the TV may only start SimpLink with `MatchTvVendor` |
| Panasonic | Answers the TV's request, and its power-up broadcast, with the capabilities that enable more buttons on its remote. | When the TV reports Panasonic; may need `MatchTvVendor` |

`CecDeviceOptions.MatchTvVendor` (off by default) makes the device claim the
TV's vendor ID for an LG, Panasonic, Toshiba or Philips TV, as libcec does:
some of these only start their handshakes with a device of their own brand.
The adapter drops and re-claims its logical address to do so
(`CecAdapter.SetVendorId`), which the `CecDevice` doesn't report as a
disconnect; vivid can hand out the next playback address (8 instead of 4) on
that claim. A custom `ICecTransport` needs to implement `ICecVendorIdSetter`
for the option to work; without it the device logs a warning.

Other TVs are unaffected: without the TV reporting that vendor, these vendor
commands are ignored as before.

**Caveat:** only Samsung has been tried with a real TV, and that was with
the Go library. The others follow libcec's handlers, and this port has been
tested only against vivid, so reports are welcome. Compared with libcec this
is simpler: an LG power-on claims the active source at once instead of after
3 s, the device always reports its power as on (libcec sometimes says
standby or "turning on" to an LG), and libcec's timers and power-state
tracking for these brands are left out.

### The remote example

[`examples/Remote`](examples/Remote) prints the keys you press:

```sh
dotnet run --project examples/Remote -- --wake --name "Living room"
```

## Requirements

- .NET 10.
- Linux with the CEC framework (`CONFIG_CEC_CORE`, present in Raspberry Pi
  OS and most distribution kernels) and a CEC device node, usually
  `/dev/cec0`. On a Raspberry Pi 4 or 5 that's the HDMI port nearest the
  power socket. Tested on linux-arm64; linux-arm and linux-x64 use the same
  ABI.
- Read/write access to the device: on Raspberry Pi OS, membership of the
  `video` group.
- Nothing else may hold the adapter in exclusive mode: stop `cec-client`,
  Kodi or other CEC software first.

On macOS and Windows `CecAdapter.Open` throws `PlatformNotSupportedException`
(it is marked `[SupportedOSPlatform("linux")]`, so the platform analyzer
reminds you to guard it with `OperatingSystem.IsLinux()`). The message types
and `CecDevice` work everywhere, so you can test your code with your own
`ICecTransport`.

The adapter keeps an identical existing configuration: if the kernel already
has the adapter configured exactly as `Open` would (by an earlier run, say),
the claimed address is kept rather than dropped and claimed again, since a
reclaim straight after dropping an address can land on a different one.

## NativeAOT

The library is marked `IsAotCompatible` and has no reflection or runtime
code generation: P/Invoke uses `[LibraryImport]` and the kernel structs are
blittable. To build a single native executable for a Raspberry Pi, publish
with `PublishAot` on a Linux arm64 machine (NativeAOT does not cross-compile
between operating systems):

```sh
dotnet publish examples/Remote -c Release -r linux-arm64
scp examples/Remote/bin/Release/net10.0/linux-arm64/publish/Remote pi.local: && ssh pi.local ./Remote --wake
```

Without NativeAOT, `dotnet publish -r linux-arm64 --self-contained` works
from any OS.

## Testing against vivid

The unit tests run anywhere (`dotnet test`). Integration tests drive real
kernel CEC adapters provided by `vivid`, the kernel's virtual video test
driver: it emulates an HDMI input (playing the TV) wired to an HDMI output
(playing your device), each with a CEC adapter on a shared virtual bus. A
test-only TV emulator claims logical address 0 on the input's adapter with
raw ioctls and exchanges real CEC frames with a `CecDevice` on the output's
adapter: address claims, OSD name, power and menu status queries, remote
keys, active source and routing, standby, One Touch Play, volume keys
(including an audio system on the same bus), the TV-brand quirks (with the
TV claiming a vendor ID), feature aborts,
unplugging and replugging the cable, and disposing the adapter while it is
receiving.

They run only when the device nodes are given, and skip otherwise:

| Variable | Meaning |
| --- | --- |
| `CEC_TEST_TV` | CEC node of the vivid HDMI input, e.g. `/dev/cec0` |
| `CEC_TEST_PLAYBACK` | CEC node of the vivid HDMI output, e.g. `/dev/cec1` |
| `CEC_TEST_VIDEO` | vivid capture node, for the hotplug tests, e.g. `/dev/video0` (optional) |
| `CEC_TEST_CONNECT` | value of its `hdmi_000_0_is_connected_to` control that plugs the input into the output, e.g. `2` (optional) |
| `CEC_TEST_REQUIRE` | fail instead of skipping when the nodes are not given (CI) |

On a Linux machine (vivid ships with most distribution kernels; on Ubuntu up
to 24.04 install `linux-modules-extra-$(uname -r)`, and you also need
`v4l-utils`):

```sh
eval "$(scripts/vivid-setup.sh)"   # modprobe vivid, connect, print the variables
dotnet test --project tests/CecPlayback.Tests/CecPlayback.Tests.csproj --filter-trait Category=Vivid
```

The script makes the vivid device nodes world-writable, so use a test
machine or VM. To run the tests in a container instead, for example from
macOS against a `podman machine` VM with vivid loaded, pass the same
variables to `scripts/test-vivid.sh`, which runs `dotnet test` in the
`mcr.microsoft.com/dotnet/sdk:10.0` container with the device nodes passed
through:

```sh
CEC_TEST_TV=/dev/cec0 CEC_TEST_PLAYBACK=/dev/cec1 \
CEC_TEST_VIDEO=/dev/video0 CEC_TEST_CONNECT=2 scripts/test-vivid.sh
```

The adapters keep their addresses between runs and the kernel answers some
messages itself, so the tests put the adapters in a known configuration
first and filter the bus for the frames they expect. CI runs them weekly on
`ubuntu-latest`.

## Status

v0.x: the API may still change. The behaviour mirrors the Go library v0.1.2,
which is tested on a Raspberry Pi 4 with a Skyworth TV; this port is tested
against vivid. Reports from real TVs and adapters are welcome.

## Licence

MIT
