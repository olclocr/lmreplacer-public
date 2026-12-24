param()
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$csc = 'C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\MSBuild\Current\Bin\Roslyn\csc.exe'
$buildDir = Join-Path $repoRoot 'LMReplacer\bin\Debug'
$sandboxRoot = Join-Path $repoRoot '.review_tmp'
$workDir = Join-Path $sandboxRoot ('lmreplacer-system-prompts-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $sandboxRoot | Out-Null
New-Item -ItemType Directory -Path $workDir | Out-Null
try {
    # The harness and application assembly both run from this new directory.
    # SettingsService uses AppDomain.CurrentDomain.BaseDirectory; the harness
    # refuses all writes unless every actual settings path is inside workDir.
    Copy-Item -LiteralPath (Join-Path $buildDir 'LMReplacer.exe') -Destination $workDir
    Copy-Item -LiteralPath (Join-Path $buildDir 'LMReplacer.exe.config') -Destination $workDir
    Copy-Item -LiteralPath (Join-Path $repoRoot 'source\default_settings.local.json') -Destination $workDir
    Get-ChildItem -LiteralPath $buildDir -Filter *.dll | Copy-Item -Destination $workDir
    $json = Join-Path $workDir 'Newtonsoft.Json.dll'
    if (-not (Test-Path -LiteralPath $json)) {
        Copy-Item -LiteralPath (Join-Path $repoRoot 'packages\Newtonsoft.Json.13.0.4\lib\net45\Newtonsoft.Json.dll') -Destination $json
    }
    $output = Join-Path $workDir 'SystemPromptMarkdownContract.exe'
    $app = Join-Path $workDir 'LMReplacer.exe'
    Copy-Item -LiteralPath (Join-Path $buildDir 'LMReplacer.exe.config') -Destination ($output + '.config')
    & $csc /nologo (Join-Path $PSScriptRoot 'ContractTestRuntime.cs') /target:exe /out:$output /reference:System.dll /reference:System.Core.dll /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Net.Http.dll /reference:$json /reference:$app (Join-Path $PSScriptRoot 'SystemPromptMarkdownContractHarness.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Harness compilation failed.' }
    & $output $workDir $sandboxRoot
    if ($LASTEXITCODE -ne 0) { throw 'System prompt / Markdown contract failed.' }
    Copy-Item -LiteralPath (Join-Path $workDir 'math-preview.png') -Destination (Join-Path $sandboxRoot 'markdown-math-preview.png')
}
finally {
    $resolvedWork = [IO.Path]::GetFullPath($workDir)
    $tempRoot = [IO.Path]::GetFullPath($sandboxRoot).TrimEnd('\') + '\'
    if ($resolvedWork.StartsWith($tempRoot, [StringComparison]::OrdinalIgnoreCase) -and
        (Split-Path $resolvedWork -Leaf).StartsWith('lmreplacer-system-prompts-')) {
        Remove-Item -LiteralPath $resolvedWork -Recurse -Force
    }
}
