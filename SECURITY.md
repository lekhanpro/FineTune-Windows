# Security policy

## Supported versions

FineTune for Windows ships fixes in the latest release only. The in-app updater (Velopack)
installs new releases automatically when **Settings → Updates → Automatic updates** is on.

| Version | Supported |
|---|---|
| Latest release (1.x) | Yes |
| Older releases | No, please update |
| Builds from `main` | Best effort |

## Reporting a vulnerability

**Please do not report security problems in public issues, discussions or pull requests.**

Report privately through GitHub's private vulnerability reporting:
<https://github.com/lekhanpro/FineTune-Windows/security/advisories/new>

Please include:

- the FineTune version, Windows version/build and architecture (x64 or arm64);
- which component is affected (app, `FineTune.Engine.dll`, the FineTune Audio Sink driver,
  `FineTuneSinkSetup.exe`, the installer/updater, the `finetune://` URL handler, ...);
- steps to reproduce or a proof of concept, and the impact you expect;
- whether the issue is already public anywhere.

What to expect:

- acknowledgement within **5 working days**;
- an initial assessment within **14 days**;
- a fix or mitigation released as soon as practical, coordinated with you; we aim for
  **90 days** at most before public disclosure;
- credit in the advisory and the changelog, unless you prefer to stay anonymous.

## Scope

In scope:

- **The FineTune Audio Sink kernel driver** (`src/FineTune.VirtualSink`): memory safety,
  IOCTL/property handling, anything that could crash or escalate privileges. These are treated
  as the highest severity.
- **`FineTuneSinkSetup.exe`** and anything else that runs elevated.
- **The `finetune://` URL scheme and single-instance IPC** (mutex `Local\FineTune.SingleInstance`,
  per-user named pipe `FineTune.SingleInstance.<domain_user>`):
  injection, parsing bugs, or a web page or another user being able to do more than change
  FineTune's own audio settings.
- **Updates and downloads**: the Velopack update feed, release integrity, and the AutoEq catalog
  and profile downloads (parsing of untrusted `ParametricEQ.txt` files).
- **Settings and journal files** in `%LOCALAPPDATA%\FineTune\` being abused by another process.

Out of scope:

- Bugs in the macOS app: report them to [ronitsingh10/FineTune](https://github.com/ronitsingh10/FineTune).
- Issues that need an already-compromised administrator account or physical access, unless
  FineTune makes them meaningfully worse.
- Test-signing: development builds of the driver are test-signed by design and require the
  user to enable test signing (documented in the driver guide).

## Verifying downloads

Every release includes `SHA256SUMS.txt` and a GitHub build-provenance attestation:

```powershell
Get-FileHash .\FineTuneSetup-win-x64.exe -Algorithm SHA256   # compare with SHA256SUMS.txt
gh attestation verify .\FineTuneSetup-win-x64.exe -R lekhanpro/FineTune-Windows
```

Releases are Authenticode-signed when a signing certificate is configured for the project; the
release notes say whether a given release is signed.
