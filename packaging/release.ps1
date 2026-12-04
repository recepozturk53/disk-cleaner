<#
.SYNOPSIS
    Dağıtım paketini baştan sona üretir: yayın → MSI → winget manifesti
    (plan §11, Faz 6).

.DESCRIPTION
    Sıra:
      1. publish.ps1  — derleme + testler + self-contained tek dosya (+ imza)
      2. build-msi.ps1 — perUser MSI (+ imza)
      3. Winget manifestlerinde sürüm, indirme adresi ve SHA256 güncellenir

    ★ Sürüm ÜÇ YERDE DEĞİL tek yerde tutulur: Directory.Build.props. Betik onu okur
      ve manifestlere yazar; elle tutulan kopyalar kaçınılmaz olarak ayrışır.

    ★ SHA256, İMZALANMIŞ MSI'dan hesaplanır. İmzalama dosyayı değiştirir; imzadan
      önceki hash'i yayınlamak, winget'in her kurulumda "paket bozuk" demesine
      yol açar.

    ★ Sertifika verilmezse manifest GÜNCELLENMEZ. İmzasız bir disk temizleyiciyi
      bir paket yöneticisi üzerinden dağıtmak, kullanıcının "bu kimden geldi"
      sorusunu cevaplayamaması demek.

.PARAMETER CertificateThumbprint
    Kod imzalama sertifikasının parmak izi. Verilmezse yalnızca yerel deneme
    paketi üretilir ve manifest güncellenmez.

.PARAMETER ReleaseBaseUrl
    MSI'ın yayınlanacağı adresin kökü; manifeste yazılır.

.PARAMETER TimestampUrl
    Zaman damgası sunucusu.

.EXAMPLE
    .\release.ps1 -CertificateThumbprint ABC123...
#>
[CmdletBinding()]
param(
    [string]$CertificateThumbprint,

    [string]$ReleaseBaseUrl = 'https://github.com/DevDiskCleaner/DevDiskCleaner/releases/download',

    [string]$TimestampUrl = 'http://timestamp.digicert.com'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$repoRoot = Resolve-Path (Join-Path $PSScriptRoot '..')
$propsPath = Join-Path $repoRoot 'Directory.Build.props'

$props = [xml](Get-Content $propsPath -Raw)
$version = (($props.Project.PropertyGroup.DevDiskCleanerVersion | Where-Object { $_ }) -as [string]).Trim()

if (-not $version) { throw 'Directory.Build.props içinde DevDiskCleanerVersion yok.' }

Write-Host "== DevDiskCleaner $version dağıtımı" -ForegroundColor Cyan

# 1) Yayın (derleme + testler burada doğrulanır).
$publishArgs = @{}
if ($CertificateThumbprint) {
    $publishArgs['CertificateThumbprint'] = $CertificateThumbprint
    $publishArgs['TimestampUrl'] = $TimestampUrl
}

& (Join-Path $repoRoot 'publish.ps1') @publishArgs
if ($LASTEXITCODE -ne 0) { throw 'publish.ps1 başarısız; dağıtım durduruldu.' }

# 2) MSI.
$msiArgs = @{}
if ($CertificateThumbprint) {
    $msiArgs['CertificateThumbprint'] = $CertificateThumbprint
    $msiArgs['TimestampUrl'] = $TimestampUrl
}

& (Join-Path $PSScriptRoot 'msi\build-msi.ps1') @msiArgs

# build-msi.ps1 imzasızken bilinçli olarak 2 döner.
if ($LASTEXITCODE -eq 2) {
    Write-Warning @'
MSI imzasız üretildi. Winget manifesti GÜNCELLENMEDİ.
Dağıtmak için -CertificateThumbprint ile yeniden çalıştırın.
'@
    exit 2
}

if ($LASTEXITCODE -ne 0) { throw 'MSI üretilemedi; dağıtım durduruldu.' }

$msi = Join-Path $repoRoot "artifacts\DevDiskCleaner-$version-x64.msi"

if (-not (Test-Path $msi)) { throw "MSI bulunamadı: $msi" }

# İmzadan SONRAKİ hash.
$hash = (Get-FileHash $msi -Algorithm SHA256).Hash.ToUpperInvariant()
$installerUrl = "$ReleaseBaseUrl/v$version/DevDiskCleaner-$version-x64.msi"

Write-Host ''
Write-Host '== Winget manifesti güncelleniyor' -ForegroundColor Cyan

$wingetDir = Join-Path $PSScriptRoot 'winget'
$manifests = @(
    'DevDiskCleaner.DevDiskCleaner.yaml',
    'DevDiskCleaner.DevDiskCleaner.installer.yaml',
    'DevDiskCleaner.DevDiskCleaner.locale.tr-TR.yaml'
)

foreach ($name in $manifests) {
    $path = Join-Path $wingetDir $name

    if (-not (Test-Path $path)) { throw "Manifest bulunamadı: $path" }

    $content = Get-Content $path -Raw

    $content = [regex]::Replace($content, '(?m)^PackageVersion:\s*\S+$', "PackageVersion: $version")
    $content = [regex]::Replace($content, '(?m)^(\s*)InstallerUrl:\s*\S+$', "`${1}InstallerUrl: $installerUrl")
    $content = [regex]::Replace($content, '(?m)^(\s*)InstallerSha256:\s*\S+$', "`${1}InstallerSha256: $hash")
    $content = [regex]::Replace($content, '(?m)^ReleaseNotesUrl:\s*\S+$', "ReleaseNotesUrl: https://github.com/DevDiskCleaner/DevDiskCleaner/releases/tag/v$version")

    Set-Content -Path $path -Value $content -Encoding utf8 -NoNewline

    Write-Host "  güncellendi: $name"
}

Write-Host ''
Write-Host 'Dağıtım hazır.' -ForegroundColor Green
Write-Host "  MSI:    $msi"
Write-Host "  SHA256: $hash"
Write-Host "  Adres:  $installerUrl"
Write-Host ''
Write-Host 'Sırada: MSI''ı yukarıdaki adrese yükleyin, sonra manifestleri' -ForegroundColor Yellow
Write-Host 'microsoft/winget-pkgs deposuna PR olarak gönderin.' -ForegroundColor Yellow
