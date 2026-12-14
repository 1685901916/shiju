param([string]$ExecutablePath)
$ErrorActionPreference = 'Stop'

if (-not $ExecutablePath) {
    $ExecutablePath = Join-Path $PSScriptRoot 'SelectionAssistant.exe'
    if (-not (Test-Path -LiteralPath $ExecutablePath)) {
        $ExecutablePath = Join-Path (Split-Path -Parent $PSScriptRoot) 'artifacts/win-x64/SelectionAssistant.exe'
    }
}
$target = (Resolve-Path -LiteralPath $ExecutablePath).Path
if ([IO.Path]::GetFileName($target) -ne 'SelectionAssistant.exe') { throw 'Select SelectionAssistant.exe.' }
# Unicode code points keep this script compatible with Windows PowerShell 5.1 without a BOM.
$appName = ([string][char]0x62FE) + [char]0x53E5
$shellObject = New-Object -ComObject WScript.Shell
$folders = @(
    @{ Path = [Environment]::GetFolderPath('Desktop'); Arguments = '' },
    @{ Path = [Environment]::GetFolderPath('Programs'); Arguments = '' },
    @{ Path = [Environment]::GetFolderPath('Startup'); Arguments = '--startup' }
)
try {
    foreach ($folder in $folders) {
        [IO.Directory]::CreateDirectory($folder.Path) | Out-Null
        $shortcutPath = Join-Path $folder.Path ($appName + '.lnk')
        $shortcut = $shellObject.CreateShortcut($shortcutPath)
        $shortcut.TargetPath = $target
        $shortcut.Arguments = $folder.Arguments
        $shortcut.WorkingDirectory = Split-Path -Parent $target
        $shortcut.IconLocation = $target + ',0'
        $shortcut.Description = 'Shiju - selection translator'
        $shortcut.Save()
        [Runtime.InteropServices.Marshal]::FinalReleaseComObject($shortcut) | Out-Null
        $check = $shellObject.CreateShortcut($shortcutPath)
        try {
            if ($check.TargetPath -ne $target -or $check.Arguments -ne $folder.Arguments) {
                throw "Shortcut verification failed: $shortcutPath"
            }
        } finally { [Runtime.InteropServices.Marshal]::FinalReleaseComObject($check) | Out-Null }
        Write-Host "Verified: $shortcutPath"
    }
    # Keep this in sync with the app's StartupRegistration toggle. Duplicate startup launches exit quietly.
    $runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
    if (-not (Test-Path $runKey)) { New-Item -Path $runKey -Force | Out-Null }
    $command = '"' + $target + '" --startup'
    New-ItemProperty -Path $runKey -Name Shiju -Value $command -PropertyType String -Force | Out-Null
    if ((Get-ItemPropertyValue -Path $runKey -Name Shiju) -ne $command) { throw 'Startup registration verification failed.' }
    Write-Host 'Done. Desktop and Start menu shortcuts created. Shiju will start in the tray at Windows sign-in.'
} finally { [Runtime.InteropServices.Marshal]::FinalReleaseComObject($shellObject) | Out-Null }
