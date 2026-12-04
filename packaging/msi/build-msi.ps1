<#
.SYNOPSIS
    Yayınlanmış ikililerden MSI üretir ve istenirse imzalar (plan §11, Faz 6).

.DESCRIPTION
    Önce ..\..\publish.ps1 çalıştırılmış olmalı (veya -PublishDir ile hazır bir
    klasör verilmeli). Bu betik yalnızca paketler; derleme ve test doğrulamasını
    publish.ps1 yapar.

    ★ MSI perUser'dır ve yönetici yetkisi istemez (plan §9). Kurulum sırasında
      yükseltme istemek, uygulamanın "her yönetici işlemi için ayrı onay" modelini
      zayıflatırdı.

    ★ İmzalama: MSI imzasız dağıtılmaz. Sertifika verilmezse paket yine üretilir
      ama UYARI yazılır ve çıkış kodu 2 olur — CI'da bu, "dağıtılabilir" ile
      "yalnızca yerel deneme" arasındaki farkı makine tarafından ayırt edilebilir
      kılar.

.PARAMETER PublishDir
    Yayınlanmış ikililerin bulunduğu klasör; varsayılan ..\..\publish.

.PARAMETER OutputDirectory
    MSI'ın yazılacağı klasör; varsayılan ..\..\artifacts.

.PARAMETER CertificateThumbprint
    Kod imzalama sertifikasının parmak izi.

.PARAMETER TimestampUrl
    Zaman damgası sunucusu.

.EXAMPLE
    .\build-msi.ps1
    .\build-msi.ps1 -CertificateThumbprint ABC123...
#>
[CmdletBinding()]
param(
    [string]$PublishDir = (Join-Path $PSScriptRoot '..\..\publish'),

    [string]$OutputDirectory = (Join-Path $PSScriptRoot '..\..\artifacts'),

    [string]$CertificateThumbprint,

    [string]$TimestampUrl = 'http://timestamp.digicert.com'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$repoRoot = Resolve-Path (Join-Path $PSScriptRoot '..\..')
$propsPath = Join-Path $repoRoot 'Directory.Build.props'

if (-not (Test-Path $propsPath)) {
    throw "Sürüm kaynağı bulunamadı: $propsPath"
}

# Sürüm tek kaynaktan okunur; MSI ve winget manifesti ayrışmasın.
$props = [xml](Get-Content $propsPath -Raw)
$version = ($props.Project.PropertyGroup.DevDiskCleanerVersion | Where-Object { $_ }) -as [string]

if (-not $version) {
    throw "Directory.Build.props içinde DevDiskCleanerVersion bulunamadı."
}

$version = $version.Trim()
Write-Host "== Sürüm: $version" -ForegroundColor Cyan

if (-not (Test-Path $PublishDir)) {
    throw "Yayın klasörü yok: $PublishDir`nÖnce publish.ps1 çalıştırın."
}

$PublishDir = (Resolve-Path $PublishDir).Path

# Yardımcı süreç pakete girmeden MSI üretilmez: yoksa yönetici hedefleri çalışmaz.
$required = @('DevDiskCleaner.App.exe', 'DevDiskCleaner.Elevated.exe', 'ddc.exe')

foreach ($file in $required) {
    if (-not (Test-Path (Join-Path $PublishDir $file))) {
        throw "Yayın klasöründe eksik dosya: $file`nMSI üretilmedi."
    }
}

$wix = Get-Command wix.exe -ErrorAction SilentlyContinue

if (-not $wix) {
    throw @'
wix.exe bulunamadı. WiX v4 kurmak için:
    dotnet tool install --global wix
'@
}

New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
$OutputDirectory = (Resolve-Path $OutputDirectory).Path

$msi = Join-Path $OutputDirectory "DevDiskCleaner-$version-x64.msi"
$wxs = Join-Path $PSScriptRoot 'Product.wxs'

Write-Host '== MSI derleniyor' -ForegroundColor Cyan

& $wix.Source build $wxs `
    -arch x64 `
    -d "ProductVersion=$version" `
    -d "PublishDir=$PublishDir" `
    -o $msi

if ($LASTEXITCODE -ne 0) { throw 'MSI derlenemedi.' }

if (-not (Test-Path $msi)) { throw "MSI üretilmedi: $msi" }

$hash = (Get-FileHash $msi -Algorithm SHA256).Hash

Write-Host ''
Write-Host "MSI: $msi" -ForegroundColor Green
Write-Host "SHA256: $hash" -ForegroundColor Green

if (-not $CertificateThumbprint) {
    Write-Warning @'
MSI İMZALANMADI (-CertificateThumbprint verilmedi).
İmzasız bir kurulum paketi SmartScreen uyarısı alır ve kullanıcı dosyanın kimden
geldiğini doğrulayamaz. Bu paket DAĞITILMAMALIDIR; yalnızca yerel deneme içindir.
'@
    exit 2
}

$signtool = Get-Command signtool.exe -ErrorAction SilentlyContinue

if (-not $signtool) {
    $candidate = Get-ChildItem 'C:\Program Files (x86)\Windows Kits\10\bin' -Recurse -Filter 'signtool.exe' -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -match '\\x64\\' } |
        Sort-Object FullName -Descending |
        Select-Object -First 1

    if (-not $candidate) { throw 'signtool.exe bulunamadı. Windows SDK kurulu mu?' }

    $signtoolPath = $candidate.FullName
}
else {
    $signtoolPath = $signtool.Source
}

Write-Host '== İmzalama' -ForegroundColor Cyan

& $signtoolPath sign /fd SHA256 /sha1 $CertificateThumbprint /tr $TimestampUrl /td SHA256 $msi
if ($LASTEXITCODE -ne 0) { throw "İmzalama başarısız: $msi" }

& $signtoolPath verify /pa /v $msi
if ($LASTEXITCODE -ne 0) { throw "İmza doğrulanamadı: $msi" }

# İmzalama dosyayı değiştirir; winget manifestine YAZILACAK hash imzadan SONRAKİ olmalı.
$hash = (Get-FileHash $msi -Algorithm SHA256).Hash

Write-Host ''
Write-Host 'İmzalandı ve doğrulandı.' -ForegroundColor Green
Write-Host "SHA256 (imzalı): $hash" -ForegroundColor Green
Write-Host 'Bu hash winget manifestine yazılmalı: packaging\release.ps1' -ForegroundColor Yellow
