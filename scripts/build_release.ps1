<#
.SYNOPSIS
Restores packages.config dependencies and builds LMReplacer in Release mode.

.EXAMPLE
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\build_release.ps1
#>

[CmdletBinding()]
param(
    [string]$MSBuildPath,
    [string]$VsWherePath,
    [string]$NuGetPath,
    [string]$WindowsSdkWinMdPath,
    [switch]$SkipRestore
)

$ErrorActionPreference = "Stop"

function Resolve-RequiredFile {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Path,

        [Parameter(Mandatory = $true)]
        [string]$Description,

        [Parameter(Mandatory = $true)]
        [string]$BasePath
    )

    $candidate = $Path
    if (-not [System.IO.Path]::IsPathRooted($candidate)) {
        $candidate = Join-Path $BasePath $candidate
    }

    if (-not (Test-Path -LiteralPath $candidate -PathType Leaf)) {
        throw "$Description was not found: $candidate"
    }

    return (Resolve-Path -LiteralPath $candidate).Path
}

function Find-VsWhere {
    param([string]$ExplicitPath)

    if (-not [string]::IsNullOrWhiteSpace($ExplicitPath)) {
        return Resolve-RequiredFile $ExplicitPath "vswhere.exe" $repoRoot
    }

    $candidates = @(
        (Join-Path ${env:ProgramFiles(x86)} "Microsoft Visual Studio\Installer\vswhere.exe"),
        (Join-Path $env:ProgramFiles "Microsoft Visual Studio\Installer\vswhere.exe")
    )

    foreach ($candidate in $candidates) {
        if (Test-Path -LiteralPath $candidate -PathType Leaf) {
            return (Resolve-Path -LiteralPath $candidate).Path
        }
    }

    throw "vswhere.exe was not found. Install Visual Studio 2022 Build Tools with the MSBuild workload."
}

function Find-MSBuild {
    param(
        [string]$ExplicitPath,
        [string]$ExplicitVsWherePath
    )

    if (-not [string]::IsNullOrWhiteSpace($ExplicitPath)) {
        $resolved = Resolve-RequiredFile $ExplicitPath "MSBuild.exe" $repoRoot
    }
    else {
        $vswhere = Find-VsWhere $ExplicitVsWherePath
        $result = & $vswhere `
            -version "[17.0,18.0)" `
            -products * `
            -requires Microsoft.Component.MSBuild `
            -latest `
            -find "MSBuild\**\Bin\MSBuild.exe"
        if ($LASTEXITCODE -ne 0) {
            throw "vswhere.exe failed while locating Visual Studio 2022 MSBuild."
        }

        $resolved = $result |
            Where-Object { -not [string]::IsNullOrWhiteSpace($_) } |
            Select-Object -First 1
        if ([string]::IsNullOrWhiteSpace($resolved)) {
            throw "Visual Studio 2022 MSBuild 17.x was not found. Install the MSBuild workload."
        }

        $resolved = Resolve-RequiredFile $resolved "MSBuild.exe" $repoRoot
    }

    $version = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($resolved)
    if ($version.FileMajorPart -ne 17) {
        throw "MSBuild 17.x is required, but '$resolved' is version $($version.FileVersion)."
    }

    return $resolved
}

function Find-NuGet {
    param([string]$ExplicitPath)

    if (-not [string]::IsNullOrWhiteSpace($ExplicitPath)) {
        return Resolve-RequiredFile $ExplicitPath "nuget.exe" $repoRoot
    }

    $repositoryNuGet = Join-Path $repoRoot "nuget.exe"
    if (Test-Path -LiteralPath $repositoryNuGet -PathType Leaf) {
        return (Resolve-Path -LiteralPath $repositoryNuGet).Path
    }

    $command = Get-Command nuget.exe -ErrorAction SilentlyContinue
    if ($command) {
        return $command.Source
    }

    throw "nuget.exe was not found. Restore the repository copy or pass -NuGetPath."
}

function Find-WindowsSdkWinMd {
    param([string]$ExplicitPath)

    if (-not [string]::IsNullOrWhiteSpace($ExplicitPath)) {
        return Resolve-RequiredFile $ExplicitPath "Windows.winmd" $repoRoot
    }

    $sdkRoots = New-Object System.Collections.Generic.List[string]
    $registryPaths = @(
        "HKLM:\SOFTWARE\WOW6432Node\Microsoft\Microsoft SDKs\Windows\v10.0",
        "HKLM:\SOFTWARE\Microsoft\Microsoft SDKs\Windows\v10.0"
    )

    foreach ($registryPath in $registryPaths) {
        if (Test-Path $registryPath) {
            $installationFolder =
                (Get-ItemProperty -Path $registryPath -Name InstallationFolder).InstallationFolder
            if (-not [string]::IsNullOrWhiteSpace($installationFolder)) {
                $sdkRoots.Add($installationFolder)
            }
        }
    }

    $defaultSdkRoot =
        Join-Path ${env:ProgramFiles(x86)} "Windows Kits\10"
    $sdkRoots.Add($defaultSdkRoot)

    $candidates = foreach ($sdkRoot in $sdkRoots | Select-Object -Unique) {
        $metadataRoot = Join-Path $sdkRoot "UnionMetadata"
        if (-not (Test-Path -LiteralPath $metadataRoot -PathType Container)) {
            continue
        }

        Get-ChildItem -LiteralPath $metadataRoot -Directory |
            ForEach-Object {
                $version = $null
                if ([Version]::TryParse($_.Name, [ref]$version)) {
                    $winMd = Join-Path $_.FullName "Windows.winmd"
                    if (Test-Path -LiteralPath $winMd -PathType Leaf) {
                        [PSCustomObject]@{
                            Version = $version
                            Path = $winMd
                        }
                    }
                }
            }
    }

    $selected = $candidates |
        Sort-Object Version -Descending |
        Select-Object -First 1
    if (-not $selected) {
        throw "Windows SDK metadata was not found. Install the Windows 10 or 11 SDK."
    }

    return (Resolve-Path -LiteralPath $selected.Path).Path
}

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$solutionPath = Join-Path $repoRoot "LMReplacer.sln"
$packagesPath = Join-Path $repoRoot "packages"
$resolvedMSBuild = Find-MSBuild $MSBuildPath $VsWherePath
$resolvedWindowsWinMd = Find-WindowsSdkWinMd $WindowsSdkWinMdPath
$frameworkRoot = Join-Path $env:WINDIR "Microsoft.NET\Framework\v4.0.30319"
$frameworkWindowsRuntime =
    Resolve-RequiredFile `
        (Join-Path $frameworkRoot "System.Runtime.WindowsRuntime.dll") `
        "System.Runtime.WindowsRuntime.dll" `
        $repoRoot
$frameworkInteropWindowsRuntime =
    Resolve-RequiredFile `
        (Join-Path $frameworkRoot "System.Runtime.InteropServices.WindowsRuntime.dll") `
        "System.Runtime.InteropServices.WindowsRuntime.dll" `
        $repoRoot

Write-Host "MSBuild: $resolvedMSBuild"
Write-Host "Windows SDK metadata: $resolvedWindowsWinMd"

if (-not $SkipRestore) {
    $resolvedNuGet = Find-NuGet $NuGetPath
    Write-Host "NuGet: $resolvedNuGet"
    & $resolvedNuGet restore $solutionPath `
        -NonInteractive `
        -PackagesDirectory $packagesPath `
        -MSBuildPath (Split-Path -Parent $resolvedMSBuild)
    if ($LASTEXITCODE -ne 0) {
        throw "NuGet package restore failed with exit code $LASTEXITCODE."
    }
}

$msbuildArguments = @(
    $solutionPath,
    "/t:Build",
    "/p:Configuration=Release",
    "/p:VisualStudioVersion=17.0",
    "/p:WindowsSdkWinMdPath=$resolvedWindowsWinMd",
    "/p:FrameworkWindowsRuntimePath=$frameworkWindowsRuntime",
    "/p:FrameworkInteropWindowsRuntimePath=$frameworkInteropWindowsRuntime",
    "/m",
    "/nologo"
)

& $resolvedMSBuild @msbuildArguments
if ($LASTEXITCODE -ne 0) {
    throw "Release build failed with exit code $LASTEXITCODE."
}


$buildInfoPath = Join-Path $repoRoot "LMReplacer\obj\Release\BuildInfo.g.cs"
if (-not (Test-Path -LiteralPath $buildInfoPath -PathType Leaf)) {
    throw "Generated build info was not found: $buildInfoPath"
}

$buildInfo = Get-Content -Raw -LiteralPath $buildInfoPath
$timestampMatch = [regex]::Match($buildInfo, 'BuildTimestampUtc\s*=\s*"([^"]+)"')
if (-not $timestampMatch.Success) {
    throw "Generated build timestamp was not found in $buildInfoPath"
}

$buildTimestampUtc = $timestampMatch.Groups[1].Value
$manifestPath = Join-Path $repoRoot "WebPrototype\updates\LMReplacer\manifest.json"
$manifestDir = Split-Path -Parent $manifestPath
if (-not (Test-Path -LiteralPath $manifestDir -PathType Container)) {
    New-Item -ItemType Directory -Force -Path $manifestDir | Out-Null
}

if (Test-Path -LiteralPath $manifestPath -PathType Leaf) {
    $manifest = Get-Content -Raw -Encoding UTF8 -LiteralPath $manifestPath | ConvertFrom-Json
}
else {
    $manifest = [pscustomobject]@{}
}

function Set-ManifestProperty {
    param(
        [Parameter(Mandatory = $true)]
        [psobject]$Manifest,

        [Parameter(Mandatory = $true)]
        [string]$Name,

        [Parameter(Mandatory = $true)]
        $Value
    )

    if ($Manifest.PSObject.Properties[$Name]) {
        $Manifest.$Name = $Value
    }
    else {
        Add-Member -InputObject $Manifest -NotePropertyName $Name -NotePropertyValue $Value
    }
}

Set-ManifestProperty $manifest "build_date" $buildTimestampUtc
Set-ManifestProperty $manifest "required_files" @("LMReplacer.exe", "LMReplacer.exe.config")

$manifestJson = $manifest | ConvertTo-Json -Depth 10
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText($manifestPath, $manifestJson + "`r`n", $utf8NoBom)

Write-Host "Update manifest build_date synchronized: $buildTimestampUtc"
Write-Host "Release build completed: LMReplacer\bin\Release\LMReplacer.exe"
