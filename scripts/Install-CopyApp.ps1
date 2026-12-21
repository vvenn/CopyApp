<#
.SYNOPSIS
    GUI & CLI Installer for CopyApp MSIX supporting Install, Repair, and Uninstall.
.EXAMPLE
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File Install-CopyApp.ps1
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File Install-CopyApp.ps1 -Action Install
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File Install-CopyApp.ps1 -Action Repair
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File Install-CopyApp.ps1 -Action Uninstall -RemoveCertificate
#>
[CmdletBinding()]
param(
    [ValidateSet("Gui", "Install", "Repair", "Uninstall")]
    [string]$Action = "Gui",

    [switch]$RemoveCertificate,

    [switch]$NoLaunch
)

$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$cerPath = Join-Path $scriptDir "CopyAppDev.cer"
$packageName = "CopyApp.Desktop"
$msixFile = Get-ChildItem -Path $scriptDir -Filter "CopyApp_*.msix" -ErrorAction SilentlyContinue |
    Sort-Object LastWriteTime -Descending |
    Select-Object -First 1

function Get-CertInfo {
    if (-not (Test-Path $cerPath)) { return $null }
    return New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($cerPath)
}

function Test-CertTrusted([string]$thumbprint) {
    if ([string]::IsNullOrWhiteSpace($thumbprint)) { return $false }
    return (Test-Path "Cert:\LocalMachine\TrustedPeople\$thumbprint") -and (Test-Path "Cert:\LocalMachine\Root\$thumbprint")
}

function Invoke-ElevatedScript([string]$scriptBlockText) {
    $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($scriptBlockText))
    $proc = Start-Process -FilePath "powershell.exe" `
        -ArgumentList "-NoProfile", "-ExecutionPolicy", "Bypass", "-WindowStyle", "Hidden", "-EncodedCommand", $encoded `
        -Verb RunAs -Wait -PassThru
    if ($proc.ExitCode -ne 0) {
        throw "Elevated action failed or was cancelled (exit code $($proc.ExitCode))."
    }
}

function Ensure-CertificateTrusted([Action[string]]$log, [switch]$ForceReimport) {
    $certObj = Get-CertInfo
    if (-not $certObj) {
        throw "Certificate file (CopyAppDev.cer) not found in $scriptDir."
    }

    if (-not $ForceReimport -and (Test-CertTrusted $certObj.Thumbprint)) {
        $log.Invoke("Certificate $($certObj.Subject) is already trusted (valid until $($certObj.NotAfter.ToString('yyyy-MM-dd'))).")
        return
    }

    $log.Invoke("Importing certificate $($certObj.Subject) into LocalMachine TrustedPeople & Root (UAC prompt)...")
    $escapedCer = $cerPath.Replace("'", "''")
    Invoke-ElevatedScript @"
`$ErrorActionPreference = 'Stop'
Import-Certificate -FilePath '$escapedCer' -CertStoreLocation 'Cert:\LocalMachine\TrustedPeople' | Out-Null
Import-Certificate -FilePath '$escapedCer' -CertStoreLocation 'Cert:\LocalMachine\Root' | Out-Null
"@
    $log.Invoke("Certificate trusted successfully (valid until $($certObj.NotAfter.ToString('yyyy-MM-dd'))).")
}

function Remove-DevCertificate([Action[string]]$log) {
    $certObj = Get-CertInfo
    $thumbprint = if ($certObj) { $certObj.Thumbprint } else { $null }
    $log.Invoke("Removing CopyAppDev certificate from LocalMachine stores (UAC prompt)...")
    $filterExpr = if ($thumbprint) {
        "`$_.Thumbprint -eq '$thumbprint' -or `$_.Subject -eq 'CN=CopyAppDev'"
    } else {
        "`$_.Subject -eq 'CN=CopyAppDev'"
    }
    Invoke-ElevatedScript @"
`$ErrorActionPreference = 'SilentlyContinue'
Get-ChildItem Cert:\LocalMachine\TrustedPeople | Where-Object { $filterExpr } | Remove-Item -Force
Get-ChildItem Cert:\LocalMachine\Root | Where-Object { $filterExpr } | Remove-Item -Force
"@
    $log.Invoke("Development certificate removed.")
}

function Stop-RunningCopyApp {
    Get-Process -Name "CopyApp" -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
}

function Launch-CopyApp([Action[string]]$log) {
    if ($NoLaunch) { return }
    $pkg = Get-AppxPackage -Name $packageName -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($pkg) {
        $log.Invoke("Launching CopyApp...")
        Start-Process "shell:AppsFolder\$($pkg.PackageFamilyName)!App"
    }
}

function Backup-LocalDatabase([Action[string]]$log) {
    $pkg = Get-AppxPackage -Name $packageName -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $pkg) { return $null }
    $localState = Join-Path $env:LOCALAPPDATA "Packages\$($pkg.PackageFamilyName)\LocalState"
    $dbFile = Join-Path $localState "copyapp.db"
    $ptrFile = Join-Path $localState "db_path.txt"
    if (-not (Test-Path $dbFile) -and -not (Test-Path $ptrFile)) { return $null }

    $backupDir = Join-Path $env:TEMP "CopyApp_Backup_$([Guid]::NewGuid().ToString('N'))"
    New-Item -ItemType Directory -Path $backupDir -Force | Out-Null
    Get-ChildItem -Path $localState -Filter "copyapp.db*" -ErrorAction SilentlyContinue |
        Copy-Item -Destination $backupDir -Force
    if (Test-Path $ptrFile) {
        Copy-Item -Path $ptrFile -Destination $backupDir -Force
    }
    $log.Invoke("Backed up CopyApp database.")
    return $backupDir
}

function Restore-LocalDatabase([string]$backupDir, [Action[string]]$log) {
    if ([string]::IsNullOrWhiteSpace($backupDir) -or -not (Test-Path $backupDir)) { return }
    $pkg = Get-AppxPackage -Name $packageName -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($pkg) {
        $localState = Join-Path $env:LOCALAPPDATA "Packages\$($pkg.PackageFamilyName)\LocalState"
        New-Item -ItemType Directory -Path $localState -Force | Out-Null
        Copy-Item -Path (Join-Path $backupDir "*") -Destination $localState -Force
        $log.Invoke("Restored CopyApp database.")
    }
    Remove-Item -Path $backupDir -Recurse -Force -ErrorAction SilentlyContinue
}

function Invoke-InstallAction([Action[string]]$log) {
    if (-not $msixFile) { throw "MSIX package (CopyApp_*.msix) not found in $scriptDir." }
    Stop-RunningCopyApp
    Ensure-CertificateTrusted $log

    $existing = Get-AppxPackage -Name $packageName -ErrorAction SilentlyContinue
    $backupDir = $null
    if ($existing) {
        $backupDir = Backup-LocalDatabase $log
        $log.Invoke("Replacing existing CopyApp package...")
        $existing | Remove-AppxPackage
        Start-Sleep -Milliseconds 400
    }

    $log.Invoke("Installing $($msixFile.Name)...")
    Add-AppxPackage -Path $msixFile.FullName -ForceApplicationShutdown
    Restore-LocalDatabase $backupDir $log
    $log.Invoke("CopyApp installed successfully!")
    Launch-CopyApp $log
}

function Invoke-RepairAction([Action[string]]$log) {
    if (-not $msixFile) { throw "MSIX package (CopyApp_*.msix) not found in $scriptDir." }
    Stop-RunningCopyApp
    Ensure-CertificateTrusted $log -ForceReimport

    $backupDir = Backup-LocalDatabase $log
    $existing = Get-AppxPackage -Name $packageName -ErrorAction SilentlyContinue
    if ($existing) {
        $log.Invoke("Removing existing package registration for clean repair...")
        $existing | Remove-AppxPackage
        Start-Sleep -Milliseconds 500
    }

    $log.Invoke("Reinstalling $($msixFile.Name)...")
    Add-AppxPackage -Path $msixFile.FullName -ForceApplicationShutdown
    Restore-LocalDatabase $backupDir $log
    $log.Invoke("CopyApp repaired and reinstalled successfully!")
    Launch-CopyApp $log
}

function Invoke-UninstallAction([Action[string]]$log, [bool]$deleteCert) {
    Stop-RunningCopyApp
    $existing = Get-AppxPackage -Name $packageName -ErrorAction SilentlyContinue
    if ($existing) {
        $log.Invoke("Uninstalling CopyApp...")
        $existing | Remove-AppxPackage
        $log.Invoke("CopyApp uninstalled successfully.")
    } else {
        $log.Invoke("CopyApp is not currently installed.")
    }

    if ($deleteCert) {
        Remove-DevCertificate $log
    }
}

# Non-interactive CLI mode
if ($Action -ne "Gui") {
    $cliLog = [Action[string]]{ param($m) Write-Host "==> $m" }
    switch ($Action) {
        "Install"   { Invoke-InstallAction $cliLog }
        "Repair"    { Invoke-RepairAction $cliLog }
        "Uninstall" { Invoke-UninstallAction $cliLog $RemoveCertificate.IsPresent }
    }
    exit 0
}

# GUI Installer Mode (WinForms)
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
[System.Windows.Forms.Application]::EnableVisualStyles()

$form = New-Object System.Windows.Forms.Form
$form.Text = "CopyApp Installer"
$form.Size = New-Object System.Drawing.Size(500, 390)
$form.StartPosition = "CenterScreen"
$form.FormBorderStyle = "FixedDialog"
$form.MaximizeBox = $false
$form.BackColor = [System.Drawing.Color]::FromArgb(249, 249, 251)
$form.Font = New-Object System.Drawing.Font("Segoe UI", 9.5)

$titleLabel = New-Object System.Windows.Forms.Label
$titleLabel.Text = "CopyApp Setup (WinUI 3 MSIX)"
$titleLabel.Font = New-Object System.Drawing.Font("Segoe UI Semibold", 14)
$titleLabel.Location = New-Object System.Drawing.Point(20, 16)
$titleLabel.AutoSize = $true
$form.Controls.Add($titleLabel)

$statusLabel = New-Object System.Windows.Forms.Label
$statusLabel.Location = New-Object System.Drawing.Point(22, 50)
$statusLabel.Size = New-Object System.Drawing.Size(440, 44)
$statusLabel.ForeColor = [System.Drawing.Color]::FromArgb(75, 85, 99)
$form.Controls.Add($statusLabel)

$btnInstall = New-Object System.Windows.Forms.Button
$btnInstall.Text = "Install"
$btnInstall.Size = New-Object System.Drawing.Size(136, 38)
$btnInstall.Location = New-Object System.Drawing.Point(22, 106)
$btnInstall.BackColor = [System.Drawing.Color]::FromArgb(0, 103, 192)
$btnInstall.ForeColor = [System.Drawing.Color]::White
$btnInstall.FlatStyle = "Flat"
$btnInstall.FlatAppearance.BorderSize = 0
$form.Controls.Add($btnInstall)

$btnRepair = New-Object System.Windows.Forms.Button
$btnRepair.Text = "Repair"
$btnRepair.Size = New-Object System.Drawing.Size(136, 38)
$btnRepair.Location = New-Object System.Drawing.Point(172, 106)
$btnRepair.BackColor = [System.Drawing.Color]::FromArgb(240, 242, 246)
$btnRepair.FlatStyle = "Flat"
$form.Controls.Add($btnRepair)

$btnUninstall = New-Object System.Windows.Forms.Button
$btnUninstall.Text = "Uninstall"
$btnUninstall.Size = New-Object System.Drawing.Size(136, 38)
$btnUninstall.Location = New-Object System.Drawing.Point(322, 106)
$btnUninstall.BackColor = [System.Drawing.Color]::FromArgb(253, 236, 236)
$btnUninstall.ForeColor = [System.Drawing.Color]::FromArgb(180, 35, 24)
$btnUninstall.FlatStyle = "Flat"
$form.Controls.Add($btnUninstall)

$chkRemoveCert = New-Object System.Windows.Forms.CheckBox
$chkRemoveCert.Text = "Also remove CopyAppDev certificate on Uninstall"
$chkRemoveCert.Location = New-Object System.Drawing.Point(22, 156)
$chkRemoveCert.AutoSize = $true
$form.Controls.Add($chkRemoveCert)

$logBox = New-Object System.Windows.Forms.TextBox
$logBox.Multiline = $true
$logBox.ReadOnly = $true
$logBox.ScrollBars = "Vertical"
$logBox.Location = New-Object System.Drawing.Point(22, 188)
$logBox.Size = New-Object System.Drawing.Size(436, 142)
$logBox.Font = New-Object System.Drawing.Font("Consolas", 8.5)
$logBox.BackColor = [System.Drawing.Color]::White
$form.Controls.Add($logBox)

$appendLog = [Action[string]]{
    param($msg)
    $ts = (Get-Date).ToString("HH:mm:ss")
    $logBox.AppendText("[$ts] $msg`r`n")
    [System.Windows.Forms.Application]::DoEvents()
}

function Refresh-Status {
    $pkg = Get-AppxPackage -Name $packageName -ErrorAction SilentlyContinue | Select-Object -First 1
    $certObj = Get-CertInfo
    $certLine = if ($certObj) {
        $trusted = if (Test-CertTrusted $certObj.Thumbprint) { "Trusted" } else { "Not yet trusted" }
        "Certificate: $($certObj.Subject) ($trusted, valid until $($certObj.NotAfter.ToString('yyyy-MM-dd')))"
    } else {
        "Certificate: CopyAppDev.cer not found"
    }

    if ($pkg) {
        $statusLabel.Text = "Status: Installed (v$($pkg.Version))`r`n$certLine"
        $btnInstall.Text = "Update / Install"
        $btnRepair.Enabled = $true
        $btnUninstall.Enabled = $true
    } else {
        $statusLabel.Text = "Status: Not installed`r`n$certLine"
        $btnInstall.Text = "Install"
        $btnRepair.Enabled = $false
        $btnUninstall.Enabled = $false
    }
}

function Set-Busy([bool]$busy) {
    $btnInstall.Enabled = -not $busy
    $btnRepair.Enabled = -not $busy
    $btnUninstall.Enabled = -not $busy
    $chkRemoveCert.Enabled = -not $busy
    $form.UseWaitCursor = $busy
    [System.Windows.Forms.Application]::DoEvents()
}

$btnInstall.Add_Click({
    Set-Busy $true
    try {
        Invoke-InstallAction $appendLog
    } catch {
        $appendLog.Invoke("ERROR: $($_.Exception.Message)")
        [System.Windows.Forms.MessageBox]::Show($_.Exception.Message, "CopyApp Installer", "OK", "Error") | Out-Null
    } finally {
        Set-Busy $false
        Refresh-Status
    }
})

$btnRepair.Add_Click({
    Set-Busy $true
    try {
        Invoke-RepairAction $appendLog
    } catch {
        $appendLog.Invoke("ERROR: $($_.Exception.Message)")
        [System.Windows.Forms.MessageBox]::Show($_.Exception.Message, "CopyApp Installer", "OK", "Error") | Out-Null
    } finally {
        Set-Busy $false
        Refresh-Status
    }
})

$btnUninstall.Add_Click({
    Set-Busy $true
    try {
        Invoke-UninstallAction $appendLog $chkRemoveCert.Checked
    } catch {
        $appendLog.Invoke("ERROR: $($_.Exception.Message)")
        [System.Windows.Forms.MessageBox]::Show($_.Exception.Message, "CopyApp Installer", "OK", "Error") | Out-Null
    } finally {
        Set-Busy $false
        Refresh-Status
    }
})

Refresh-Status
if ($msixFile) {
    $appendLog.Invoke("Ready. Package: $($msixFile.Name)")
} else {
    $appendLog.Invoke("WARNING: CopyApp_*.msix not found next to installer.")
}

[void]$form.ShowDialog()
