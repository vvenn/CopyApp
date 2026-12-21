<#
.SYNOPSIS
    Builds CopyApp (WinUI 3 + Windows App SDK 1.8) and packages it into a signed self-contained MSIX installer
    with merged WinRT activatable class registrations and one-click Install/Repair/Uninstall GUI.
.EXAMPLE
    pwsh -File scripts/build-msix.ps1 -Configuration Release -Platform x64
#>
[CmdletBinding()]
param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release",

    [ValidateSet("x64", "ARM64")]
    [string]$Platform = "x64",

    [int]$CertValidityYears = 5,

    [switch]$SkipSign
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$projectPath = Join-Path $repoRoot "src\CopyApp\CopyApp.csproj"
$rid = if ($Platform -eq "ARM64") { "win-arm64" } else { "win-x64" }
$publishDir = Join-Path $repoRoot "artifacts\publish\$rid"
$stageDir = Join-Path $repoRoot "artifacts\msix-stage\$rid"
$outputDir = Join-Path $repoRoot "artifacts\msix"
$msixPath = Join-Path $outputDir "CopyApp_1.0.0.0_$Platform.msix"

# Locate Windows SDK tools (makeappx.exe, signtool.exe)
$kitsRoot = "${env:ProgramFiles(x86)}\Windows Kits\10\bin"
$sdkBin = Get-ChildItem $kitsRoot -Directory -ErrorAction SilentlyContinue |
    Where-Object { $_.Name -match '^\d+\.\d+\.\d+\.\d+$' } |
    Sort-Object { [version]$_.Name } -Descending |
    ForEach-Object { Join-Path $_.FullName "x64" } |
    Where-Object { Test-Path (Join-Path $_ "makeappx.exe") } |
    Select-Object -First 1

if (-not $sdkBin) {
    throw "Windows 10/11 SDK (makeappx.exe) not found under $kitsRoot."
}

$makeAppx = Join-Path $sdkBin "makeappx.exe"
$signTool = Join-Path $sdkBin "signtool.exe"

Write-Host "==> Publishing CopyApp ($Configuration | $Platform | $rid | MSIX self-contained)..." -ForegroundColor Cyan
if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }
if (Test-Path $stageDir) { Remove-Item $stageDir -Recurse -Force }
New-Item -ItemType Directory -Path $outputDir -Force | Out-Null

dotnet publish $projectPath `
    -c $Configuration `
    -r $rid `
    -p:Platform=$Platform `
    -p:WindowsPackageType=MSIX `
    -p:WindowsAppSDKSelfContained=true `
    -p:SelfContained=true `
    -p:PublishTrimmed=false `
    -o $publishDir

if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE"
}

Write-Host "==> Preparing MSIX staging folder..." -ForegroundColor Cyan
New-Item -ItemType Directory -Path $stageDir -Force | Out-Null
Copy-Item (Join-Path $publishDir "*") $stageDir -Recurse -Force

# Locate MSBuild-generated app AppxManifest.xml and self-contained WindowsAppSDK MsixContent manifest
$binOutDir = Join-Path $repoRoot "src\CopyApp\bin\$Platform\$Configuration\net8.0-windows10.0.19041.0\$rid"
$objOutDir = Join-Path $repoRoot "src\CopyApp\obj\$Platform\$Configuration\net8.0-windows10.0.19041.0\$rid"
$generatedAppManifest = Join-Path $binOutDir "AppxManifest.xml"
$fwManifestPath = Join-Path $objOutDir "MsixContent\AppxManifest.xml"

if (-not (Test-Path $generatedAppManifest)) {
    throw "Generated AppxManifest.xml not found at $generatedAppManifest"
}

Write-Host "==> Merging Windows App SDK WinRT extensions into AppxManifest.xml..." -ForegroundColor Cyan
[xml]$appDoc = Get-Content $generatedAppManifest -Raw -Encoding UTF8
$appNsUri = "http://schemas.microsoft.com/appx/manifest/foundation/windows10"
$nsMgr = New-Object System.Xml.XmlNamespaceManager($appDoc.NameTable)
$nsMgr.AddNamespace("a", $appNsUri)

if (Test-Path $fwManifestPath) {
    [xml]$fwDoc = Get-Content $fwManifestPath -Raw -Encoding UTF8
    $fwNsMgr = New-Object System.Xml.XmlNamespaceManager($fwDoc.NameTable)
    $fwNsMgr.AddNamespace("a", $appNsUri)

    $pkgExtensions = $appDoc.SelectSingleNode("/a:Package/a:Extensions", $nsMgr)
    if (-not $pkgExtensions) {
        $pkgExtensions = $appDoc.CreateElement("Extensions", $appNsUri)
        [void]$appDoc.DocumentElement.AppendChild($pkgExtensions)
    }

    $fwExts = $fwDoc.SelectNodes("/a:Package/a:Extensions/a:Extension[@Category='windows.activatableClass.inProcessServer' or @Category='windows.activatableClass.proxyStub']", $fwNsMgr)
    $mergedCount = 0
    foreach ($ext in $fwExts) {
        $dllPath = $null
        if ($ext.InProcessServer) { $dllPath = $ext.InProcessServer.Path }
        elseif ($ext.ProxyStub) { $dllPath = $ext.ProxyStub.Path }

        if ($dllPath -and (Test-Path (Join-Path $stageDir $dllPath))) {
            $imported = $appDoc.ImportNode($ext, $true)
            [void]$pkgExtensions.AppendChild($imported)
            $mergedCount++
        }
    }
    Write-Host "    Merged $mergedCount WinRT InProcessServer/ProxyStub extensions." -ForegroundColor DarkGray
}

# Save final AppxManifest.xml (UTF-8 without BOM)
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$manifestOutPath = Join-Path $stageDir "AppxManifest.xml"
$writerSettings = New-Object System.Xml.XmlWriterSettings
$writerSettings.Indent = $true
$writerSettings.Encoding = $utf8NoBom
$xmlWriter = [System.Xml.XmlWriter]::Create($manifestOutPath, $writerSettings)
try {
    $appDoc.Save($xmlWriter)
} finally {
    $xmlWriter.Close()
}

# Ensure Assets and Strings exist in stage
$assetsSrc = Join-Path $repoRoot "src\CopyApp\Assets"
$stringsSrc = Join-Path $repoRoot "src\CopyApp\Strings"
if (-not (Test-Path (Join-Path $stageDir "Assets"))) {
    Copy-Item $assetsSrc (Join-Path $stageDir "Assets") -Recurse -Force
}
if (-not (Test-Path (Join-Path $stageDir "Strings"))) {
    Copy-Item $stringsSrc (Join-Path $stageDir "Strings") -Recurse -Force
}

# Remove loose *.pdb from MSIX payload to keep package clean
Get-ChildItem $stageDir -Filter "*.pdb" -File | Remove-Item -Force -ErrorAction SilentlyContinue

Write-Host "==> Packing MSIX via makeappx.exe..." -ForegroundColor Cyan
if (Test-Path $msixPath) { Remove-Item $msixPath -Force }
& $makeAppx pack /d $stageDir /p $msixPath /o
if ($LASTEXITCODE -ne 0) {
    throw "makeappx.exe failed with exit code $LASTEXITCODE"
}

if (-not $SkipSign -and (Test-Path $signTool)) {
    Write-Host "==> Signing MSIX with local development certificate (CN=CopyAppDev, $CertValidityYears years)..." -ForegroundColor Cyan
    $minValidUntil = (Get-Date).AddYears([Math]::Max(4, $CertValidityYears - 1))
    $cert = Get-ChildItem Cert:\CurrentUser\My |
        Where-Object { $_.Subject -eq "CN=CopyAppDev" -and $_.HasPrivateKey -and $_.NotAfter -ge $minValidUntil } |
        Sort-Object NotAfter -Descending |
        Select-Object -First 1

    if (-not $cert) {
        $cert = New-SelfSignedCertificate `
            -Type Custom `
            -Subject "CN=CopyAppDev" `
            -KeyUsage DigitalSignature `
            -FriendlyName "CopyApp Local Dev Signing Cert" `
            -CertStoreLocation "Cert:\CurrentUser\My" `
            -NotAfter (Get-Date).AddYears([Math]::Max(4, $CertValidityYears)) `
            -TextExtension @("2.5.29.37={text}1.3.6.1.5.5.7.3.3", "2.5.29.19={text}")
    }

    $cerPath = Join-Path $outputDir "CopyAppDev.cer"
    Export-Certificate -Cert $cert -FilePath $cerPath -Force | Out-Null
    Write-Host "    Certificate valid: $($cert.NotBefore.ToString('yyyy-MM-dd')) -> $($cert.NotAfter.ToString('yyyy-MM-dd'))" -ForegroundColor DarkGray

    & $signTool sign /fd SHA256 /sha1 $cert.Thumbprint $msixPath
    if ($LASTEXITCODE -ne 0) {
        Write-Warning "signtool.exe returned exit code $LASTEXITCODE. Package created unsigned at $msixPath."
    } else {
        Write-Host "==> Signed MSIX ready: $msixPath" -ForegroundColor Green
    }
} else {
    Write-Host "==> Unsigned MSIX ready: $msixPath" -ForegroundColor Green
}

# Stage one-click installer scripts alongside MSIX and certificate
foreach ($helper in @("Install-CopyApp.cmd", "Install-CopyApp.ps1")) {
    $srcHelper = Join-Path $PSScriptRoot $helper
    if (Test-Path $srcHelper) {
        Copy-Item $srcHelper (Join-Path $outputDir $helper) -Force
    }
}
Write-Host "==> One-click installer ready: $(Join-Path $outputDir 'Install-CopyApp.cmd')" -ForegroundColor Green
