param()
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$csc = 'C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\MSBuild\Current\Bin\Roslyn\csc.exe'
$buildDir = Join-Path $repoRoot 'LMReplacer\bin\Debug'
$sandboxRoot = Join-Path $repoRoot '.review_tmp'
$workDir = Join-Path $sandboxRoot ('menu-layout-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $workDir | Out-Null
try {
    Copy-Item -LiteralPath (Join-Path $buildDir 'LMReplacer.exe') -Destination $workDir
    Copy-Item -LiteralPath (Join-Path $buildDir 'LMReplacer.exe.config') -Destination $workDir
    Copy-Item -LiteralPath (Join-Path $buildDir 'default_settings.local.json') -Destination $workDir
    Get-ChildItem -LiteralPath $buildDir -Filter *.dll | Copy-Item -Destination $workDir
    $sources = @('MainPanelControlForm.cs', 'MainPanelControlForm.MenuLayout.cs', 'MainPanelControlForm.Appearance.cs',
        'MainPanelTransparentButtonSurface.cs', 'ScreenColorPickerForm.cs',
        'DiagnosticMessageBox.cs', 'ApplicationVersionInfo.cs', 'obj\Debug\BuildInfo.g.cs',
        'MainPanelViewState.cs', 'MainPanelMenuGeometry.cs', 'IMainPanelViewActions.cs', 'MainPanelPromptSelectionItem.cs', 'FixedBorderButton.cs',
        'CenteredEllipsisLabel.cs', 'BorderlessResizeHitTester.cs', 'PromptDropDownButton.cs', 'PromptDropDownButton.Caption.cs', 'PromptDropDownPopupForm.cs', 'TransientMenuInput.cs',
        'MainPanelOverlayForm.cs', 'MainPanelPinnedTargetMarkerForm.cs') | ForEach-Object { Join-Path $repoRoot ('LMReplacer\' + $_) }
    # Use the production settings model; compile only the internal color catalog needed by the linked views.
    $settingsSource = [IO.File]::ReadAllText((Join-Path $repoRoot 'LMReplacer\MainPanelSettings.cs'))
    $catalogStart = $settingsSource.IndexOf('    internal static class CaptureOverlayColorCatalog', [StringComparison]::Ordinal)
    $namespaceEnd = $settingsSource.LastIndexOf('}')
    if ($catalogStart -lt 0 -or $namespaceEnd -le $catalogStart) { throw 'Overlay color catalog source boundary was not found.' }
    $catalogPath = Join-Path $workDir 'CaptureOverlayColorCatalog.cs'
    $catalogSource = "namespace LMReplacer`r`n{`r`n" + $settingsSource.Substring($catalogStart, $namespaceEnd - $catalogStart) + "}`r`n"
    [IO.File]::WriteAllText($catalogPath, $catalogSource, (New-Object Text.UTF8Encoding($false)))
    $sources += $catalogPath
    $output = Join-Path $workDir 'MainPanelMenuLayout.exe'
    $app = Join-Path $workDir 'LMReplacer.exe'
    Copy-Item -LiteralPath (Join-Path $buildDir 'LMReplacer.exe.config') -Destination ($output + '.config')
    & $csc /nologo (Join-Path $PSScriptRoot 'ContractTestRuntime.cs') /debug:full /nowarn:0436 /target:exe /out:$output /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll /reference:$app $sources (Join-Path $PSScriptRoot 'MainPanelMenuLayoutHarness.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Menu layout harness compilation failed.' }
    & $output $workDir
    if ($LASTEXITCODE -ne 0) { throw 'Menu layout behavior verification failed.' }
    Get-ChildItem -LiteralPath $workDir -Filter *.png | Copy-Item -Destination $sandboxRoot
}
finally {
    $resolvedWork = [IO.Path]::GetFullPath($workDir)
    $resolvedRoot = [IO.Path]::GetFullPath($sandboxRoot).TrimEnd('\') + '\'
    if ($resolvedWork.StartsWith($resolvedRoot, [StringComparison]::OrdinalIgnoreCase) -and
        (Split-Path $resolvedWork -Leaf).StartsWith('menu-layout-')) {
        Remove-Item -LiteralPath $resolvedWork -Recurse -Force
    }
}
