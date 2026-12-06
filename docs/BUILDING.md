# Building FineTune for Windows

This guide covers building every part of FineTune for Windows on a developer machine for x64
and arm64, running the tests, producing the Velopack installer, update packages and portable
zip, and building and test-signing the optional FineTune Audio Sink driver. CI does the same in
[`.github/workflows/ci.yml`](../.github/workflows/ci.yml) and
[`release.yml`](../.github/workflows/release.yml).

---

## 1. Prerequisites

| Tool | Version | Needed for |
|---|---|---|
| Windows | 10 21H2 (19044)+ on x64 or arm64; Windows 11 recommended | everything (Tier A testing needs build 20348+) |
| **Visual Studio 2022** | **17.10 or later** | engine, app, driver |
| ├ workload *Desktop development with C++* | MSVC v143, C++ CMake tools | `FineTune.Engine.dll` (x64) |
| ├ component *MSVC v143 ARM64/ARM64EC build tools* | latest | `FineTune.Engine.dll` (arm64) |
| ├ component *Windows 11 SDK (10.0.22621.0)* or newer | 22621+ | engine headers/libs (`mmdeviceapi.h`, `audioclientactivationparams.h`, `dxva2`) |
| └ component *C++ Clang tools for Windows* | optional | `clang-tidy` / `clang-format` |
| **.NET SDK** | **8.0.x** | `FineTune.Core`, `FineTune.App`, xUnit tests, `vpk` |
| **Windows App SDK** | 1.6 | restored automatically as the `Microsoft.WindowsAppSDK` NuGet package |
| **CMake** | **3.28+** | engine + engine tests (the copy bundled with VS 17.10+ is fine) |
| Ninja | any | recommended generator (bundled with VS) |
| **Windows Driver Kit (WDK)** | matching your SDK (10.0.22621 or 10.0.26100) **plus the WDK Visual Studio extension** | driver only |
| Node.js | 18+ | only to regenerate the icons (`scripts/generate-icons.mjs`) |
| PowerShell | 7+ | `scripts/*.ps1` (Windows PowerShell 5.1 also works) |

Install with the Visual Studio Installer, or `winget install Microsoft.DotNet.SDK.8`,
`winget install Kitware.CMake`, `winget install Ninja-build.Ninja`. The WDK is a separate
download: <https://learn.microsoft.com/windows-hardware/drivers/download-the-wdk>.

All commands below run from the repository root in a **Developer PowerShell for VS 2022** for
the target architecture, so `cl`, `cmake`, `ninja` and `dumpbin` are on `PATH`:

```powershell
# x64 tools
& "${env:ProgramFiles}\Microsoft Visual Studio\2022\Community\Common7\Tools\Launch-VsDevShell.ps1" -Arch amd64 -HostArch amd64
# arm64 tools: cross-compile on an x64 PC ...
& "${env:ProgramFiles}\Microsoft Visual Studio\2022\Community\Common7\Tools\Launch-VsDevShell.ps1" -Arch arm64 -HostArch amd64
# ... or natively on a Windows on Arm PC
& "${env:ProgramFiles}\Microsoft Visual Studio\2022\Community\Common7\Tools\Launch-VsDevShell.ps1" -Arch arm64 -HostArch arm64
```

```powershell
git clone https://github.com/lekhanpro/FineTune-Windows.git
cd FineTune-Windows
```

## 2. Native engine: `FineTune.Engine.dll`

The top-level `CMakeLists.txt` builds the engine and its tests. Build trees follow the layout
`build/engine/<arch>/<config>` (CI and `scripts/package-release.ps1` use the same paths).

```powershell
$arch = 'x64'          # or 'arm64' (in an arm64 developer shell)
$cfg  = 'Release'      # or 'Debug'
cmake -S . -B build/engine/$arch/$cfg -G Ninja -DCMAKE_BUILD_TYPE=$cfg -DFINETUNE_BUILD_TESTS=ON
cmake --build build/engine/$arch/$cfg

# Tests (only when the binaries can run on this machine: x64 on x64, arm64 or x64 on Windows on Arm)
ctest --test-dir build/engine/$arch/$cfg --output-on-failure
```

Output: `build/engine/<arch>/<config>/.../FineTune.Engine.dll` plus the test executable.

Useful CMake options:

| Option | Effect |
|---|---|
| `-DFINETUNE_BUILD_TESTS=ON` | Build `FineTune.Engine.Tests` and register it with ctest |
| `-DFINETUNE_VERSION=1.2.3` | Version written into the DLL's version resource |
| `-DCMAKE_COMPILE_WARNING_AS_ERROR=ON` | Treat warnings as errors (`/WX`), as CI does |
| `-DCMAKE_EXPORT_COMPILE_COMMANDS=ON` | Write `compile_commands.json` for clang-tidy / IDEs |

Check that the C ABI is exported unmangled:

```powershell
dumpbin /exports (Get-ChildItem build/engine/$arch/$cfg -Recurse -Filter FineTune.Engine.dll)[0].FullName | Select-String FT_
```

Static analysis of the real-time DSP core, like CI:

```powershell
cmake -S . -B build/engine/x64/Release -G Ninja -DCMAKE_BUILD_TYPE=Release -DCMAKE_EXPORT_COMPILE_COMMANDS=ON
Get-ChildItem src/FineTune.Engine/dsp, src/FineTune.Engine/loudness -Filter *.cpp |
  ForEach-Object { clang-tidy -p build/engine/x64/Release --quiet $_.FullName }
```

### Portable DSP tests without Visual Studio

The DSP, loudness, crossfade/gate and ring-buffer code is portable C++ that also compiles with
`g++ -std=c++1z` (verified with MinGW g++ 6.3). To run that subset without MSVC:

```bash
bash tests/FineTune.Engine.Tests/run_local_tests.sh
```

## 3. App: `FineTune.exe`

```powershell
$arch = 'x64'; $platform = 'x64'       # arm64: $arch = 'arm64'; $platform = 'ARM64'

# Build everything managed (FineTune.Core, FineTune.App, tests). FineTuneEngineBinDir is the
# folder that contains FineTune.Engine.dll; the build copies it next to FineTune.exe.
dotnet build FineTune.sln -c Release -p:Platform=$platform `
  "-p:FineTuneEngineBinDir=$PWD\build\engine\$arch\Release"

# xUnit tests (pure logic in FineTune.Core: architecture-neutral, no audio hardware needed)
dotnet test tests/FineTune.App.Tests -c Release

# Formatting check, as CI runs it
dotnet format FineTune.sln --verify-no-changes
```

Run the app from its output folder (`src/FineTune.App/bin/<platform>/Release/.../FineTune.exe`).
Useful command-line switches:

| Switch | Effect |
|---|---|
| `finetune://...` | Handle a URL (forwarded to the running instance) |
| `--cleanup-orphans` | Headless: restore every per-app endpoint that still points at the FineTune Audio Sink, then exit. Skipped (exit 0) while another FineTune instance runs; exit 1 = cleanup reported a failure, 2 = `FineTune.Engine.dll` unavailable |
| `--background` | Start in the tray without opening the popup (used by *Launch at Login*) |

Debugging in Visual Studio: open `FineTune.sln`, set **FineTune.App** as the startup project,
choose the platform (**x64** or **ARM64**), and make sure `FineTune.Engine.dll` for the same
architecture is in the output folder. To step into the engine, enable *Native code debugging*.

## 4. Release packages (Velopack installer, update feed, portable zip)

[`scripts/package-release.ps1`](../scripts/package-release.ps1) produces exactly what the release
workflow publishes. For each architecture it builds the engine (or uses `-EngineBinDir`), runs
the tests, publishes the app self-contained, optionally signs, and writes into `dist/`:

| File | What it is |
|---|---|
| `FineTuneSetup-win-<arch>.exe` | Velopack installer (per user, no admin, auto-updates) |
| `lekhanpro.FineTune-<version>-full.nupkg` | Velopack update package |
| `releases.win.json` (x64), `releases.win-arm64.json` (arm64) | Velopack release feeds (one channel per architecture) |
| `FineTune-<version>-win-<arch>-portable.zip` | Portable build (deterministic zip, no auto-update) |
| `FineTuneVirtualSink-<version>-win-<arch>.zip` | Driver package, when `-DriverDir` is given |
| `SHA256SUMS.txt` | SHA-256 of every file above |

```powershell
# x64 release from an x64 developer shell (engine built by the script)
pwsh scripts/package-release.ps1 -Version 1.0.0 -Arch x64

# arm64 from an arm64 (cross) developer shell
pwsh scripts/package-release.ps1 -Version 1.0.0 -Arch arm64

# Package prebuilt engines for both architectures without rebuilding them
pwsh scripts/package-release.ps1 -Version 1.0.0 -Arch x64,arm64 -EngineBinDir 'build/engine/{arch}/Release' -SkipTests

# Portable zip only (no vpk)
pwsh scripts/package-release.ps1 -NoVelopack
```

Notes:

- `vpk` (the Velopack CLI) is installed on demand into `<tools>/vpk` (`FINETUNE_TOOLS_DIR`, default `D:\FineTune-cache\tools` when present, else `.tools`) as a .NET tool, pinned to the
  `Velopack` package version used by the app.
- Builds are reproducible: zip entries are sorted and time-stamped with `SOURCE_DATE_EPOCH` (the
  last commit time by default), and managed builds are deterministic.
- Signing: pass `-SignParams '/fd SHA256 /td SHA256 /tr http://timestamp.digicert.com /f C:\path\cert.pfx /p <password>'`
  (or set `FINETUNE_SIGN_PARAMS`). The app binaries are signed before zipping, and `vpk` signs the
  installer and updater.
- Without `-Version`, the version comes from `FineTuneVersion` in `Directory.Build.props`.
  `-StampVersion` also writes the version into `Directory.Build.props` and the `.rc` files (the
  release workflow uses it on a clean checkout).

### Releasing

1. Move the `## [Unreleased]` entries in `CHANGELOG.md` under a new `## [X.Y.Z] - YYYY-MM-DD`
   heading (that section becomes the installer's release notes).
2. Push a tag `vX.Y.Z` (or `vX.Y.Z-beta.N` for a pre-release). The **Release** workflow resolves
   the version, builds the driver (optional), runs `package-release.ps1 -StampVersion` for x64
   and arm64, writes `SHA256SUMS.txt`, attests build provenance, creates the GitHub Release with
   generated notes, and then submits winget and Scoop updates.
3. A release can be re-run manually from the Actions tab (**Release > Run workflow**) with the tag
   and a pre-release flag.

Repository secrets (all optional; the related step is skipped with a notice when missing):

| Secret | Used for |
|---|---|
| `SIGNING_PFX_BASE64`, `SIGNING_PFX_PASSWORD` | Authenticode signing (base64 of a `.pfx` and its password) |
| `WINGET_PAT` | Classic PAT with `public_repo` for the winget-pkgs pull request |
| `SCOOP_BUCKET_TOKEN` | Token with contents write access to `lekhanpro/scoop-bucket` |

See [`packaging/README.md`](../packaging/README.md) for the first winget submission and the
Scoop bucket setup.

## 5. FineTune Audio Sink driver (optional, Tier A)

The driver lives in `src/FineTune.VirtualSink` (a minimal WaveRT render-only endpoint named
*FineTune Audio Sink*, written against the public PortCls/WaveRT documentation) together with
`FineTuneSinkSetup.exe`, which installs, removes and reports it:

| Command (run elevated for install/uninstall) | Effect |
|---|---|
| `FineTuneSinkSetup.exe install` | Adds the driver package to the driver store and creates the root-enumerated device |
| `FineTuneSinkSetup.exe uninstall` | Removes the device and deletes the driver package |
| `FineTuneSinkSetup.exe status` | Exit code `0` if the sink is installed, non-zero otherwise (no elevation needed) |

### Build

Requires the WDK and the WDK Visual Studio extension (§1). In a Developer PowerShell:

```powershell
msbuild src/FineTune.VirtualSink/FineTuneVirtualSink.sln /restore /m /p:Configuration=Release /p:Platform=x64
msbuild src/FineTune.VirtualSink/FineTuneVirtualSink.sln /restore /m /p:Configuration=Release /p:Platform=ARM64
```

Collect the `.inf`, `.sys`, `.cat` (and the WDK test certificate `.cer`) from
`src\FineTune.VirtualSink\**\<platform>\Release\` together with `FineTuneSinkSetup.exe` into one
folder per architecture (e.g. `artifacts/driver/x64`) and pass it to `package-release.ps1` with
`-DriverDir 'artifacts/driver/{arch}'` to produce the driver zip.

### Test-signing the driver

Unless the release says it is attestation/WHQL-signed, the sink is **test-signed**. Windows loads
test-signed kernel drivers only with test signing enabled. Do this on a development or test
machine, not on a machine where you rely on Secure Boot.

1. **Disable Secure Boot** in the UEFI firmware settings (test signing cannot be enabled while
   Secure Boot is on). If BitLocker is enabled, suspend it first:
   `Suspend-BitLocker -MountPoint C: -RebootCount 2`.
2. **Enable test signing** (elevated) and reboot:

   ```powershell
   bcdedit /set testsigning on
   Restart-Computer
   ```

   The desktop shows a *Test Mode* watermark afterwards.
3. **Create a test certificate** (once). Skip this if you use the WDK's automatically generated
   `WDKTestCert` from the build:

   ```powershell
   $cert = New-SelfSignedCertificate -Type CodeSigningCert -Subject 'CN=FineTune Test Signing' `
             -CertStoreLocation Cert:\CurrentUser\My -KeyUsage DigitalSignature -NotAfter (Get-Date).AddYears(3)
   Export-Certificate -Cert $cert -FilePath FineTuneTest.cer
   ```

4. **Trust the certificate** on the test machine (elevated), using `FineTuneTest.cer` or the
   `.cer` produced next to the driver by the WDK build:

   ```powershell
   Import-Certificate -FilePath FineTuneTest.cer -CertStoreLocation Cert:\LocalMachine\Root
   Import-Certificate -FilePath FineTuneTest.cer -CertStoreLocation Cert:\LocalMachine\TrustedPublisher
   ```

5. **Sign the package** (only needed if you did not let the WDK test-sign it):

   ```powershell
   $pkg = 'artifacts\driver\x64'
   $kit = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\10.*\x64" | Sort-Object Name -Descending | Select-Object -First 1
   & "$($kit.FullName)\signtool.exe" sign /fd SHA256 /s My /n 'FineTune Test Signing' "$pkg\*.sys"
   & "$($kit.FullName -replace '\\x64$','\x86')\Inf2Cat.exe" /driver:$pkg /os:10_X64
   & "$($kit.FullName)\signtool.exe" sign /fd SHA256 /s My /n 'FineTune Test Signing' "$pkg\*.cat"
   ```

   For arm64 use `/os:10_RS3_ARM64` (or newer) with Inf2Cat.

6. **Install** (elevated):

   ```powershell
   .\artifacts\driver\x64\FineTuneSinkSetup.exe install
   .\artifacts\driver\x64\FineTuneSinkSetup.exe status; "exit code $LASTEXITCODE"   # 0 = installed
   ```

   Restart FineTune; **Settings > Audio** should now report the full DSP engine. The sink does
   not appear in FineTune's device lists (it is filtered on purpose) but is visible in the
   classic Sound control panel as *FineTune Audio Sink*.

7. **Remove** (elevated):

   ```powershell
   .\FineTune.exe --cleanup-orphans          # restore any app still routed to the sink
   .\artifacts\driver\x64\FineTuneSinkSetup.exe uninstall
   bcdedit /set testsigning off              # then reboot and re-enable Secure Boot
   ```

Debugging the driver: the usual WDK workflow applies (`kdnet` / WinDbg on a test VM, or
`DebugView` with *Capture Kernel* for `DbgPrint` output). A Hyper-V VM with Secure Boot disabled
is the most convenient test target.

## 6. Icons

`assets/icon.svg`, `icon.png` (256 px) and `icon.ico` (16/32/48/256) are generated from one
geometric description by a dependency-free Node script. Change the script, then:

```powershell
node scripts/generate-icons.mjs          # writes assets/icon.*
node scripts/generate-icons.mjs --check  # CI: fails if assets/ is out of date
```

## 7. Licence checks

```powershell
pwsh scripts/verify-licenses.ps1
```

Checks that `LICENSE` is the verbatim GPL-3.0 text, that every source file under `src/`,
`tests/` and `scripts/` has the SPDX header and copyright line, and that
`THIRD_PARTY_NOTICES.md` covers every required component and every referenced NuGet package.
Exit code 1 lists every problem.

## 8. Troubleshooting the build

| Symptom | Fix |
|---|---|
| `DllNotFoundException: FineTune.Engine` | `FineTune.Engine.dll` is not next to `FineTune.exe`; build the engine and pass `FineTuneEngineBinDir` (§3). |
| `BadImageFormatException` | Mixed architectures: the engine DLL and the app must both be x64 or both arm64. |
| CMake cannot find `audioclientactivationparams.h` | Install the Windows 11 SDK 10.0.22621 (or newer). |
| `LNK1112: module machine type 'x64' conflicts with target machine type 'ARM64'` | Stale build tree from another architecture; use a separate `build/engine/<arch>/<config>` folder per architecture. |
| WinUI build error about the Windows App SDK / `MrtCore` | Use the .NET 8 SDK and build with `-p:Platform=x64` or `ARM64`; `AnyCPU` is not supported for the app. |
| `dotnet format --verify-no-changes` fails in CI | Run `dotnet format FineTune.sln` locally and commit the result. |
| MSBuild error `MSB8020`/`MSB8040` on the driver | Install the WDK VS extension matching your WDK, or pass `/p:SpectreMitigation=false` if Spectre-mitigated libraries are missing. |
| Driver installs but Windows reports *Code 52* | Test signing is not enabled or the certificate is not trusted (§5 steps 1-4). |
| An app is silent after FineTune crashed | Start FineTune once (startup cleanup) or run `FineTune.exe --cleanup-orphans`; see [guide/troubleshooting.md](../guide/troubleshooting.md). |
