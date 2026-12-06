# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

<#
.SYNOPSIS
    Builds, tests and packages a FineTune for Windows release locally, the same way release.yml does.

.DESCRIPTION
    For every requested architecture (x64, arm64):

      1. Builds the native engine with the top-level CMakeLists.txt into
         build/engine/<arch>/<config> (unless -EngineBinDir points at a prebuilt engine) and runs
         ctest when the target architecture can execute on this machine.
      2. Runs the managed xUnit tests once (unless -SkipTests).
      3. Publishes FineTune.App self-contained (unpackaged, Windows App SDK self-contained) for
         win-<arch> into publish/<arch>, copies FineTune.Engine.dll next to FineTune.exe and adds
         LICENSE, THIRD_PARTY_NOTICES.md and README.md (GPL-3.0 sections 4-6).
      4. Optionally Authenticode-signs the binaries (-SignParams / FINETUNE_SIGN_PARAMS).
      5. Creates a deterministic portable zip   FineTune-<version>-win-<arch>-portable.zip
      6. Runs `vpk pack` (Velopack) and renames the installer to FineTuneSetup-win-<arch>.exe,
         keeping the update packages (*.nupkg) and the release feed releases.<channel>.json.
         Channels: x64 -> "win", arm64 -> "win-arm64" (each architecture updates within its own feed).
      7. Zips the optional FineTune Virtual Sink driver package (-DriverDir) as
         FineTuneVirtualSink-<version>-win-<arch>.zip.
      8. Writes SHA256SUMS.txt for every file in the output directory.

    Reproducibility: file timestamps inside the zips are fixed to SOURCE_DATE_EPOCH (or the last
    commit time), entries are sorted, managed builds use ContinuousIntegrationBuild/Deterministic.

    Prerequisites: .NET 8 SDK; for the engine build, CMake 3.28+, Ninja (optional) and an MSVC
    developer environment for the target architecture (Developer PowerShell for VS 2022 with
    -Arch amd64 for x64 or -Arch arm64 / -HostArch amd64 for arm64). vpk is installed on demand
    into <tools>/vpk (FINETUNE_TOOLS_DIR, default D:\FineTune-cache\tools, else .tools) as a local .NET tool, pinned to the Velopack package version the app uses.

.PARAMETER Version
    Semantic version (x.y.z or x.y.z-suffix). Default: FineTuneVersion from Directory.Build.props.
.PARAMETER Arch
    One or more of x64, arm64. Default: x64.
.PARAMETER Configuration
    Release (default) or Debug.
.PARAMETER OutputDir
    Where the release files are written. Default: dist (relative to the repository root).
.PARAMETER EngineBinDir
    Folder that already contains FineTune.Engine.dll (skips the CMake build). The token {arch}
    is replaced with the architecture, e.g. "artifacts/engine-{arch}".
.PARAMETER DriverDir
    Optional folder with the signed driver package (.inf/.sys/.cat + FineTuneSinkSetup.exe).
    The token {arch} is replaced with the architecture.
.PARAMETER SkipTests
    Skip ctest and dotnet test.
.PARAMETER NoVelopack
    Skip vpk pack (portable zip only).
.PARAMETER SignParams
    signtool.exe parameters without the "sign" verb, e.g. '/fd SHA256 /td SHA256 /tr http://timestamp.digicert.com /f C:\cert.pfx /p ***'.
    Default: $env:FINETUNE_SIGN_PARAMS. When empty, binaries are left unsigned.
.PARAMETER VpkVersion
    Explicit vpk version (default: the Velopack PackageReference version, else latest).
.PARAMETER StampVersion
    Writes -Version into the sources before building (used by release.yml): FineTuneVersion in
    Directory.Build.props and FILEVERSION / PRODUCTVERSION / "FileVersion" / "ProductVersion" in
    every .rc file under src/FineTune.Engine and src/FineTune.VirtualSink. The engine build also
    receives -DFINETUNE_VERSION, and vpk receives --packVersion.
.PARAMETER ChecksumsOnly
    Only (re)write SHA256SUMS.txt for the files already in -OutputDir.

.EXAMPLE
    pwsh scripts/package-release.ps1 -Arch x64,arm64
.EXAMPLE
    pwsh scripts/package-release.ps1 -Version 1.0.0 -Arch arm64 -EngineBinDir build/engine-bin/{arch} -SkipTests
.EXAMPLE
    pwsh scripts/package-release.ps1 -ChecksumsOnly -OutputDir dist
#>
[CmdletBinding()]
param(
    [string] $Version,
    [ValidateSet('x64', 'arm64')]
    [string[]] $Arch = @('x64'),
    [ValidateSet('Release', 'Debug')]
    [string] $Configuration = 'Release',
    [string] $OutputDir = 'dist',
    [string] $EngineBinDir,
    [string] $DriverDir,
    [switch] $SkipTests,
    [switch] $NoVelopack,
    [string] $SignParams = $env:FINETUNE_SIGN_PARAMS,
    [string] $VpkVersion,
    [switch] $StampVersion,
    [switch] $ChecksumsOnly
)

Set-StrictMode -Version 3.0
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$RepoRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$PackId = 'lekhanpro.FineTune'
$PackTitle = 'FineTune'
$PackAuthors = 'FineTune for Windows contributors'
$MainExe = 'FineTune.exe'
$AppProject = Join-Path $RepoRoot 'src/FineTune.App/FineTune.App.csproj'
$TestProject = Join-Path $RepoRoot 'tests/FineTune.App.Tests'
$Channels = @{ 'x64' = 'win'; 'arm64' = 'win-arm64' }
$MsbuildPlatforms = @{ 'x64' = 'x64'; 'arm64' = 'ARM64' }
$CmakeArch = @{ 'x64' = 'x64'; 'arm64' = 'ARM64' }

function Write-Step([string] $message) {
    Write-Host ''
    Write-Host "==> $message"
}

function Resolve-RepoPath([string] $path) {
    if ([System.IO.Path]::IsPathRooted($path)) { return [System.IO.Path]::GetFullPath($path) }
    return [System.IO.Path]::GetFullPath((Join-Path $RepoRoot $path))
}

function Invoke-Native([string] $exe, [string[]] $arguments) {
    Write-Host ("   > {0} {1}" -f $exe, ($arguments -join ' '))
    # Send tool output to the host, not the pipeline: otherwise a function that calls Invoke-Native
    # and then returns a value (Build-Engine, Install-Vpk) returns the tool output as well.
    & $exe @arguments | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "'$exe' failed with exit code $LASTEXITCODE." }
}

function Get-DefaultVersion {
    $props = Join-Path $RepoRoot 'Directory.Build.props'
    $match = [regex]::Match([System.IO.File]::ReadAllText($props), '<FineTuneVersion>\s*([^<\s]+)\s*</FineTuneVersion>')
    if (-not $match.Success) { throw "FineTuneVersion not found in $props; pass -Version." }
    return $match.Groups[1].Value
}

function Set-SourceVersion([string] $semver) {
    $numeric = [regex]::Match($semver, '^(\d+)\.(\d+)\.(\d+)')
    $comma = '{0},{1},{2},0' -f $numeric.Groups[1].Value, $numeric.Groups[2].Value, $numeric.Groups[3].Value
    $dotted = '{0}.{1}.{2}.0' -f $numeric.Groups[1].Value, $numeric.Groups[2].Value, $numeric.Groups[3].Value
    $utf8 = [System.Text.UTF8Encoding]::new($false)

    $props = Join-Path $RepoRoot 'Directory.Build.props'
    $text = [System.IO.File]::ReadAllText($props)
    $new = [regex]::Replace($text, '<FineTuneVersion>[^<]*</FineTuneVersion>', "<FineTuneVersion>$semver</FineTuneVersion>")
    if ($new -ne $text) { [System.IO.File]::WriteAllText($props, $new, $utf8) }
    Write-Host "   Directory.Build.props: FineTuneVersion = $semver"

    foreach ($dir in @('src/FineTune.Engine', 'src/FineTune.VirtualSink')) {
        $abs = Join-Path $RepoRoot $dir
        if (-not (Test-Path -LiteralPath $abs)) { continue }
        foreach ($rc in Get-ChildItem -LiteralPath $abs -Recurse -File -Filter '*.rc') {
            $bytes = [System.IO.File]::ReadAllBytes($rc.FullName)
            $isUtf16 = $bytes.Length -ge 2 -and $bytes[0] -eq 0xFF -and $bytes[1] -eq 0xFE
            $encoding = if ($isUtf16) { [System.Text.UnicodeEncoding]::new($false, $true) } else { $utf8 }
            $text = if ($isUtf16) { [System.Text.Encoding]::Unicode.GetString($bytes, 2, $bytes.Length - 2) } else { [System.IO.File]::ReadAllText($rc.FullName) }
            $new = [regex]::Replace($text, '(?m)^(\s*(?:FILEVERSION|PRODUCTVERSION)\s+)\d+\s*,\s*\d+\s*,\s*\d+\s*,\s*\d+', "`${1}$comma")
            $new = [regex]::Replace($new, '(VALUE\s+"(?:FileVersion|ProductVersion)"\s*,\s*")[^"]*(")', "`${1}$dotted`${2}")
            # Version macros (#define <PREFIX>_VER_MAJOR 1 ... <PREFIX>_VER_STR[ING] "1.0.0.0"). Two layouts exist:
            #   MAJOR.MINOR.PATCH.BUILD (engine .rc, BUILD = 4th field) and MAJOR.MINOR.BUILD.REV (driver .rc).
            if ($new -match '(?m)^\s*#define\s+\w*_VER(?:SION)?_PATCH\b') {
                $parts = @{ 'MAJOR' = $numeric.Groups[1].Value; 'MINOR' = $numeric.Groups[2].Value; 'PATCH' = $numeric.Groups[3].Value; 'BUILD' = '0' }
            } else {
                $parts = @{ 'MAJOR' = $numeric.Groups[1].Value; 'MINOR' = $numeric.Groups[2].Value; 'BUILD' = $numeric.Groups[3].Value; 'REV' = '0' }
            }
            foreach ($k in $parts.Keys) {
                $new = [regex]::Replace($new, "(?m)^(\s*#define\s+\w*_VER(?:SION)?_$k\s+)\d+", "`${1}$($parts[$k])")
            }
            $new = [regex]::Replace($new, '(?m)^(\s*#define\s+\w*_VER(?:SION)?_STR(?:ING)?\s+")[^"]*(")', "`${1}$dotted`${2}")
            if ($new -ne $text) {
                [System.IO.File]::WriteAllText($rc.FullName, $new, $encoding)
                Write-Host "   stamped $($rc.FullName.Substring($RepoRoot.Length + 1))"
            }
        }
    }
}

function Get-SourceDateEpoch {
    if ($env:SOURCE_DATE_EPOCH -match '^\d+$') { return [long]$env:SOURCE_DATE_EPOCH }
    $git = Get-Command git -ErrorAction SilentlyContinue
    if ($git) {
        $ct = & $git.Source -C $RepoRoot log -1 --format=%ct 2>$null
        if ($LASTEXITCODE -eq 0 -and "$ct" -match '^\d+$') { return [long]"$ct" }
    }
    # Fallback: 2026-01-01T00:00:00Z.
    return [long]1767225600
}

function Get-HostArch {
    $a = [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString().ToLowerInvariant()
    if ($a -eq 'x64') { return 'x64' }
    if ($a -eq 'arm64') { return 'arm64' }
    return $a
}

function Test-CanExecute([string] $targetArch) {
    $hostArch = Get-HostArch
    # Windows on Arm runs x64 binaries under emulation; x64 Windows cannot run arm64 binaries.
    return ($hostArch -eq $targetArch) -or ($hostArch -eq 'arm64' -and $targetArch -eq 'x64')
}

function New-DeterministicZip([string] $sourceDir, [string] $zipPath, [DateTimeOffset] $timestamp, [string] $prefix = '') {
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    if (Test-Path -LiteralPath $zipPath) { Remove-Item -LiteralPath $zipPath -Force }
    $root = [System.IO.Path]::GetFullPath($sourceDir).TrimEnd('\', '/')
    $map = @{}
    foreach ($full in [System.IO.Directory]::GetFiles($root, '*', [System.IO.SearchOption]::AllDirectories)) {
        $map[$prefix + $full.Substring($root.Length + 1).Replace('\', '/')] = $full
    }
    [string[]] $names = @($map.Keys)
    [System.Array]::Sort($names, [System.StringComparer]::Ordinal)
    $files = foreach ($n in $names) { [pscustomobject]@{ Full = $map[$n]; Rel = $n } }
    $stream = [System.IO.File]::Open($zipPath, [System.IO.FileMode]::CreateNew)
    try {
        $zip = [System.IO.Compression.ZipArchive]::new($stream, [System.IO.Compression.ZipArchiveMode]::Create)
        try {
            foreach ($f in $files) {
                $entry = $zip.CreateEntry($f.Rel, [System.IO.Compression.CompressionLevel]::Optimal)
                $entry.LastWriteTime = $timestamp
                $out = $entry.Open()
                try {
                    $in = [System.IO.File]::OpenRead($f.Full)
                    try { $in.CopyTo($out) } finally { $in.Dispose() }
                } finally {
                    $out.Dispose()
                }
            }
        } finally {
            $zip.Dispose()
        }
    } finally {
        $stream.Dispose()
    }
    Write-Host ("   wrote {0} ({1} files)" -f $zipPath, @($files).Count)
}

function Write-Checksums([string] $dir) {
    $sumsPath = Join-Path $dir 'SHA256SUMS.txt'
    [string[]] $names = @(Get-ChildItem -LiteralPath $dir -File | Where-Object { $_.Name -ne 'SHA256SUMS.txt' } |
        ForEach-Object { $_.Name })
    [System.Array]::Sort($names, [System.StringComparer]::Ordinal)
    $lines = foreach ($n in $names) {
        '{0}  {1}' -f (Get-FileHash -LiteralPath (Join-Path $dir $n) -Algorithm SHA256).Hash.ToLowerInvariant(), $n
    }
    $text = (@($lines) -join "`n") + "`n"
    [System.IO.File]::WriteAllText($sumsPath, $text, [System.Text.UTF8Encoding]::new($false))
    Write-Host "   wrote $sumsPath"
    Write-Host $text
}

function Find-SignTool {
    $cmd = Get-Command signtool.exe -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    $kits = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
    if (Test-Path -LiteralPath $kits) {
        $hostDir = if ((Get-HostArch) -eq 'arm64') { 'arm64' } else { 'x64' }
        $found = Get-ChildItem -LiteralPath $kits -Directory | Sort-Object Name -Descending |
            ForEach-Object { Join-Path $_.FullName "$hostDir\signtool.exe" } |
            Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
        if ($found) { return $found }
    }
    throw 'signtool.exe not found (install the Windows SDK) but signing parameters were supplied.'
}

function Invoke-Sign([string[]] $files) {
    if ([string]::IsNullOrWhiteSpace($SignParams)) { return }
    $signtool = Find-SignTool
    # SignParams is a single command-line fragment; let the shell tokenizer split it like signtool expects.
    $tokens = foreach ($m in [regex]::Matches($SignParams, '"([^"]*)"|(\S+)')) {
        if ($m.Groups[1].Success) { $m.Groups[1].Value } else { $m.Groups[2].Value }
    }
    foreach ($f in $files) {
        if (-not (Test-Path -LiteralPath $f)) { continue }
        Invoke-Native $signtool (@('sign') + $tokens + @($f))
    }
}

function Get-VelopackPackageVersion {
    $candidates = @($AppProject, (Join-Path $RepoRoot 'Directory.Packages.props'))
    foreach ($c in $candidates) {
        if (-not (Test-Path -LiteralPath $c)) { continue }
        $m = [regex]::Match([System.IO.File]::ReadAllText($c), '<Package(?:Reference|Version)\s+[^>]*Include\s*=\s*"Velopack"[^>]*Version\s*=\s*"([^"]+)"')
        if ($m.Success) { return $m.Groups[1].Value }
    }
    return $null
}

function Get-FineTuneToolsRoot {
    # Local toolchain root (dotnet, vpk). Override with FINETUNE_TOOLS_DIR; the documented
    # local default is D:\FineTune-cache\tools (docs/CONVENTIONS.md); falls back to <repo>/.tools.
    if ($env:FINETUNE_TOOLS_DIR) { return $env:FINETUNE_TOOLS_DIR }
    if ($env:FINETUNE_CACHE_DIR) { return (Join-Path $env:FINETUNE_CACHE_DIR 'tools') }
    $documented = 'D:\FineTune-cache\tools'
    if (Test-Path -LiteralPath $documented) { return $documented }
    return (Join-Path $RepoRoot '.tools')
}

function Get-Vpk {
    $toolDir = Join-Path (Get-FineTuneToolsRoot) 'vpk'
    $local = Join-Path $toolDir 'vpk.exe'
    $wanted = if ($VpkVersion) { $VpkVersion } else { Get-VelopackPackageVersion }
    if (Test-Path -LiteralPath $local) {
        if (-not $wanted) { return $local }
        $installed = (& $local --version 2>$null | Select-Object -First 1)
        if ("$installed" -like "$wanted*") { return $local }
        Invoke-Native 'dotnet' @('tool', 'uninstall', 'vpk', '--tool-path', $toolDir)
    }
    $toolArgs = @('tool', 'install', 'vpk', '--tool-path', $toolDir)
    if ($wanted) { $toolArgs += @('--version', $wanted) }
    Invoke-Native 'dotnet' $toolArgs
    return $local
}

function Build-Engine([string] $a) {
    $buildDir = Join-Path $RepoRoot "build/engine/$a/$Configuration"
    if (-not (Get-Command cmake -ErrorAction SilentlyContinue)) { throw 'cmake is not on PATH (use a Developer PowerShell for VS 2022).' }
    if (-not (Get-Command cl.exe -ErrorAction SilentlyContinue)) { throw 'cl.exe is not on PATH (use a Developer PowerShell for VS 2022 for the target architecture).' }
    if ($env:VSCMD_ARG_TGT_ARCH -and ($env:VSCMD_ARG_TGT_ARCH -ne $a)) {
        throw "The developer environment targets '$($env:VSCMD_ARG_TGT_ARCH)' but '$a' was requested. Open a developer shell for $a or pass -EngineBinDir."
    }
    $numeric = [regex]::Match($script:Version, '^\d+\.\d+\.\d+').Value
    $cmakeArgs = @('-S', $RepoRoot, '-B', $buildDir,
                   "-DCMAKE_BUILD_TYPE=$Configuration",
                   # Both spellings are passed: the CI contract names FINETUNE_*, the engine CMake
                   # files also accept FT_* (unused ones are silenced by --no-warn-unused-cli).
                   "-DFINETUNE_VERSION=$numeric", "-DFT_VERSION=$numeric",
                   '-DFINETUNE_BUILD_TESTS=ON', '-DFT_BUILD_TESTS=ON', '-DBUILD_TESTING=ON',
                   '-DCMAKE_COMPILE_WARNING_AS_ERROR=ON', '-DFT_WARNINGS_AS_ERRORS=ON',
                   '-DCMAKE_EXPORT_COMPILE_COMMANDS=ON', '--no-warn-unused-cli')
    if (Get-Command ninja -ErrorAction SilentlyContinue) {
        $cmakeArgs += @('-G', 'Ninja')
    } else {
        $cmakeArgs += @('-G', 'Visual Studio 17 2022', '-A', $CmakeArch[$a])
    }
    Invoke-Native 'cmake' $cmakeArgs
    Invoke-Native 'cmake' @('--build', $buildDir, '--config', $Configuration, '--parallel')
    if (-not $SkipTests) {
        if (Test-CanExecute $a) {
            Invoke-Native 'ctest' @('--test-dir', $buildDir, '-C', $Configuration, '--output-on-failure', '--no-tests=error')
        } else {
            Write-Warning "Skipping ctest for ${a}: binaries cannot run on this $(Get-HostArch) host."
        }
    }
    return $buildDir
}

function Find-EngineDll([string] $dir) {
    if (-not (Test-Path -LiteralPath $dir)) { throw "Engine folder '$dir' does not exist." }
    $dll = Get-ChildItem -LiteralPath $dir -Recurse -File -Filter 'FineTune.Engine.dll' |
        Where-Object { $_.FullName -notmatch '[\\/]CMakeFiles[\\/]' } |
        Sort-Object { $_.FullName.Length } | Select-Object -First 1
    if (-not $dll) { throw "FineTune.Engine.dll not found under '$dir'." }
    return $dll
}

# =========================================================================================
try {
    $OutputDir = Resolve-RepoPath $OutputDir
    New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null

    if ($ChecksumsOnly) {
        Write-Step "Writing checksums for $OutputDir"
        Write-Checksums $OutputDir
        exit 0
    }

    if (-not $Version) { $Version = Get-DefaultVersion }
    if ($Version -notmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z][0-9A-Za-z.-]*)?$') {
        throw "Version '$Version' is not a semantic version (x.y.z or x.y.z-suffix)."
    }
    $script:Version = $Version
    if ($StampVersion) {
        Write-Step "Stamping version $Version into the sources"
        Set-SourceVersion $Version
    }

    $epoch = Get-SourceDateEpoch
    $timestamp = [DateTimeOffset]::FromUnixTimeSeconds([Math]::Max($epoch, 315532800)) # zip epoch >= 1980
    $env:SOURCE_DATE_EPOCH = "$epoch"
    $env:FINETUNE_REPRODUCIBLE = '1'
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
    $env:DOTNET_NOLOGO = '1'
    if (-not $env:CI -and -not $env:NUGET_PACKAGES) {
        # Local builds use the shared NuGet cache next to the toolchain (see docs/CONVENTIONS.md):
        # FINETUNE_CACHE_DIR\nuget, else D:\FineTune-cache\nuget when present, else dotnet's default.
        $cacheRoot = if ($env:FINETUNE_CACHE_DIR) { $env:FINETUNE_CACHE_DIR } elseif (Test-Path -LiteralPath 'D:\FineTune-cache') { 'D:\FineTune-cache' } else { $null }
        if ($cacheRoot) { $env:NUGET_PACKAGES = Join-Path $cacheRoot 'nuget' }
    }
    $localDotnet = Join-Path (Get-FineTuneToolsRoot) 'dotnet'
    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue) -and (Test-Path -LiteralPath (Join-Path $localDotnet 'dotnet.exe'))) {
        $env:PATH = "$localDotnet;$env:PATH"
        $env:DOTNET_ROOT = $localDotnet
    }
    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw '.NET 8 SDK (dotnet) is not on PATH.' }
    if (-not (Test-Path -LiteralPath $AppProject)) { throw "App project not found: $AppProject" }

    Write-Host "FineTune $Version  arch: $($Arch -join ', ')  config: $Configuration  output: $OutputDir"
    Write-Host ("SOURCE_DATE_EPOCH={0} ({1:u})" -f $epoch, $timestamp.UtcDateTime)

    if (-not $SkipTests) {
        if (Test-Path -LiteralPath $TestProject) {
            Write-Step 'Managed tests (xUnit)'
            Invoke-Native 'dotnet' @('test', $TestProject, '-c', $Configuration, '--nologo', '-p:Platform=AnyCPU')
        } else {
            Write-Warning "Test project not found: $TestProject"
        }
    }

    $vpk = $null
    if (-not $NoVelopack) { $vpk = Get-Vpk }

    foreach ($a in $Arch) {
        Write-Step "[$a] Native engine"
        if ($EngineBinDir) {
            $engineDir = Resolve-RepoPath ($EngineBinDir.Replace('{arch}', $a))
        } else {
            $engineDir = Build-Engine $a
        }
        $engineDll = Find-EngineDll $engineDir
        Write-Host "   engine: $($engineDll.FullName)"

        Write-Step "[$a] Publish FineTune.App (self-contained win-$a)"
        $publishDir = Join-Path $RepoRoot "publish/$a"
        if (Test-Path -LiteralPath $publishDir) { Remove-Item -LiteralPath $publishDir -Recurse -Force }
        Invoke-Native 'dotnet' @('publish', $AppProject,
            '-c', $Configuration, '-r', "win-$a", '--self-contained', 'true',
            "-p:Platform=$($MsbuildPlatforms[$a])",
            '-p:WindowsPackageType=None', '-p:WindowsAppSDKSelfContained=true',
            '-p:PublishReadyToRun=true', '-p:PublishTrimmed=false', '-p:DebugType=embedded',
            '-p:ContinuousIntegrationBuild=true', '-p:Deterministic=true',
            "-p:Version=$Version",
            "-p:FineTuneEngineBinDir=$($engineDll.DirectoryName)",
            '-o', $publishDir, '--nologo')
        Copy-Item -LiteralPath $engineDll.FullName -Destination $publishDir -Force
        foreach ($doc in @('LICENSE', 'THIRD_PARTY_NOTICES.md', 'README.md')) {
            Copy-Item -LiteralPath (Join-Path $RepoRoot $doc) -Destination $publishDir -Force
        }
        if (-not (Test-Path -LiteralPath (Join-Path $publishDir $MainExe))) {
            throw "$MainExe missing from $publishDir (FineTune.App must set <AssemblyName>FineTune</AssemblyName>)."
        }

        if ($SignParams) {
            Write-Step "[$a] Authenticode signing"
            Invoke-Sign @((Join-Path $publishDir 'FineTune.exe'), (Join-Path $publishDir 'FineTune.dll'),
                          (Join-Path $publishDir 'FineTune.Core.dll'), (Join-Path $publishDir 'FineTune.Engine.dll'))
        } else {
            Write-Host "   (unsigned: no -SignParams / FINETUNE_SIGN_PARAMS)"
        }

        Write-Step "[$a] Portable zip"
        New-DeterministicZip $publishDir (Join-Path $OutputDir "FineTune-$Version-win-$a-portable.zip") $timestamp

        if ($vpk) {
            Write-Step "[$a] Velopack (vpk pack, channel $($Channels[$a]))"
            $vpkOut = Join-Path $RepoRoot "build/velopack/$a"
            if (Test-Path -LiteralPath $vpkOut) { Remove-Item -LiteralPath $vpkOut -Recurse -Force }
            $packArgs = @('pack',
                '--packId', $PackId, '--packVersion', $Version, '--packDir', $publishDir,
                '--mainExe', $MainExe, '--packTitle', $PackTitle, '--packAuthors', $PackAuthors,
                '--icon', (Join-Path $RepoRoot 'assets/icon.ico'),
                '--channel', $Channels[$a], '--runtime', "win-$a",
                '--noPortable', '--outputDir', $vpkOut)
            $notes = Join-Path $RepoRoot 'build/release-notes.md'
            if (Test-Path -LiteralPath $notes) { $packArgs += @('--releaseNotes', $notes) }
            if ($SignParams) { $packArgs += @('--signParams', $SignParams) }
            Invoke-Native $vpk $packArgs

            $setup = Get-ChildItem -LiteralPath $vpkOut -File -Filter '*Setup.exe' | Select-Object -First 1
            if (-not $setup) { throw "vpk did not produce a Setup.exe in $vpkOut." }
            Copy-Item -LiteralPath $setup.FullName -Destination (Join-Path $OutputDir "FineTuneSetup-win-$a.exe") -Force
            Get-ChildItem -LiteralPath $vpkOut -File -Filter '*.nupkg' | Copy-Item -Destination $OutputDir -Force
            $feed = Join-Path $vpkOut "releases.$($Channels[$a]).json"
            if (-not (Test-Path -LiteralPath $feed)) { throw "vpk did not produce $feed." }
            Copy-Item -LiteralPath $feed -Destination $OutputDir -Force
        }

        if ($DriverDir) {
            $drv = Resolve-RepoPath ($DriverDir.Replace('{arch}', $a))
            if ((Test-Path -LiteralPath $drv) -and (Get-ChildItem -LiteralPath $drv -Recurse -File -Filter '*.inf')) {
                Write-Step "[$a] Driver package zip"
                New-DeterministicZip $drv (Join-Path $OutputDir "FineTuneVirtualSink-$Version-win-$a.zip") $timestamp
            } else {
                Write-Warning "[$a] No driver package (.inf) in '$drv'; skipping the driver zip."
            }
        }
    }

    Write-Step 'Checksums'
    Write-Checksums $OutputDir

    Write-Step 'Done'
    Get-ChildItem -LiteralPath $OutputDir -File | Sort-Object Name | Format-Table Name, Length -AutoSize | Out-String | Write-Host
    exit 0
} catch {
    Write-Host "package-release: $($_.Exception.Message)" -ForegroundColor Red
    Write-Host $_.ScriptStackTrace
    exit 1
}
