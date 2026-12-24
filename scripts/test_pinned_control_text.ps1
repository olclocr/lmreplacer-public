param([switch]$PresetsOnly, [switch]$CoordinatesOnly, [switch]$PopupOnly)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$csc = 'C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\MSBuild\Current\Bin\Roslyn\csc.exe'
$buildDir = Join-Path $repoRoot 'LMReplacer\bin\Debug'
$sandboxRoot = Join-Path $repoRoot '.review_tmp'
$workDir = Join-Path $sandboxRoot ('pinned-text-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $workDir | Out-Null
try {
    Copy-Item -LiteralPath (Join-Path $buildDir 'LMReplacer.exe') -Destination $workDir
    Copy-Item -LiteralPath (Join-Path $buildDir 'LMReplacer.exe.config') -Destination $workDir
    Get-ChildItem -LiteralPath $buildDir -Filter *.dll | Copy-Item -Destination $workDir
    $local = Get-Content -Raw -Encoding UTF8 (Join-Path $repoRoot 'source\default_settings.local.json') | ConvertFrom-Json
    $local.bootstrap_webhub_url = ''
    $local.server_settings.prompt_hub_url = ''
    $local | ConvertTo-Json -Depth 30 | Set-Content -LiteralPath (Join-Path $workDir 'default_settings.local.json') -Encoding UTF8
    $json = Join-Path $workDir 'Newtonsoft.Json.dll'
    if (-not (Test-Path -LiteralPath $json)) {
        Copy-Item -LiteralPath (Join-Path $repoRoot 'packages\Newtonsoft.Json.13.0.4\lib\net45\Newtonsoft.Json.dll') -Destination $json
    }
    $frameworkDir = 'C:/Program Files (x86)/Reference Assemblies/Microsoft/Framework/.NETFramework/v4.8'
    $output = Join-Path $workDir 'PinnedControlTextHarness.exe'
    $app = Join-Path $workDir 'LMReplacer.exe'
    Copy-Item -LiteralPath (Join-Path $buildDir 'LMReplacer.exe.config') -Destination ($output + '.config')
    & $csc /nologo (Join-Path $PSScriptRoot 'ContractTestRuntime.cs') /target:exe /out:$output /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll /reference:$app /reference:$json /reference:"$frameworkDir/UIAutomationClient.dll" /reference:"$frameworkDir/UIAutomationTypes.dll" /reference:"$frameworkDir/WindowsBase.dll" (Join-Path $PSScriptRoot 'PinnedControlTextHarness.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Pinned control text harness compilation failed.' }
    if ($PopupOnly) { & $output $workDir '--popup-only' }
    elseif ($CoordinatesOnly) { & $output $workDir '--coordinates-only' }
    elseif ($PresetsOnly) { & $output $workDir '--presets-only' }
    else { & $output $workDir }
    if ($LASTEXITCODE -ne 0) { throw 'Pinned control text behavior verification failed.' }
}
finally {
    $resolvedWork = [IO.Path]::GetFullPath($workDir)
    $resolvedRoot = [IO.Path]::GetFullPath($sandboxRoot).TrimEnd('\') + '\'
    if ($resolvedWork.StartsWith($resolvedRoot, [StringComparison]::OrdinalIgnoreCase) -and
        (Split-Path $resolvedWork -Leaf).StartsWith('pinned-text-')) {
        Remove-Item -LiteralPath $resolvedWork -Recurse -Force
    }
}
