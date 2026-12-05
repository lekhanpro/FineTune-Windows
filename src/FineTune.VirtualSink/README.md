<!-- SPDX-License-Identifier: GPL-3.0-or-later -->
<!-- Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh. -->

# FineTune Audio Sink (optional virtual audio driver)

`FineTune Audio Sink` is a minimal PortCls **WaveRT render-only null endpoint**.
Windows shows it as **Speakers (FineTune Audio Sink)**. Everything rendered to
it is discarded. FineTune's full DSP mode routes apps to the sink, captures
them with process loopback, and plays the processed mix on the real output
device.

The design follows the Microsoft SysVAD sample (MS-PL), reduced to a single
static endpoint: one WaveRT filter, one topology filter, and no nodes, jack
detection or offload. The driver is optional. FineTune works without it in
the standard per-app volume / EQ mode.

| Item | Value |
|---|---|
| Hardware ID | `ROOT\FineTuneVirtualSink` (root-enumerated, class `MEDIA`) |
| Device instance | `ROOT\FINETUNEVIRTUALSINK\0000` |
| Endpoint | `Speakers (FineTune Audio Sink)`, render, event-driven capable |
| Formats | PCM 16/24/32-bit and IEEE float 32-bit; 2, 4, 6 or 8 channels; 44.1/48/96/192 kHz. Default shared-mode format: 48 kHz stereo float |
| Minimum OS | Windows 10 2004 (build 19041), x64 and ARM64 |
| Detection rule | See [SinkDetection.md](SinkDetection.md) |

## Layout

```
Driver/   adapter.cpp, common.*, minwavert*.*, mintopo.*, *table.h, kshelper.*, FineTuneVirtualSink.inf/.rc/.vcxproj
Setup/    FineTuneSinkSetup.exe, a user-mode install/uninstall/status helper (SetupAPI + newdev + MMDevice)
FineTuneVirtualSink.sln   builds both (x64 / ARM64, Debug / Release)
```

## Building

You need Visual Studio 2022 (Desktop C++, plus the x64 and ARM64 build tools,
plus the Spectre-mitigated libraries if you turn mitigation on) and the
**Windows Driver Kit 10.0.22621 or later**.

```powershell
msbuild src\FineTune.VirtualSink\FineTuneVirtualSink.sln /p:Configuration=Release /p:Platform=x64
msbuild src\FineTune.VirtualSink\FineTuneVirtualSink.sln /p:Configuration=Release /p:Platform=ARM64
```

Output for each platform goes to `src\FineTune.VirtualSink\<Platform>\<Configuration>\`:

- `FineTuneVirtualSink\` holds the driver package: `FineTuneVirtualSink.inf`
  (stamped by StampInf), `FineTuneVirtualSink.sys` and `FineTuneVirtualSink.cat`
  (from Inf2Cat).
- `FineTuneSinkSetup.exe` is the install helper.

Intermediate files go to `src\FineTune.VirtualSink\obj\`. The release workflow
collects `**\<Platform>\Release\` under this folder.

The **Debug** configuration signs with the WDK's auto-generated test
certificate (`SignMode=TestSign`). The **Release** configuration produces an
**unsigned** package (`SignMode=Off`). Sign it yourself using one of the two
methods below.

## Signing

64-bit Windows loads only signed kernel drivers. You have two options.

### A. Test signing (development machines only)

1. Turn on test signing in an elevated prompt, then reboot. Secure Boot must be
   off in firmware, or `bcdedit` refuses the change.
   ```powershell
   bcdedit /set testsigning on
   shutdown /r /t 0
   ```
2. Create a test certificate once, and trust it on the test machine:
   ```powershell
   $cert = New-SelfSignedCertificate -Type CodeSigningCert -Subject "CN=FineTune Test Driver Signing" `
           -CertStoreLocation Cert:\CurrentUser\My -HashAlgorithm sha256
   Export-Certificate -Cert $cert -FilePath FineTuneTest.cer
   # On the test machine (elevated):
   certutil -addstore -f Root             FineTuneTest.cer
   certutil -addstore -f TrustedPublisher FineTuneTest.cer
   ```
3. Re-create the catalog and sign the package. Run this from a VS Developer
   prompt with the WDK `bin` folder on `PATH`.
   ```powershell
   cd src\FineTune.VirtualSink\x64\Release\FineTuneVirtualSink
   inf2cat /driver:. /os:10_VB_X64          # ARM64 package: /os:10_VB_ARM64
   signtool sign /fd sha256 /n "FineTune Test Driver Signing" /t http://timestamp.digicert.com FineTuneVirtualSink.sys
   signtool sign /fd sha256 /n "FineTune Test Driver Signing" /t http://timestamp.digicert.com FineTuneVirtualSink.cat
   ```
   Sign the `.sys` first and then rebuild the catalog, because the catalog
   hashes the `.sys`. If you change the `.sys` afterwards, run `inf2cat` again
   and re-sign the `.cat`.

The Debug build does steps 2 and 3 automatically with `WDKTestCert`. You only
need to trust the generated `.cer` (it sits next to the package) on the test
machine, as in step 2.

### B. Attestation signing (public releases on Windows 10/11 client)

Attestation-signed drivers load on retail Windows 10 and 11 with Secure Boot
on and no test mode. They do not load on Windows Server. You need a Partner
Center hardware account, and an **EV code-signing certificate** registered to
that account.

1. Build Release x64 and ARM64, and sign each `FineTuneVirtualSink.sys` with
   the EV certificate (`signtool sign /fd sha256 /tr <rfc3161-url> /td sha256 ...`).
2. Package both architectures in one CAB, one folder per architecture:
   ```
   ; FineTuneVirtualSink.ddf
   .OPTION EXPLICIT
   .Set CabinetFileCountThreshold=0
   .Set FolderFileCountThreshold=0
   .Set FolderSizeThreshold=0
   .Set MaxCabinetSize=0
   .Set MaxDiskFileCount=0
   .Set MaxDiskSize=0
   .Set CompressionType=MSZIP
   .Set Cabinet=on
   .Set Compress=on
   .Set CabinetNameTemplate=FineTuneVirtualSink.cab
   .Set DestinationDir=x64
   x64\Release\FineTuneVirtualSink\FineTuneVirtualSink.inf
   x64\Release\FineTuneVirtualSink\FineTuneVirtualSink.sys
   x64\Release\FineTuneVirtualSink.pdb
   .Set DestinationDir=arm64
   ARM64\Release\FineTuneVirtualSink\FineTuneVirtualSink.inf
   ARM64\Release\FineTuneVirtualSink\FineTuneVirtualSink.sys
   ARM64\Release\FineTuneVirtualSink.pdb
   ```
   ```powershell
   makecab /f FineTuneVirtualSink.ddf
   signtool sign /fd sha256 /tr http://timestamp.digicert.com /td sha256 /a disk1\FineTuneVirtualSink.cab
   ```
3. In Partner Center, go to **Hardware**, choose **Submit new hardware**, upload
   the signed CAB, and select **attestation** with the x64 and ARM64 Windows 10
   (2004+) and Windows 11 targets.
4. Download the signed package. Microsoft adds the `.cat` and countersigns the
   `.sys`. Ship it unchanged, together with `FineTuneSinkSetup.exe`, as
   `FineTuneVirtualSink-<version>-win-<arch>.zip`.

## Installing and uninstalling

All commands need an **elevated** prompt, except `status`. Use the setup
helper that matches the OS architecture. A 32-bit helper refuses to run on
64-bit Windows and exits with code 9.

```powershell
# Create ROOT\FineTuneVirtualSink (if missing) and install / update the driver.
FineTuneSinkSetup.exe install                         # INF next to the exe
FineTuneSinkSetup.exe install --inf C:\path\FineTuneVirtualSink.inf --wait 15000

# Remove every ROOT\FineTuneVirtualSink devnode and its driver package(s) from the driver store.
FineTuneSinkSetup.exe uninstall

# Report state (works unelevated).
FineTuneSinkSetup.exe status
```

The output is `key=value` lines, for example `exitCode=`, `win32Error=`,
`rebootRequired=`, `message=`, `instanceId=`, `endpointId=` and `state=`.

| Exit code | Meaning |
|---:|---|
| 0 | Success (`status`: installed and endpoint active) |
| 1 | Bad command line |
| 2 | Not elevated (install/uninstall) |
| 3 | INF not found |
| 4 | Creating/registering the ROOT devnode failed |
| 5 | `UpdateDriverForPlugAndPlayDevices` failed (unsigned package, missing `.sys`/`.cat`, ...) |
| 6 | Uninstall incomplete |
| 7 | `status`: not installed |
| 8 | `status`: devnode present but driver not started (problem code is printed; 52 means the package is unsigned or untrusted) |
| 9 | 32-bit helper on 64-bit Windows |
| 10 | `status`: driver started but no active endpoint (disabled in Sound settings?) |
| 11 | INF unreadable or not class `MEDIA` |
| 12 | Unexpected error |
| 3010 | Success, reboot required |

To do the same with inbox and WDK tools instead of the helper:

```powershell
# Install (devcon ships in the WDK: Tools\<arch>\devcon.exe)
devcon install FineTuneVirtualSink.inf ROOT\FineTuneVirtualSink

# Uninstall
pnputil /enum-devices /deviceid "ROOT\FineTuneVirtualSink"
pnputil /remove-device ROOT\FINETUNEVIRTUALSINK\0000
pnputil /enum-drivers                          # find the oemNN.inf whose original name is finetunevirtualsink.inf
pnputil /delete-driver oemNN.inf /uninstall /force
```

`pnputil /add-driver FineTuneVirtualSink.inf /install` on its own only stages
the package. A root-enumerated device has no devnode until one is created
(by `install`, by `devcon install`, or by Device Manager's *Add legacy
hardware*).

## Troubleshooting

- **Code 52** (`CM_PROB_UNSIGNED_DRIVER`): test signing is off, or the test
  certificate is not in `Root` and `TrustedPublisher`.
- **No endpoint after install:** open `mmsys.cpl`, right-click, choose *Show
  disabled devices*, and enable *FineTune Audio Sink*. Then run
  `FineTuneSinkSetup status`.
- **Debug output:** checked (Debug) builds log through `DbgPrintEx` with
  component `DPFLTR_IHVAUDIO_ID`. To see the messages, run
  `ed nt!Kd_IHVAUDIO_Mask 0xF` in WinDbg, or use DbgView with kernel capture.

## Licence

GPL-3.0-or-later, like the rest of FineTune for Windows. The architecture
derives from the Windows-driver-samples SysVAD sample (MS-PL). No SysVAD
source is copied verbatim. See `THIRD_PARTY_NOTICES.md`.
