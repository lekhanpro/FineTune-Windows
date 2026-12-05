<!-- SPDX-License-Identifier: GPL-3.0-or-later -->
<!-- Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh. -->

# FineTune Audio Sink — detection rule

This is the one rule FineTune uses to decide whether a Windows render endpoint
is the FineTune Audio Sink. The app, the engine and `FineTuneSinkSetup.exe
status` all apply it. `Setup/EndpointProbe.cpp` is the reference
implementation.

## Rule

An **active render endpoint** (`EnumAudioEndpoints(eRender, DEVICE_STATE_ACTIVE)`)
is the FineTune Audio Sink when **either** of these holds:

1. its endpoint friendly name (`PKEY_Device_FriendlyName`) **contains**
   `FineTune Audio Sink`, **or**
2. the device instance ID of the PnP device that owns the endpoint **contains**
   `ROOT\FINETUNEVIRTUALSINK`.

Both comparisons are **case-insensitive** substring tests (ordinal, invariant
upper-casing). No other property is consulted.

## Notes for implementers

- The friendly name is normally `Speakers (FineTune Audio Sink)`. Users can
  rename the endpoint in Sound settings, and that rename can remove the token.
  Rule 2 still matches in that case.
- The driver package is root-enumerated with hardware ID
  `ROOT\FineTuneVirtualSink`. `FineTuneSinkSetup install` creates the devnode
  with `SetupDiCreateDeviceInfo(..., "FineTuneVirtualSink", ..., DICD_GENERATE_ID)`,
  so the instance ID is `ROOT\FINETUNEVIRTUALSINK\nnnn`, usually `...\0000`.
- An endpoint does not expose its owning instance ID directly. To get it, walk
  `IMMDevice -> IDeviceTopology -> connector 0 -> GetDeviceIdConnectedTo()`.
  That returns the KS filter's device-interface path, such as
  `{2}.\\?\root#finetunevirtualsink#0000#{6994ad04-...}\topologyspeaker`.
  Replace every `#` with `\` before the substring test. In managed code you
  can read `PKEY_Device_InstanceId` of the parent devnode, or apply the same
  `#` to `\` normalisation to the endpoint's device-interface path.
- Disabled, unplugged or not-present endpoints never count as "the sink is
  available".
- Hardware ID constants live in `Setup/SinkSetup.cpp` (`kEndpointNameToken`,
  `kInstanceIdToken`) and `Driver/FineTuneVirtualSink.inf`. Keep them in sync
  with this file.
