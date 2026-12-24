param(
    [int]$ProcessId,
    [string]$AppDir,
    [string]$StageDir,
    [string]$ExePath,
    [switch]$SkipProcessWait,
    [switch]$SuppressFailureDialog,
    [string]$FailAfterFile
)

$ErrorActionPreference = 'Stop'
$logPath = Join-Path $StageDir 'update_result.log'
$files = @('LMReplacer.exe', 'LMReplacer.exe.config')
$entries = @()
$originallyPresent = @{}
$backupDir = $null
$applyStarted = $false

function Write-UpdateLog([string]$message) {
    try {
        $timestamp = Get-Date -Format 'yyyy-MM-dd HH:mm:ss'
        Add-Content -LiteralPath $logPath -Value "[$timestamp] $message" -ErrorAction Stop
    } catch {
        [Console]::Error.WriteLine("Update log warning: $($_.Exception.Message)")
    }
}

function Get-FileSha256([string]$path) {
    return (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash
}

function Set-FileAtomically([string]$source, [string]$target) {
    $source = [System.IO.Path]::GetFullPath($source)
    $target = [System.IO.Path]::GetFullPath($target)
    $targetDirectory = Split-Path -Parent $target
    $tempPath = Join-Path $targetDirectory (
        '.' + [System.IO.Path]::GetFileName($target) + '.' + [Guid]::NewGuid().ToString('N') + '.tmp'
    )
    $replaceBackupPath = Join-Path $targetDirectory (
        '.' + [System.IO.Path]::GetFileName($target) + '.' + [Guid]::NewGuid().ToString('N') + '.replace-backup.tmp'
    )

    try {
        Copy-Item -LiteralPath $source -Destination $tempPath
        if (Test-Path -LiteralPath $target -PathType Leaf) {
            [System.IO.File]::Replace($tempPath, $target, $replaceBackupPath, $true)
        } elseif (Test-Path -LiteralPath $target) {
            throw "Target path is not a file: $target"
        } else {
            [System.IO.File]::Move($tempPath, $target)
        }
    } finally {
        if (Test-Path -LiteralPath $tempPath) {
            Remove-Item -LiteralPath $tempPath -Force -ErrorAction SilentlyContinue
        }
        if (Test-Path -LiteralPath $replaceBackupPath) {
            Remove-Item -LiteralPath $replaceBackupPath -Force -ErrorAction SilentlyContinue
        }
    }
}

try {
    Write-UpdateLog "Waiting for LMReplacer process $ProcessId to exit."
    if (!$SkipProcessWait) {
        try {
            Wait-Process -Id $ProcessId -Timeout 90 -ErrorAction SilentlyContinue
        } catch {
            Write-UpdateLog "Wait-Process warning: $($_.Exception.Message)"
        }
        Start-Sleep -Milliseconds 800
    }

    foreach ($file in $files) {
        $source = Join-Path $StageDir $file
        $target = Join-Path $AppDir $file
        if (!(Test-Path -LiteralPath $source -PathType Leaf)) {
            throw "Missing staged file: $file"
        }

        if ((Test-Path -LiteralPath $target) -and !(Test-Path -LiteralPath $target -PathType Leaf)) {
            throw "Target path is not a file: $target"
        }

        $entries += [PSCustomObject]@{
            Name = $file
            Source = $source
            Target = $target
        }
    }
    Write-UpdateLog "Preflight completed for $($entries.Count) files."

    $backupRoot = Join-Path $AppDir 'update_backup'
    $backupFolderName = (Get-Date -Format 'yyyyMMdd_HHmmss_fff') + '_' + [Guid]::NewGuid().ToString('N').Substring(0, 8)
    $backupDir = Join-Path $backupRoot $backupFolderName
    New-Item -ItemType Directory -Force -Path $backupDir | Out-Null

    foreach ($entry in $entries) {
        $targetExists = Test-Path -LiteralPath $entry.Target -PathType Leaf
        $originallyPresent[$entry.Name] = $targetExists
        if ($targetExists) {
            $backupPath = Join-Path $backupDir $entry.Name
            Copy-Item -LiteralPath $entry.Target -Destination $backupPath
            if ((Get-FileSha256 $entry.Target) -ne (Get-FileSha256 $backupPath)) {
                throw "Backup verification failed: $($entry.Name)"
            }
        }
    }
    Write-UpdateLog "Backup completed at $backupDir."

    $applyStarted = $true
    foreach ($entry in $entries) {
        Set-FileAtomically $entry.Source $entry.Target
        if ((Get-FileSha256 $entry.Source) -ne (Get-FileSha256 $entry.Target)) {
            throw "Replacement verification failed: $($entry.Name)"
        }

        Write-UpdateLog "Replaced $($entry.Name)"
        if (![string]::IsNullOrWhiteSpace($FailAfterFile) -and
            [string]::Equals($FailAfterFile, $entry.Name, [System.StringComparison]::OrdinalIgnoreCase)) {
            throw "Injected update failure after $($entry.Name)"
        }
    }

    Write-UpdateLog "Restarting LMReplacer."
    Start-Process -FilePath $ExePath
} catch {
    $updateError = $_.Exception
    Write-UpdateLog "Update failed: $($updateError.ToString())"

    $rollbackErrors = New-Object System.Collections.Generic.List[string]
    if ($applyStarted) {
        foreach ($entry in $entries) {
            try {
                if ($originallyPresent[$entry.Name]) {
                    $backupPath = Join-Path $backupDir $entry.Name
                    if (!(Test-Path -LiteralPath $backupPath -PathType Leaf)) {
                        throw "Missing backup file: $($entry.Name)"
                    }

                    Set-FileAtomically $backupPath $entry.Target
                    if ((Get-FileSha256 $backupPath) -ne (Get-FileSha256 $entry.Target)) {
                        throw "Rollback verification failed: $($entry.Name)"
                    }
                } elseif (Test-Path -LiteralPath $entry.Target) {
                    Remove-Item -LiteralPath $entry.Target -Force
                }
            } catch {
                $rollbackErrors.Add("$($entry.Name): $($_.Exception.Message)")
            }
        }

        if ($rollbackErrors.Count -eq 0) {
            Write-UpdateLog "Rollback completed successfully."
        } else {
            Write-UpdateLog "Rollback failed: $($rollbackErrors -join '; ')"
        }
    } else {
        Write-UpdateLog "Rollback was not required because apply had not started."
    }

    if (!$SuppressFailureDialog) {
        Add-Type -AssemblyName System.Windows.Forms
        $rollbackMessage = if ($rollbackErrors.Count -eq 0) {
            "기존 파일로 복원했습니다."
        } else {
            "일부 파일 복원에 실패했습니다. update_result.log와 update_backup을 확인해 주세요."
        }
        [System.Windows.Forms.MessageBox]::Show(
            "업데이트 적용 중 오류가 발생했습니다.`n$($updateError.Message)`n$rollbackMessage",
            "LMReplacer 업데이트",
            [System.Windows.Forms.MessageBoxButtons]::OK,
            [System.Windows.Forms.MessageBoxIcon]::Error
        ) | Out-Null
    }

    exit 1
}

exit 0
