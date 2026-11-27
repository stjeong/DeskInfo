# Builds the release files: a self-contained single-file DeskInfo.exe, packed as a .zip and as a signed .msix.
# Used by .github/workflows/release.yml; also runs locally (needs the .NET 9 SDK and the Windows 10/11 SDK).
#
#   pwsh -File tools/build-release.ps1 [-Version 1.2.3] [-Runtime win-x64] [-CertPfx cert.pfx -CertPassword ...]
#
# Without -CertPfx a throwaway self-signed certificate (CN=DeskInfo) signs the .msix, and its public part is
# written next to it as DeskInfo.cer. Installing such an .msix needs that .cer imported into
# "Local Machine > Trusted People" first.
param(
    [string]$Version,                       # default: <Version> from src/DeskInfo.csproj
    [ValidateSet('win-x64', 'win-arm64')]
    [string]$Runtime = 'win-x64',
    [string]$OutDir,                        # default: artifacts/
    [string]$CertPfx,
    [string]$CertPassword
)

$ErrorActionPreference = 'Stop'
$root    = Split-Path $PSScriptRoot -Parent
$project = Join-Path $root 'src\DeskInfo.csproj'
if (-not $OutDir) { $OutDir = Join-Path $root 'artifacts' }
$work    = Join-Path $OutDir 'work'

if (-not $Version) { $Version = ([xml](Get-Content $project)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1 }
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Version must look like 1.2.3 (got '$Version')." }
$arch = $Runtime.Substring(4)               # x64 / arm64
$name = "DeskInfo-$Version-$arch"

Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $OutDir, $work | Out-Null

# ---- 1. Publish: self-contained single file, so neither the zip nor the msix needs the .NET runtime installed.
$publish = Join-Path $work 'publish'
dotnet publish $project -c Release -r $Runtime --self-contained true -o $publish `
    -p:Version=$Version -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true -p:DebugType=none
if ($LASTEXITCODE) { throw "dotnet publish failed ($LASTEXITCODE)." }

# ---- 2. Zip
$zip = Join-Path $OutDir "$name.zip"
Remove-Item $zip -ErrorAction SilentlyContinue
Compress-Archive -Path (Join-Path $publish '*') -DestinationPath $zip

# ---- 3. Windows SDK tools
$sdkBin = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\10.*\x64\makeappx.exe" -ErrorAction SilentlyContinue |
    Sort-Object { [version]$_.Directory.Parent.Name } | Select-Object -Last 1 | ForEach-Object Directory
if (-not $sdkBin) { throw 'makeappx.exe not found: install the Windows 10/11 SDK.' }
$makeappx = Join-Path $sdkBin 'makeappx.exe'
$signtool = Join-Path $sdkBin 'signtool.exe'

# ---- 4. Signing certificate (decides the manifest's Publisher, which must equal the certificate subject)
$tempCert = $null
if ($CertPfx) {
    $cert = [System.Security.Cryptography.X509Certificates.X509Certificate2]::new((Resolve-Path $CertPfx).Path, $CertPassword)
    $signArgs = @('/f', (Resolve-Path $CertPfx).Path, '/p', $CertPassword, '/tr', 'http://timestamp.digicert.com', '/td', 'SHA256')
} else {
    $tempCert = New-SelfSignedCertificate -Type Custom -Subject 'CN=DeskInfo' -FriendlyName 'DeskInfo test signing' `
        -KeyUsage DigitalSignature -KeyAlgorithm RSA -KeyLength 2048 -CertStoreLocation 'Cert:\CurrentUser\My' `
        -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}') -NotAfter (Get-Date).AddYears(3)
    $cert = $tempCert
    Export-Certificate -Cert $tempCert -FilePath (Join-Path $OutDir 'DeskInfo.cer') | Out-Null
    $signArgs = @('/sha1', $tempCert.Thumbprint, '/s', 'My')
}
$publisher = $cert.Subject

try {
    # ---- 5. Package layout: published files + manifest + logo PNGs drawn from the app icon
    $layout = Join-Path $work 'msix'
    Copy-Item $publish $layout -Recurse
    $assets = New-Item -ItemType Directory -Force (Join-Path $layout 'Assets')

    $manifest = (Get-Content (Join-Path $root 'packaging\AppxManifest.xml') -Raw).
        Replace('$VERSION$', "$Version.0").
        Replace('$PUBLISHER$', [System.Security.SecurityElement]::Escape($publisher)).
        Replace('$ARCH$', $arch)
    Set-Content (Join-Path $layout 'AppxManifest.xml') $manifest -Encoding utf8

    Add-Type -AssemblyName System.Drawing
    $ico = [System.Drawing.Icon]::new((Join-Path $root 'src\Assets\DeskInfo.ico'), 256, 256)
    $src = $ico.ToBitmap()
    function Save-Logo([string]$file, [int]$w, [int]$h, [double]$scale) {
        $bmp = [System.Drawing.Bitmap]::new($w, $h, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.InterpolationMode = 'HighQualityBicubic'
        $g.PixelOffsetMode = 'HighQuality'
        $g.Clear([System.Drawing.Color]::Transparent)
        $s = [int][Math]::Round([Math]::Min($w, $h) * $scale)
        $g.DrawImage($src, [int](($w - $s) / 2), [int](($h - $s) / 2), $s, $s)
        $g.Dispose()
        $bmp.Save((Join-Path $assets $file), [System.Drawing.Imaging.ImageFormat]::Png)
        $bmp.Dispose()
    }
    Save-Logo 'StoreLogo.png'         50  50  1.0
    Save-Logo 'Square44x44Logo.png'   44  44  1.0
    Save-Logo 'Square150x150Logo.png' 150 150 0.66
    Save-Logo 'Wide310x150Logo.png'   310 150 0.66
    $src.Dispose(); $ico.Dispose()

    # ---- 6. Pack and sign
    $msix = Join-Path $OutDir "$name.msix"
    & $makeappx pack /o /d $layout /p $msix /nv
    if ($LASTEXITCODE) { throw "makeappx failed ($LASTEXITCODE)." }
    & $signtool sign /fd SHA256 @signArgs $msix
    if ($LASTEXITCODE) { throw "signtool failed ($LASTEXITCODE)." }
}
finally {
    if ($tempCert) { Remove-Item "Cert:\CurrentUser\My\$($tempCert.Thumbprint)" -ErrorAction SilentlyContinue }
}

Remove-Item $work -Recurse -Force
Write-Host "Publisher: $publisher"
Get-ChildItem $OutDir | Format-Table Name, Length
