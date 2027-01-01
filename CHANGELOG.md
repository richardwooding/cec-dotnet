# Changelog

## 0.1.4 (unreleased)

- `CecAdapter.ReadPhysicalAddress(path)`: reads a CEC device's physical
  address without opening it as an adapter (read-only, non-blocking; nothing
  is claimed or sent and the mode is left alone). It is
  `PhysicalAddress.Invalid` when no TV is connected to that HDMI port, so on
  a board with several ports (a Raspberry Pi 4 has two) it tells which one
  the TV is on. A port of the Go library's `ReadPhysAddr` (v0.1.4).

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
