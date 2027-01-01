# Changelog

## 0.1.4 (unreleased)

- `CecAdapter.ReadPhysicalAddress(path)`: reads a CEC device's physical
  address without opening it as an adapter (read-only, non-blocking; nothing
  is claimed or sent and the mode is left alone). It is
  `PhysicalAddress.Invalid` when no TV is connected to that HDMI port, so on
  a board with several ports (a Raspberry Pi 4 has two) it tells which one
  the TV is on. A port of the Go library's `ReadPhysAddr` (v0.1.4).
- TV brands, a port of the Go library's v0.1.5 and v0.1.6 (see "TV brands"
  in the README):
  - Samsung: `<Vendor Remote Button Down/Up>`, which a Samsung (Anynet+)
    sends for some buttons, Return among them, now arrive as key presses
    and releases, as libcec reads them.
  - The `CecDevice` sends `<Give Device Vendor ID>` to the TV on
    connecting, and `CecDevice.TvVendorId` (`uint?`) reports the answer.
    New `CecVendor` constants `Samsung`, `Toshiba`, `Philips`, `LG` and
    `Panasonic`, and `CecVendor.GetName`.
  - Toshiba: the Top Menu and DVD Menu buttons, sent as `<Vendor Command
    With ID>`, arrive as `CecKey.TopMenu` and `CecKey.DvdMenu`: new second
    names for 0x10 and 0x11 (libcec's). `GetName()` still says
    `MediaTopMenu` and `MediaContextMenu`, but `Enum.ToString()` on those
    values may now give either name.
  - Philips: while a key is held the TV repeats its press without a
    release. For navigation, number, colour and Exit keys a repeat is now a
    release and a new press; repeats of other keys are dropped. Only when
    the TV reports Philips.
  - LG: the device answers the SimpLink handshake (init, connect, power
    status) and becomes the active source when the TV powers it on. Only
    when the TV reports LG.
  - Panasonic: the device answers the TV's request, and its power-up
    broadcast, with the capabilities that enable more remote buttons. Only
    when the TV reports Panasonic.
  - `CecDeviceOptions.MatchTvVendor` (off by default) claims the TV's
    vendor ID for an LG, Panasonic, Toshiba or Philips TV, which some need
    before they start their handshakes, through the new
    `ICecVendorIdSetter` interface, which `CecAdapter.SetVendorId`
    implements. The re-claim is not reported as a disconnect.
  - These follow libcec's vendor handlers and are tested against vivid
    only; Samsung is the only brand tried on a real TV (with the Go
    library).
- `scripts/test-vivid.sh` takes `VOLUME_PREFIX` for its cache volumes.

## 0.1.3

- Volume keys: `CecDevice.VolumeUp()`, `VolumeDown()` and `Mute()` send
  `<User Control Pressed>` / `<User Control Released>` with the Volume Up,
  Volume Down or Mute key. They go to the audio system (logical address 5)
  if one has been seen on the bus, otherwise to the TV;
  `CecDeviceOptions.VolumeTarget` overrides this (`Auto`, `Tv`,
  `AudioSystem`). Not yet tried against a real TV or soundbar.
- `CecDevice.AudioSystemPresent`: set by any message from address 5, cleared
  when the HDMI link goes. On connecting, the device sends
  `<Give System Audio Mode Status>` to address 5 to find out.
- `<System Audio Mode Status>` and `<Set System Audio Mode>` sent to the
  device are no longer feature-aborted.
- New `Opcode` members: `SetSystemAudioMode`, `GiveSystemAudioModeStatus`,
  `SystemAudioModeStatus`.

## 0.1.2

- First release: a C# port of the Go library
  [cec](https://github.com/richardwooding/cec) v0.1.2.
