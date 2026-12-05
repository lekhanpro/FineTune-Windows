# Spec v2 Addendum (supersedes MASTER_PROMPT.md where they differ)

Target repo: `https://github.com/lekhanpro/FineTune-Windows` (owner `lekhanpro`). Port of ronitsingh10/FineTune, GNU GPL-3.0.

## Additions vs MASTER_PROMPT.md
- **SPDX header** on every source file: `// SPDX-License-Identifier: GPL-3.0-or-later` (C/C++/C#), `<!-- SPDX-License-Identifier: GPL-3.0-or-later -->` (XAML/XML), `# SPDX-...` (PS1/YAML/sh). Also `// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.`
- **Architectures**: x64 and arm64. Native SIMD must be guarded (`_M_X64`/`_M_IX86` → SSE2; `_M_ARM64` → NEON or scalar). No AVX-only paths without runtime dispatch.
- **Updater**: Velopack (`Velopack` NuGet; `VelopackApp.Build().Run()` first line of Main; `UpdateManager` with `GithubSource("https://github.com/lekhanpro/FineTune-Windows")`). Replaces Inno Setup — delete `installer/`.
- **Toasts**: Windows App SDK `AppNotificationManager` (or `ToastNotificationManager` compat).
- **Reference provenance** (EarTrumpet MIT, SoundSwitch GPL-3.0, Windows-classic-samples ApplicationLoopback MIT, Windows-driver-samples sysvad MS-PL, AutoEq MIT, Files/PowerToys MIT, Velopack MIT) — model designs, never copy proprietary code; record in `THIRD_PARTY_NOTICES.md`.

## Required repository files (in addition to src/tests)
```
.github/ISSUE_TEMPLATE/{bug_report.yml,feature_request.yml,audio_device_issue.yml,config.yml}
.github/workflows/{ci.yml,release.yml,codeql.yml,docs-hygiene.yml}
.github/{dependabot.yml,FUNDING.yml,PULL_REQUEST_TEMPLATE.md}
assets/{icon.svg,icon.png,icon.ico}  (generated, no fake screenshots; assets/screenshots/README.md explains how to capture)
docs/architecture.md   guide/{autoeq.md,url-schemes.md,troubleshooting.md}
packaging/scoop/finetune.json.template   packaging/winget/*.yaml templates
scripts/{verify-licenses.ps1,package-release.ps1}
.editorconfig .clang-format .clang-tidy .gitattributes .gitignore
CHANGELOG.md CODE_OF_CONDUCT.md CONTRIBUTING.md Directory.Build.props LICENSE README.md SECURITY.md THIRD_PARTY_NOTICES.md
```

## CI/CD (pinned major versions, `permissions: contents: read` default)
- `ci.yml`: push/PR on main, concurrency cancel. Jobs: `engine-native` matrix x64/arm64 (ilammy/msvc-dev-cmd@v1 with arch, lukka/get-cmake, Release+Debug, `/W4 /WX`, `ctest --output-on-failure` + JUnit XML, clang-tidy on core DSP); `app-winui` matrix x64/arm64 needs engine-native (setup-dotnet@v4 cache, `dotnet format --verify-no-changes`, build, `dotnet test` with coverlet + trx upload; arm64 tests run on x64 host for FineTune.Core only); `license-and-notices` runs `scripts/verify-licenses.ps1`.
- `release.yml`: tags `v*.*.*` + workflow_dispatch(tag, prerelease). Permissions contents/id-token/attestations write. Version stamp (Directory.Build.props, engine .rc, vpk --packVersion), multi-arch build+test gate, optional Authenticode signing (skip with notice if secrets absent), `vpk pack` per arch → `FineTuneSetup-win-x64.exe`/`-arm64.exe` + nupkg + releases.win.json, portable zips, driver zip if present, `SHA256SUMS.txt`, `actions/attest-build-provenance@v2`, `softprops/action-gh-release@v2` with generate_release_notes, conditional winget (`vedantmgoyal9/winget-releaser`, WINGET_PAT) and Scoop (SCOOP_BUCKET_TOKEN) updates.
- `codeql.yml`: cpp + csharp matrix, weekly cron, manual build steps.
- `docs-hygiene.yml`: lychee link check + actionlint on md/workflow PRs.

## Install commands for README
`winget install lekhanpro.FineTune` · `scoop bucket add lekhanpro https://github.com/lekhanpro/scoop-bucket && scoop install finetune` · Velopack installer / portable zip from Releases.

## Tests
Native: keep self-contained `ft_test.h` (works with local g++ and MSVC) and add `--junit <file>` output for CI. Managed: xUnit + coverlet.collector.
