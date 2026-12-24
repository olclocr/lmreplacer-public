param([ValidateSet('Debug', 'Release')][string]$Configuration = 'Debug')
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$csc = 'C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\MSBuild\Current\Bin\Roslyn\csc.exe'
$buildDir = Join-Path $repoRoot ('LMReplacer\bin\' + $Configuration)
$sandboxRoot = Join-Path $repoRoot '.review_tmp'
$workDir = Join-Path $sandboxRoot ('workspace-path-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $workDir | Out-Null
try {
    $verifiedWork = [IO.Path]::GetFullPath($workDir).TrimEnd('\') + '\'
    $verifiedSandbox = [IO.Path]::GetFullPath($sandboxRoot).TrimEnd('\') + '\'
    if (-not $verifiedWork.StartsWith($verifiedSandbox, [StringComparison]::OrdinalIgnoreCase)) { throw 'Unsafe fixture root.' }
    $outsideFixture = Join-Path $workDir 'outside-fixture'
    $workspaceFixture = Join-Path $workDir 'ai_workspace'
    foreach ($fixturePath in @($outsideFixture, $workspaceFixture)) {
        if (-not ([IO.Path]::GetFullPath($fixturePath)).StartsWith($verifiedWork, [StringComparison]::OrdinalIgnoreCase)) { throw 'Unsafe fixture target.' }
        New-Item -ItemType Directory -Path $fixturePath | Out-Null
    }
    [IO.File]::WriteAllText((Join-Path $outsideFixture 'sentinel.txt'), 'OUTSIDE SENTINEL')
    New-Item -ItemType Junction -Path (Join-Path $workspaceFixture 'linked') -Target $outsideFixture | Out-Null
    New-Item -ItemType Junction -Path (Join-Path $workDir 'root-junction') -Target $outsideFixture | Out-Null
    Copy-Item -LiteralPath (Join-Path $buildDir 'LMReplacer.exe') -Destination $workDir
    Copy-Item -LiteralPath (Join-Path $buildDir 'LMReplacer.exe.config') -Destination $workDir
    Copy-Item -LiteralPath (Join-Path $repoRoot 'source\default_settings.local.json') -Destination $workDir
    Get-ChildItem -LiteralPath $buildDir -Filter *.dll | Copy-Item -Destination $workDir
    $json = Join-Path $workDir 'Newtonsoft.Json.dll'
    if (-not (Test-Path -LiteralPath $json)) {
        Copy-Item -LiteralPath (Join-Path $repoRoot 'packages\Newtonsoft.Json.13.0.4\lib\net45\Newtonsoft.Json.dll') -Destination $json
    }
    $app = Join-Path $workDir 'LMReplacer.exe'
    $output = Join-Path $workDir 'WorkspaceFileIoContract.exe'
    Copy-Item -LiteralPath (Join-Path $buildDir 'LMReplacer.exe.config') -Destination ($output + '.config')
    & $csc /nologo (Join-Path $PSScriptRoot 'ContractTestRuntime.cs') /target:exe /out:$output /reference:System.dll /reference:System.Core.dll /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:$json /reference:$app (Join-Path $PSScriptRoot 'WorkspaceFileIoContractHarness.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Workspace file IO harness compilation failed.' }
    & $output $workDir $sandboxRoot
    if ($LASTEXITCODE -ne 0) { throw 'Workspace file IO contract failed.' }
}
finally {
    $resolvedWork = [IO.Path]::GetFullPath($workDir)
    $resolvedRoot = [IO.Path]::GetFullPath($sandboxRoot).TrimEnd('\') + '\'
    if ($resolvedWork.StartsWith($resolvedRoot, [StringComparison]::OrdinalIgnoreCase) -and
        (Split-Path $resolvedWork -Leaf).StartsWith('workspace-path-')) {
        foreach ($linkRelative in @('ai_workspace\linked', 'saved-ai_workspace\linked', 'root-junction', 'ai_workspace')) {
            $linkPath = [IO.Path]::GetFullPath((Join-Path $workDir $linkRelative))
            if (-not $linkPath.StartsWith($resolvedWork.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Unsafe link cleanup target.' }
            if ([IO.Directory]::Exists($linkPath) -and (([IO.File]::GetAttributes($linkPath) -band [IO.FileAttributes]::ReparsePoint) -ne 0)) {
                [IO.Directory]::Delete($linkPath)
            }
        }
        Remove-Item -LiteralPath $resolvedWork -Recurse -Force
    }
}
