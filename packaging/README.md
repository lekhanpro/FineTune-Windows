# Packaging templates

Templates for the package managers FineTune for Windows is published to. The release workflow
([`.github/workflows/release.yml`](../.github/workflows/release.yml)) fills them in automatically
when the corresponding secret is configured; they can also be rendered by hand.

| Folder | Package | Published by |
|---|---|---|
| [`scoop/`](scoop/) | `finetune` in the `lekhanpro` bucket (portable zip, x64 + arm64) | `release.yml` job **scoop** (secret `SCOOP_BUCKET_TOKEN`) |
| [`winget/`](winget/) | `lekhanpro.FineTune` (Velopack installer, x64 + arm64) | `release.yml` job **winget** (secret `WINGET_PAT`) via `vedantmgoyal9/winget-releaser` |

## Placeholders

| Placeholder | Value |
|---|---|
| `{{VERSION}}` | Release version without the `v`, e.g. `1.0.0` |
| `{{SHA256_X64}}`, `{{SHA256_ARM64}}` | SHA-256 of `FineTune-<version>-win-<arch>-portable.zip` (Scoop) |
| `{{SHA256_SETUP_X64}}`, `{{SHA256_SETUP_ARM64}}` | SHA-256 of `FineTuneSetup-win-<arch>.exe` (winget) |
| `{{RELEASE_DATE}}` | Release date, `YYYY-MM-DD` |

All hashes are in the release's `SHA256SUMS.txt` (winget expects upper-case hex; it accepts
either case when validating).

## First-time winget submission

`winget-releaser` can only update a package that already exists in
[microsoft/winget-pkgs](https://github.com/microsoft/winget-pkgs). For the first release:

```powershell
$version = '1.0.0'
$hash = @{}
Get-Content .\SHA256SUMS.txt | ForEach-Object { $h, $n = $_ -split '\s+', 2; $hash[$n] = $h.ToUpperInvariant() }
$out = "manifests\l\lekhanpro\FineTune\$version"
New-Item -ItemType Directory -Force $out | Out-Null
Get-ChildItem packaging\winget\*.yaml | ForEach-Object {
  (Get-Content $_ -Raw).
    Replace('{{VERSION}}', $version).
    Replace('{{RELEASE_DATE}}', (Get-Date -Format 'yyyy-MM-dd')).
    Replace('{{SHA256_SETUP_X64}}', $hash['FineTuneSetup-win-x64.exe']).
    Replace('{{SHA256_SETUP_ARM64}}', $hash['FineTuneSetup-win-arm64.exe']) |
    Set-Content (Join-Path $out $_.Name) -Encoding utf8
}
winget validate $out
winget install --manifest $out     # test locally, then open a PR against microsoft/winget-pkgs
```

After the package is accepted, later releases are submitted automatically.

## First-time Scoop bucket

Create the repository `lekhanpro/scoop-bucket` with an empty `bucket/` folder and add a
fine-grained token with *Contents: read and write* on that repository as the `SCOOP_BUCKET_TOKEN`
secret of this repository. Users then install with:

```powershell
scoop bucket add lekhanpro https://github.com/lekhanpro/scoop-bucket
scoop install finetune
```

## Velopack

The installers themselves are produced by `vpk pack` in
[`scripts/package-release.ps1`](../scripts/package-release.ps1): package id `lekhanpro.FineTune`,
main executable `FineTune.exe`, channel `win` for x64 and `win-arm64` for arm64. Velopack installs
per user into `%LOCALAPPDATA%\lekhanpro.FineTune` (separate from the settings folder
`%LOCALAPPDATA%\FineTune`) and the app updates itself from GitHub Releases.
