param([ValidateSet('Debug', 'Release')][string]$Configuration = 'Debug', [string]$PythonExecutable = '')
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$csc = 'C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\MSBuild\Current\Bin\Roslyn\csc.exe'
$buildDir = Join-Path $repoRoot ('LMReplacer\bin\' + $Configuration)
$sandboxRoot = Join-Path $repoRoot '.review_tmp'
$workDir = Join-Path $sandboxRoot ('hub-defaults-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $workDir | Out-Null
try {
    Copy-Item -LiteralPath (Join-Path $buildDir 'LMReplacer.exe') -Destination $workDir
    Copy-Item -LiteralPath (Join-Path $buildDir 'LMReplacer.exe.config') -Destination $workDir
    Copy-Item -LiteralPath (Join-Path $repoRoot 'source\default_settings.local.json') -Destination $workDir
    Get-ChildItem -LiteralPath $buildDir -Filter *.dll | Copy-Item -Destination $workDir
    $json = Join-Path $workDir 'Newtonsoft.Json.dll'
    if (-not (Test-Path -LiteralPath $json)) {
        Copy-Item -LiteralPath (Join-Path $repoRoot 'packages\Newtonsoft.Json.13.0.4\lib\net45\Newtonsoft.Json.dll') -Destination $json
    }
    if ([string]::IsNullOrWhiteSpace($PythonExecutable)) {
        $PythonExecutable = Join-Path $repoRoot '.review_tmp\refactor-web-venv\Scripts\python.exe'
        if (-not (Test-Path -LiteralPath $PythonExecutable)) { $PythonExecutable = (Get-Command python -ErrorAction Stop).Source }
    }
    $fixturePath = Join-Path $workDir 'hub-default-responses.json'
    $previousOutput = $env:LMR_DEFAULT_CONTRACT_OUTPUT
    try {
        $env:LMR_DEFAULT_CONTRACT_OUTPUT = $fixturePath
        & $PythonExecutable -m pytest (Join-Path $repoRoot 'WebPrototype\test_defaults_desktop_contract.py') -q -s
        if ($LASTEXITCODE -ne 0) { throw 'Actual Hub defaults fixture verification failed.' }
    }
    finally {
        if ($null -eq $previousOutput) { Remove-Item Env:\LMR_DEFAULT_CONTRACT_OUTPUT -ErrorAction SilentlyContinue }
        else { $env:LMR_DEFAULT_CONTRACT_OUTPUT = $previousOutput }
    }
    $app = Join-Path $workDir 'LMReplacer.exe'
    $output = Join-Path $workDir 'HubDefaultsDesktopContract.exe'
    Copy-Item -LiteralPath (Join-Path $buildDir 'LMReplacer.exe.config') -Destination ($output + '.config')
    & $csc /nologo (Join-Path $PSScriptRoot 'ContractTestRuntime.cs') /target:exe /out:$output /reference:System.dll /reference:System.Core.dll /reference:System.Net.Http.dll /reference:System.Security.dll /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:$json /reference:$app (Join-Path $PSScriptRoot 'HubDefaultsDesktopContractHarness.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Hub/desktop defaults harness compilation failed.' }
    & $output $workDir $sandboxRoot $fixturePath
    if ($LASTEXITCODE -ne 0) { throw 'Hub/desktop defaults contract failed.' }
}
finally {
    $resolvedWork = [IO.Path]::GetFullPath($workDir)
    $resolvedRoot = [IO.Path]::GetFullPath($sandboxRoot).TrimEnd('\') + '\'
    if ($resolvedWork.StartsWith($resolvedRoot, [StringComparison]::OrdinalIgnoreCase) -and
        (Split-Path $resolvedWork -Leaf).StartsWith('hub-defaults-')) {
        Remove-Item -LiteralPath $resolvedWork -Recurse -Force
    }
}
