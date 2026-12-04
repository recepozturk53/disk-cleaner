<#
.SYNOPSIS
    Kural dosyasını imzalı kanal zarfına dönüştürür veya yeni bir imza anahtarı
    üretir (plan §11, Faz 6).

.DESCRIPTION
    Kural güncelleme kanalı, uygulama güncellemesi gerektirmeden yeni kurallar
    dağıtır. Bu, UZAKTAN GELEN BİR METNİN disk silme davranışını değiştirmesi
    demektir; bu yüzden zarf imzalanır ve uygulama gömülü açık anahtarla doğrular.
    İmza doğrulanamayan belge kullanılmaz.

    ★ ÖZEL ANAHTAR DEPOYA GİRMEZ. -NewKey ile üretilen .pem dosyasını güvenli bir
      yerde (donanım anahtarı, kasa) tutun ve .gitignore'da bırakın. Özel anahtar
      sızarsa, saldırgan kendi kural güncellemesini imzalayıp her kurulumda
      istediği klasörü "silinebilir hedef" yapabilir.

    ★ İmza "bu dosya değiştirilmedi" der, "bu dosya güvenli" demez. İmzalı belge de
      RuleLoader'ın risk düşürme engelinden ve zorunlu güvenlik metinlerinden geçer.

.PARAMETER NewKey
    Yeni bir RSA-3072 anahtar çifti üretir; özel anahtarı -PrivateKey yoluna yazar
    ve gömülecek açık anahtarı ekrana basar.

.PARAMETER KeyId
    Anahtar kimliği (ör. ddc-2026-01). RuleChannelKeys.PublicKeys içindeki anahtarla
    aynı olmalı.

.PARAMETER PrivateKey
    Özel anahtar dosyası (RSA parametreleri, XML).

    ★ PKCS#8 veya PEM değil: ImportFromPem / ExportPkcs8PrivateKey yalnızca
    .NET Core'da var, bu betik ise Windows PowerShell 5.1'de de çalışmak zorunda.
    Yayın makinesinde pwsh kurulu olduğunu varsaymak, imzalamanın hiç yapılamadığı
    (ve dolayısıyla doğrulanamayan bir kanalla yayına çıkılan) bir duruma yol açar.
    ToXmlString/FromXmlString her iki sürümde de var.

    Bu biçim yalnızca imzalama makinesinde kalır; uygulamaya giren tek şey AÇIK
    anahtarın SubjectPublicKeyInfo Base64 hâlidir.

.PARAMETER RulesFile
    İmzalanacak kural JSON'u.

.PARAMETER Output
    Üretilecek zarf dosyası.

.EXAMPLE
    .\sign-rules.ps1 -NewKey -KeyId ddc-2026-01 -PrivateKey C:\keys\ddc.pem

.EXAMPLE
    .\sign-rules.ps1 -KeyId ddc-2026-01 -PrivateKey C:\keys\ddc.pem `
        -RulesFile .\rules.json -Output .\rules-channel.json
#>
[CmdletBinding(DefaultParameterSetName = 'Sign')]
param(
    [Parameter(Mandatory, ParameterSetName = 'NewKey')]
    [switch]$NewKey,

    [Parameter(Mandatory)]
    [string]$KeyId,

    [Parameter(Mandatory)]
    [string]$PrivateKey,

    [Parameter(Mandatory, ParameterSetName = 'Sign')]
    [string]$RulesFile,

    [Parameter(ParameterSetName = 'Sign')]
    [string]$Output
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

# --- DER kodlama yardımcıları -------------------------------------------------
# Uygulamanın doğrulayıcısı açık anahtarı SubjectPublicKeyInfo (DER) olarak bekler.
# ExportSubjectPublicKeyInfo yalnızca .NET Core'da olduğu için, Windows PowerShell
# 5.1'de de çalışabilmek adına DER burada elle kuruluyor. Yapı sabit ve küçük:
#   SPKI ::= SEQUENCE { AlgorithmIdentifier, BIT STRING { RSAPublicKey } }
#   RSAPublicKey ::= SEQUENCE { modulus INTEGER, publicExponent INTEGER }

function Write-DerLength {
    param([int]$Length)

    if ($Length -lt 0x80) { return [byte[]]@($Length) }

    $bytes = [System.Collections.Generic.List[byte]]::new()
    $value = $Length

    while ($value -gt 0) {
        $bytes.Insert(0, [byte]($value -band 0xFF))
        $value = $value -shr 8
    }

    return [byte[]]@([byte](0x80 -bor $bytes.Count)) + $bytes.ToArray()
}

function Write-DerTlv {
    param([byte]$Tag, [byte[]]$Content)

    return [byte[]]@($Tag) + (Write-DerLength -Length $Content.Length) + $Content
}

function Write-DerInteger {
    param([byte[]]$Magnitude)

    # Baştaki sıfırlar atılır; en yüksek bit 1 ise işaret için bir 0x00 eklenir
    # (DER INTEGER işaretlidir, modulus ise işaretsiz).
    $start = 0
    while ($start -lt ($Magnitude.Length - 1) -and $Magnitude[$start] -eq 0) { $start++ }

    $trimmed = $Magnitude[$start..($Magnitude.Length - 1)]

    if ($trimmed[0] -ge 0x80) { $trimmed = [byte[]]@(0x00) + $trimmed }

    return Write-DerTlv -Tag 0x02 -Content $trimmed
}

function Get-SubjectPublicKeyInfoBase64 {
    param([System.Security.Cryptography.RSAParameters]$Parameters)

    $rsaPublicKey = Write-DerTlv -Tag 0x30 -Content (
        (Write-DerInteger -Magnitude $Parameters.Modulus) +
        (Write-DerInteger -Magnitude $Parameters.Exponent))

    # AlgorithmIdentifier: rsaEncryption (1.2.840.113549.1.1.1) + NULL
    $algorithm = [byte[]]@(
        0x30, 0x0D,
        0x06, 0x09, 0x2A, 0x86, 0x48, 0x86, 0xF7, 0x0D, 0x01, 0x01, 0x01,
        0x05, 0x00)

    # BIT STRING: 0x00 = kullanılmayan bit yok.
    $bitString = Write-DerTlv -Tag 0x03 -Content ([byte[]]@(0x00) + $rsaPublicKey)
    $spki = Write-DerTlv -Tag 0x30 -Content ($algorithm + $bitString)

    return [Convert]::ToBase64String($spki)
}
# -----------------------------------------------------------------------------

if ($NewKey) {
    if (Test-Path $PrivateKey) {
        throw "Dosya zaten var, üzerine yazılmayacak: $PrivateKey`nMevcut anahtarı kaybetmek, o anahtarla imzalanmış tüm kurulumların güncelleme alamaması demektir."
    }

    $rsa = [System.Security.Cryptography.RSA]::Create(3072)

    try {
        $directory = Split-Path -Parent $PrivateKey

        if ($directory -and -not (Test-Path $directory)) {
            New-Item -ItemType Directory -Force -Path $directory | Out-Null
        }

        Set-Content -Path $PrivateKey -Value $rsa.ToXmlString($true) -Encoding utf8 -NoNewline

        $public = Get-SubjectPublicKeyInfoBase64 -Parameters $rsa.ExportParameters($false)

        Write-Host ''
        Write-Host "Özel anahtar yazıldı: $PrivateKey" -ForegroundColor Green
        Write-Warning 'Bu dosyayı depoya EKLEMEYİN ve yedeğini güvenli bir yerde tutun.'
        Write-Host ''
        Write-Host 'DevDiskCleaner.Core/Updates/RuleChannelKeys.cs içine ekleyin:' -ForegroundColor Cyan
        Write-Host ''
        Write-Host "            [`"$KeyId`"] = `"$public`","
        Write-Host ''
    }
    finally {
        $rsa.Dispose()
    }

    return
}

if (-not (Test-Path $PrivateKey)) { throw "Özel anahtar bulunamadı: $PrivateKey" }
if (-not (Test-Path $RulesFile)) { throw "Kural dosyası bulunamadı: $RulesFile" }

if (-not $Output) {
    $Output = [System.IO.Path]::ChangeExtension($RulesFile, '.signed.json')
}

# Payload HAM METİN olarak imzalanır: JSON'u nesneye çevirip yeniden seri hale
# getirmek imzayı bozar ya da daha kötüsü, doğrulanan bayt ile kullanılan baytı
# ayırır.
#
# ★ Get-Content -Raw DEĞİL: döndürdüğü dizge PSPath/PSDrive gibi özelliklerle
# süslenmiş olarak gelir ve ConvertTo-Json onu dizge yerine NESNE olarak yazar.
# O zarfta payload bir dizge olmadığı için uygulama tarafında ayrıştırma başarısız
# olur — imza doğru olsa bile güncelleme hiçbir kurulumda uygulanmaz. Üstelik
# imza yine de "doğru" dizge üzerinden atıldığı için hata imzayla ilgisiz görünür.
#
$payload = [System.IO.File]::ReadAllText((Resolve-Path $RulesFile).Path)

# İmzalamadan önce ayrıştırılabilirlik denetimi: imzalı ama bozuk bir belge
# yayınlamak, kanalı tüm kurulumlarda kullanılamaz hale getirir.
try {
    $parsed = $payload | ConvertFrom-Json
}
catch {
    throw "Kural dosyası geçerli JSON değil; imzalanmadı: $RulesFile"
}

if (-not $parsed.schemaVersion) {
    throw "Kural dosyasında schemaVersion yok; imzalanmadı: $RulesFile"
}

if ([int]$parsed.schemaVersion -ne 1) {
    throw "Kural dosyasının schemaVersion değeri 1 olmalı (bulunan: $($parsed.schemaVersion)); imzalanmadı."
}

$rsa = [System.Security.Cryptography.RSA]::Create()

try {
    try {
        $rsa.FromXmlString([System.IO.File]::ReadAllText((Resolve-Path $PrivateKey).Path))
    }
    catch {
        throw "Özel anahtar dosyası okunamadı (RSA XML bekleniyor): $PrivateKey"
    }

    if ($rsa.KeySize -lt 2048) {
        throw "Anahtar çok kısa ($($rsa.KeySize) bit); en az 2048 bit gerekir."
    }

    $bytes = [System.Text.Encoding]::UTF8.GetBytes($payload)
    $signature = $rsa.SignData(
        $bytes,
        [System.Security.Cryptography.HashAlgorithmName]::SHA256,
        [System.Security.Cryptography.RSASignaturePadding]::Pkcs1)
}
finally {
    $rsa.Dispose()
}

# publishedAt ZORUNLU: uygulama geri alma (rollback) denemesini bu alana bakarak
# reddediyor. Alanı olmayan zarf reddedilir.
$envelope = [ordered]@{
    envelopeVersion = 1
    keyId           = [string]$KeyId
    publishedAt     = [DateTimeOffset]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ssZ')
    payload         = [string]$payload
    signature       = [string][Convert]::ToBase64String($signature)
}

$json = $envelope | ConvertTo-Json -Depth 4

# ★ Yazmadan önce kendi çıktısını okur. Zarfın alanları dizge olmak ZORUNDA; bir
# alan yanlışlıkla nesne olarak yazılırsa uygulama ayrıştırmada başarısız olur ve
# imza doğru olduğu hâlde güncelleme hiçbir kurulumda uygulanmaz. Bu kontrol
# olmadan hata yalnızca kullanıcı makinesinde görünür.
$check = $json | ConvertFrom-Json

foreach ($field in 'keyId', 'publishedAt', 'payload', 'signature') {
    if ($check.$field -isnot [string]) {
        throw "Zarf alanı '$field' dizge olarak yazılamadı; zarf üretilmedi."
    }
}

if ($check.payload -ne $payload) {
    throw 'Zarftaki payload, imzalanan metinle birebir aynı değil; zarf üretilmedi.'
}

# ★ BOM'suz UTF-8. Windows PowerShell 5.1'in `Set-Content -Encoding utf8` seçeneği
# BOM yazar; System.Text.Json ise metin olarak ayrıştırırken BOM'u kabul etmez ve
# zarf "geçersiz JSON" olarak reddedilirdi. Yani imza doğru olsa bile güncelleme
# hiçbir kurulumda uygulanmazdı.
[System.IO.File]::WriteAllText($Output, $json, (New-Object System.Text.UTF8Encoding $false))

Write-Host ''
Write-Host "İmzalı zarf yazıldı: $Output" -ForegroundColor Green
Write-Host "Anahtar kimliği: $KeyId"
Write-Host "Yayın zamanı: $($envelope.publishedAt)"
Write-Host ''
Write-Host 'Bu dosyayı kanal adresine yükleyin. Yeni sürüm yayınlarken publishedAt' -ForegroundColor Yellow
Write-Host 'her zaman artmalı; eski zaman damgası taşıyan zarf reddedilir.' -ForegroundColor Yellow
