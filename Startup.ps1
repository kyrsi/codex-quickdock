param(
    [ValidateSet('Enable', 'Disable', 'Status')]
    [string]$Action = 'Status'
)

$ErrorActionPreference = 'Stop'
$folder = [Environment]::GetFolderPath('Startup')
$shortcut = Join-Path $folder 'Codex QuickDock.lnk'
$target = Join-Path $PSScriptRoot 'dist\QuickDock.exe'
$shell = New-Object -ComObject WScript.Shell

if (Test-Path -LiteralPath $shortcut) {
    $existing = $shell.CreateShortcut($shortcut)
    if ($existing.TargetPath -ne $target -or $existing.Arguments -ne '--follow') {
        throw "Another shortcut already uses $shortcut. No change made."
    }
    if ($Action -eq 'Disable') {
        Remove-Item -LiteralPath $shortcut
    }
} elseif ($Action -eq 'Enable') {
    if (!(Test-Path -LiteralPath $target -PathType Leaf)) { throw "Missing $target" }
    $link = $shell.CreateShortcut($shortcut)
    $link.TargetPath = $target
    $link.WorkingDirectory = Split-Path -Parent $target
    $link.Arguments = '--follow'
    $link.Description = 'Attach QuickDock when the Codex desktop window opens'
    $link.Save()
}

if (Test-Path -LiteralPath $shortcut) {
    $check = $shell.CreateShortcut($shortcut)
    if ($check.TargetPath -ne $target -or $check.Arguments -ne '--follow') { throw 'Shortcut verification failed' }
    Write-Output "Enabled: $shortcut -> $($check.TargetPath) $($check.Arguments)"
} else {
    Write-Output 'Disabled'
}
