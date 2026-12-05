# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

<#
.SYNOPSIS
    Verifies the licensing hygiene of the FineTune for Windows repository.

.DESCRIPTION
    Checks, and reports every problem found (it does not stop at the first one):

      1. LICENSE is the complete, unmodified GNU GPL version 3 text (SHA-256 of the
         line-ending-normalised file must equal the canonical gnu.org gpl-3.0.txt).
      2. Every source file (.c .cpp .h .hpp .cs .xaml .ps1 .psm1 .sh .mjs) under src/, tests/
         and scripts/ carries, within its first lines,
             SPDX-License-Identifier: GPL-3.0-or-later
         and the project copyright line
             Copyright (C) 2026 FineTune for Windows contributors
         Build output and generated files (bin/, obj/, *.g.cs, ...) are skipped.
      3. THIRD_PARTY_NOTICES.md exists and has a section, with the expected licence, for every
         required third-party component and design reference.
      4. Every NuGet package referenced by a project (PackageReference / PackageVersion) is
         named in THIRD_PARTY_NOTICES.md.

    Exit code 0 when everything passes, 1 when any check fails (the full list is printed),
    2 on an internal error. Works on PowerShell 7+ (Windows, Linux, macOS) and Windows
    PowerShell 5.1.

.PARAMETER Root
    Repository root. Defaults to the parent of this script's folder.

.PARAMETER HeaderLines
    How many leading lines of a file are searched for the SPDX and copyright lines. Default 15.

.EXAMPLE
    pwsh -NoProfile -File scripts/verify-licenses.ps1
#>
[CmdletBinding()]
param(
    [string] $Root = '',
    [ValidateRange(1, 200)]
    [int] $HeaderLines = 15
)

Set-StrictMode -Version 3.0
$ErrorActionPreference = 'Stop'

# SHA-256 of https://www.gnu.org/licenses/gpl-3.0.txt with LF line endings (35149 bytes).
$CanonicalGplSha256 = '3972dc9744f6499f0f9b2dbf76696f2ae7ad8af9b23dde66d6af86c9dfb36986'
$RequiredSpdx = 'SPDX-License-Identifier: GPL-3.0-or-later'
$RequiredCopyright = 'Copyright (C) 2026 FineTune for Windows contributors'

$SourceRoots = @('src', 'tests', 'scripts')
$SourceExtensions = @('.c', '.cpp', '.h', '.hpp', '.cs', '.xaml', '.ps1', '.psm1', '.sh', '.mjs')
# Directory names that only ever contain build output, restored packages or generated code.
$ExcludedDirectories = @('bin', 'obj', '.vs', 'x64', 'x86', 'ARM64', 'arm64', 'Debug', 'Release',
                         'packages', 'node_modules', 'Generated Files', 'TestResults', 'AppPackages')
# Generated-file patterns (matched against the file name).
$ExcludedFilePatterns = @('*.g.cs', '*.g.i.cs', '*.designer.cs', '*.AssemblyInfo.cs', '*.AssemblyAttributes.cs',
                          '*.GlobalUsings.g.cs', 'XamlTypeInfo*.cs')

# Required THIRD_PARTY_NOTICES.md sections: heading text to find (case-insensitive substring of
# a '#'-heading) and a licence token that must appear inside that section.
$RequiredNotices = @(
    @{ Heading = 'FineTune (upstream';            License = 'GPL-3.0' }
    @{ Heading = 'Windows App SDK';               License = 'MIT' }
    @{ Heading = 'CommunityToolkit';              License = 'MIT' }
    @{ Heading = 'Velopack';                      License = 'MIT' }
    @{ Heading = 'xUnit';                         License = 'Apache-2.0' }
    @{ Heading = 'coverlet';                      License = 'MIT' }
    @{ Heading = 'AutoEq';                        License = 'MIT' }
    @{ Heading = 'EarTrumpet';                    License = 'MIT' }
    @{ Heading = 'ApplicationLoopback';           License = 'MIT' }
    @{ Heading = 'Files';                         License = 'MIT' }
    @{ Heading = 'PowerToys';                     License = 'MIT' }
    @{ Heading = 'sysvad';                        License = 'MS-PL' }
    @{ Heading = 'SoundSwitch';                   License = 'GPL-3.0' }
)

$problems = [System.Collections.Generic.List[string]]::new()
function Add-Problem([string] $category, [string] $message) {
    $problems.Add(('[{0}] {1}' -f $category, $message))
}

function Get-RelativePath([string] $basePath, [string] $fullPath) {
    $base = [System.IO.Path]::GetFullPath($basePath).TrimEnd('\', '/') + [System.IO.Path]::DirectorySeparatorChar
    $full = [System.IO.Path]::GetFullPath($fullPath)
    if ($full.StartsWith($base, [System.StringComparison]::OrdinalIgnoreCase)) {
        return $full.Substring($base.Length).Replace('\', '/')
    }
    return $full
}

function Get-NormalisedSha256([string] $path) {
    $text = [System.IO.File]::ReadAllText($path)
    $text = $text.Replace("`r`n", "`n")
    $bytes = [System.Text.Encoding]::UTF8.GetBytes($text)
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        return ([System.BitConverter]::ToString($sha.ComputeHash($bytes))).Replace('-', '').ToLowerInvariant()
    } finally {
        $sha.Dispose()
    }
}

function Test-IsExcludedPath([string] $relativePath) {
    $segments = $relativePath.Split('/')
    for ($i = 0; $i -lt $segments.Length - 1; $i++) {
        foreach ($d in $ExcludedDirectories) {
            if ($segments[$i] -ieq $d) { return $true }
        }
    }
    $name = $segments[$segments.Length - 1]
    foreach ($p in $ExcludedFilePatterns) {
        if ($name -like $p) { return $true }
    }
    return $false
}

# Enumerates files below $start, never descending into excluded/build/tool directories.
function Get-RepoFiles([string] $start, [string[]] $extensions) {
    $result = [System.Collections.Generic.List[string]]::new()
    $stack = [System.Collections.Generic.Stack[string]]::new()
    $stack.Push($start)
    $skipTopLevel = @('.git', '.tools', '.nuget', '.vs', 'build', 'build-local', 'publish', 'dist', 'artifacts', 'Releases')
    while ($stack.Count -gt 0) {
        $dir = $stack.Pop()
        foreach ($sub in [System.IO.Directory]::EnumerateDirectories($dir)) {
            $name = [System.IO.Path]::GetFileName($sub)
            if ($ExcludedDirectories -contains $name) { continue }
            if (($dir -eq $Root) -and ($skipTopLevel -contains $name)) { continue }
            $stack.Push($sub)
        }
        foreach ($file in [System.IO.Directory]::EnumerateFiles($dir)) {
            if ($extensions -contains [System.IO.Path]::GetExtension($file).ToLowerInvariant()) { $result.Add($file) }
        }
    }
    $result.Sort([System.StringComparer]::Ordinal)
    return ,$result
}

function Read-HeadLines([string] $path, [int] $count) {
    $lines = [System.Collections.Generic.List[string]]::new()
    $reader = [System.IO.StreamReader]::new($path, $true)
    try {
        while ($lines.Count -lt $count) {
            $line = $reader.ReadLine()
            if ($null -eq $line) { break }
            $lines.Add($line)
        }
    } finally {
        $reader.Dispose()
    }
    return ,$lines
}

try {
    if ([string]::IsNullOrWhiteSpace($Root)) {
        # $PSScriptRoot is empty inside param() defaults on Windows PowerShell 5.1, so resolve here.
        $scriptDir = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
        $Root = Join-Path $scriptDir '..'
    }
    $Root = [System.IO.Path]::GetFullPath($Root)
    Write-Host "FineTune licence verification - repository: $Root"

    # ------------------------------------------------------------------ 1. LICENSE
    $licensePath = Join-Path $Root 'LICENSE'
    if (-not (Test-Path -LiteralPath $licensePath -PathType Leaf)) {
        Add-Problem 'LICENSE' 'LICENSE file is missing (must be the verbatim GNU GPL v3 text).'
    } else {
        $hash = Get-NormalisedSha256 $licensePath
        if ($hash -ne $CanonicalGplSha256) {
            $licenseText = [System.IO.File]::ReadAllText($licensePath)
            $markers = @('GNU GENERAL PUBLIC LICENSE', 'Version 3, 29 June 2007', 'TERMS AND CONDITIONS',
                         'END OF TERMS AND CONDITIONS', 'How to Apply These Terms to Your New Programs')
            $missing = @($markers | Where-Object { -not $licenseText.Contains($_) })
            if ($missing.Count -gt 0) {
                Add-Problem 'LICENSE' ("LICENSE is not the GPL-3.0 text (missing: {0})." -f ($missing -join '; '))
            } else {
                Add-Problem 'LICENSE' ("LICENSE looks like GPL-3.0 but differs from the canonical gnu.org text (sha256 {0}, expected {1}); restore it verbatim from https://www.gnu.org/licenses/gpl-3.0.txt." -f $hash, $CanonicalGplSha256)
            }
        } else {
            Write-Host '  LICENSE: canonical GNU GPL v3 text.'
        }
    }

    # ------------------------------------------------------------------ 2. SPDX headers
    $checked = 0
    $missingSpdx = [System.Collections.Generic.List[string]]::new()
    $wrongSpdx = [System.Collections.Generic.List[string]]::new()
    $missingCopyright = [System.Collections.Generic.List[string]]::new()
    foreach ($dir in $SourceRoots) {
        $abs = Join-Path $Root $dir
        if (-not (Test-Path -LiteralPath $abs -PathType Container)) { continue }
        foreach ($f in (Get-RepoFiles $abs $SourceExtensions)) {
            $rel = Get-RelativePath $Root $f
            if (Test-IsExcludedPath $rel) { continue }
            $checked++
            $head = Read-HeadLines $f $HeaderLines
            $spdxLine = $head | Where-Object { $_ -match 'SPDX-License-Identifier:' } | Select-Object -First 1
            if ($null -eq $spdxLine) {
                $missingSpdx.Add($rel)
            } elseif (-not $spdxLine.Contains($RequiredSpdx)) {
                $wrongSpdx.Add(('{0}  ->  {1}' -f $rel, $spdxLine.Trim()))
            }
            if (-not ($head | Where-Object { $_.Contains($RequiredCopyright) })) {
                $missingCopyright.Add($rel)
            }
        }
    }
    foreach ($m in $missingSpdx) { Add-Problem 'SPDX' "missing '$RequiredSpdx': $m" }
    foreach ($m in $wrongSpdx) { Add-Problem 'SPDX' "unexpected licence identifier (expected GPL-3.0-or-later): $m" }
    foreach ($m in $missingCopyright) { Add-Problem 'COPYRIGHT' "missing '$RequiredCopyright ...' line: $m" }
    Write-Host ("  Source headers: {0} files checked, {1} without SPDX, {2} with another identifier, {3} without copyright line." -f `
            $checked, $missingSpdx.Count, $wrongSpdx.Count, $missingCopyright.Count)

    # ------------------------------------------------------------------ 3. THIRD_PARTY_NOTICES.md
    $noticesPath = Join-Path $Root 'THIRD_PARTY_NOTICES.md'
    $noticesText = ''
    if (-not (Test-Path -LiteralPath $noticesPath -PathType Leaf)) {
        Add-Problem 'NOTICES' 'THIRD_PARTY_NOTICES.md is missing.'
    } else {
        $noticesText = [System.IO.File]::ReadAllText($noticesPath)
        # Split into sections at every Markdown heading.
        $sections = [System.Collections.Generic.List[object]]::new()
        $current = $null
        foreach ($line in ($noticesText -split "`r?`n")) {
            if ($line -match '^\s{0,3}#{1,6}\s+(.+?)\s*#*\s*$') {
                $current = [pscustomobject]@{ Heading = $Matches[1]; Body = [System.Text.StringBuilder]::new() }
                $sections.Add($current)
            } elseif ($null -ne $current) {
                [void]$current.Body.AppendLine($line)
            }
        }
        foreach ($req in $RequiredNotices) {
            $hits = @($sections | Where-Object { $_.Heading.IndexOf($req.Heading, [System.StringComparison]::OrdinalIgnoreCase) -ge 0 })
            if ($hits.Count -eq 0) {
                Add-Problem 'NOTICES' ("no section for '{0}' in THIRD_PARTY_NOTICES.md." -f $req.Heading)
                continue
            }
            $licensed = @($hits | Where-Object { $_.Body.ToString().Contains($req.License) -or $_.Heading.Contains($req.License) })
            if ($licensed.Count -eq 0) {
                Add-Problem 'NOTICES' ("section '{0}' does not state its licence '{1}'." -f $hits[0].Heading, $req.License)
            }
        }
        Write-Host ("  THIRD_PARTY_NOTICES.md: {0} sections, {1} required components checked." -f $sections.Count, $RequiredNotices.Count)
    }

    # ------------------------------------------------------------------ 4. NuGet packages are attributed
    $projectFiles = Get-RepoFiles $Root @('.csproj', '.props', '.targets')
    $packageIds = [System.Collections.Generic.SortedSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($p in $projectFiles) {
        $content = [System.IO.File]::ReadAllText($p)
        foreach ($m in [regex]::Matches($content, '<Package(?:Reference|Version)\s+[^>]*?(?:Include|Update)\s*=\s*"([^"]+)"')) {
            [void]$packageIds.Add($m.Groups[1].Value)
        }
    }
    if ($noticesText) {
        foreach ($id in $packageIds) {
            if ($noticesText.IndexOf($id, [System.StringComparison]::OrdinalIgnoreCase) -lt 0) {
                Add-Problem 'NOTICES' ("NuGet package '{0}' is referenced by a project but not listed in THIRD_PARTY_NOTICES.md." -f $id)
            }
        }
    }
    Write-Host ("  NuGet packages referenced: {0}." -f $packageIds.Count)

    # ------------------------------------------------------------------ Report
    if ($problems.Count -gt 0) {
        Write-Host ''
        Write-Host ("Licence verification FAILED with {0} problem(s):" -f $problems.Count)
        foreach ($p in $problems) { Write-Host "  $p" }
        if ($env:GITHUB_ACTIONS -eq 'true') {
            foreach ($p in $problems) { Write-Host "::error title=verify-licenses::$p" }
        }
        exit 1
    }
    Write-Host ''
    Write-Host 'Licence verification passed.'
    exit 0
} catch {
    Write-Host "verify-licenses: internal error: $($_.Exception.Message)"
    Write-Host $_.ScriptStackTrace
    exit 2
}
