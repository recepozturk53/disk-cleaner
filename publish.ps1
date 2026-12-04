<#
.SYNOPSIS
    DevDiskCleaner'ı self-contained tek dosya olarak yayınlar ve istenirse imzalar
    (plan §11, Faz 5).

.DESCRIPTION
    İki çalıştırılabilir üretilir:
      DevDiskCleaner.App.exe       — asInvoker, normal kullanıcı olarak başlar
      DevDiskCleaner.Elevated.exe  — requireAdministrator, yalnızca yönetici hedefleri

    ★ İkisi AYNI klasöre yayınlanır. ElevatedProcessLauncher yardımcıyı
    AppContext.BaseDirectory içinde arar, PATH'te değil; yardımcı yanında yoksa
    yönetici hedefleri sessizce silinmez, atlanır.

    ★ ReadyToRun ve tek dosya açık, ama TRIMMING KAPALI: WPF trim ile desteklenmiyor
    ve XAML'den yansımayla çözülen türler sessizce kaybolur. Disk silen bir uygulamada
    çalışma zamanında ortaya çıkan bir eksik tür kabul edilemez.

    İmzalama: -CertificateThumbprint verilirse signtool ile imzalanır. Sertifika
    verilmezse yayın yine üretilir ama UYARI yazılır — imzasız bir disk temizleyici
    SmartScreen uyarısı alır ve kullanıcı "bu kimden geldi" sorusunu yanıtlayamaz.

.PARAMETER Configuration
    Release (varsayılan) veya Debug.

.PARAMETER Runtime
    Hedef RID; varsayılan win-x64.

.PARAMETER OutputDirectory
    Yayın klasörü; varsayılan .\publish.

.PARAMETER CertificateThumbprint
    Kod imzalama sertifikasının parmak izi (Windows sertifika deposunda).

.PARAMETER TimestampUrl
    Zaman damgası sunucusu. Zaman damgası olmadan imza sertifika süresi bitince
    geçersiz olur.

.EXAMPLE
    .\publish.ps1
    .\publish.ps1 -CertificateThumbprint ABC123... -TimestampUrl http://timestamp.digicert.com
#>
[CmdletBinding()]
param(
    [ValidateSet('Release', 'Debug')]
    [string]$Configuration = 'Release',

    [string]$Runtime = 'win-x64',

    [string]$OutputDirectory = (Join-Path $PSScriptRoot 'publish'),

    [string]$CertificateThumbprint,

    [string]$TimestampUrl = 'http://timestamp.digicert.com'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$solution = Join-Path $PSScriptRoot 'DevDiskCleaner.sln'

if (-not (Test-Path $solution)) {
    throw "Çözüm bulunamadı: $solution"
}

# ★ Yayından önce doğrulama: testler kırmızıyken disk silen bir ikili üretilmez.
Write-Host '== Derleme (uyarılar hata sayılır)' -ForegroundColor Cyan
dotnet build $solution -c $Configuration -warnaserror
if ($LASTEXITCODE -ne 0) { throw 'Derleme başarısız; yayın üretilmedi.' }

Write-Host '== Testler' -ForegroundColor Cyan
dotnet test $solution -c $Configuration --no-build
if ($LASTEXITCODE -ne 0) { throw 'Testler başarısız; yayın üretilmedi.' }

if (Test-Path $OutputDirectory) {
    Remove-Item $OutputDirectory -Recurse -Force
}

New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null

$projects = @(
    (Join-Path $PSScriptRoot 'DevDiskCleaner.App\DevDiskCleaner.App.csproj'),
    (Join-Path $PSScriptRoot 'DevDiskCleaner.Elevated\DevDiskCleaner.Elevated.csproj'),
    (Join-Path $PSScriptRoot 'DevDiskCleaner.Cli\DevDiskCleaner.Cli.csproj')
)

foreach ($project in $projects) {
    $name = [System.IO.Path]::GetFileNameWithoutExtension($project)

    Write-Host "== Yayın: $name" -ForegroundColor Cyan

    dotnet publish $project `
        -c $Configuration `
        -r $Runtime `
        --self-contained true `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:PublishReadyToRun=true `
        -p:PublishTrimmed=false `
        -p:EnableCompressionInSingleFile=true `
        -p:DebugType=embedded `
        -o $OutputDirectory

    if ($LASTEXITCODE -ne 0) { throw "Yayın başarısız: $name" }
}

$executables = Get-ChildItem -Path $OutputDirectory -Filter '*.exe' | Select-Object -ExpandProperty FullName

if (-not $executables) {
    throw "Yayın klasöründe çalıştırılabilir bulunamadı: $OutputDirectory"
}

# Yardımcı süreç ana uygulamanın yanında OLMALI; yoksa yönetici hedefleri çalışmaz.
$helper = Join-Path $OutputDirectory 'DevDiskCleaner.Elevated.exe'

if (-not (Test-Path $helper)) {
    throw 'DevDiskCleaner.Elevated.exe yayına girmedi; yönetici hedefleri çalışmaz.'
}

if ($CertificateThumbprint) {
    $signtool = Get-Command signtool.exe -ErrorAction SilentlyContinue

    if (-not $signtool) {
        $candidates = Get-ChildItem 'C:\Program Files (x86)\Windows Kits\10\bin' -Recurse -Filter 'signtool.exe' -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -match '\\x64\\' } |
            Sort-Object FullName -Descending |
            Select-Object -First 1

        if (-not $candidates) {
            throw 'signtool.exe bulunamadı. Windows SDK kurulu mu?'
        }

        $signtoolPath = $candidates.FullName
    }
    else {
        $signtoolPath = $signtool.Source
    }

    Write-Host '== İmzalama' -ForegroundColor Cyan

    foreach ($executable in $executables) {
        & $signtoolPath sign /fd SHA256 /sha1 $CertificateThumbprint /tr $TimestampUrl /td SHA256 $executable
        if ($LASTEXITCODE -ne 0) { throw "İmzalama başarısız: $executable" }
    }

    foreach ($executable in $executables) {
        & $signtoolPath verify /pa /v $executable
        if ($LASTEXITCODE -ne 0) { throw "İmza doğrulanamadı: $executable" }
    }

    Write-Host 'İmzalandı ve doğrulandı.' -ForegroundColor Green
}
else {
    Write-Warning @'
Yayın İMZALANMADI (-CertificateThumbprint verilmedi).
İmzasız ikili SmartScreen uyarısı alır ve kullanıcı dosyanın kimden geldiğini
doğrulayamaz. Dağıtmadan önce imzalayın (Faz 6).
'@
}

Write-Host ''
Write-Host "Yayın hazır: $OutputDirectory" -ForegroundColor Green
Get-ChildItem $OutputDirectory -Filter '*.exe' |
    Select-Object Name, @{ Name = 'MB'; Expression = { [math]::Round($_.Length / 1MB, 1) } } |
    Format-Table -AutoSize
