# DevDiskCleaner

Windows geliştirici makinelerindeki önbellek ve build artıklarını ölçen ve
**açık onayla** temizleyen WPF uygulaması.

> **Durum:** Faz 5 tamam — tarama, kurallar, tespit, silme, yükseltilmiş yönetici
> hedefleri, rapor dışa aktarma, ayarlar ve kural düzenleyici çalışıyor.
> Kalan: Faz 6 (winget/MSI dağıtımı, imzalı kural güncelleme kanalı).

## Gereksinimler

- Windows 10/11
- .NET 8 SDK

## Derleme ve test

```powershell
dotnet build DevDiskCleaner.sln -warnaserror
dotnet test DevDiskCleaner.sln
dotnet run --project DevDiskCleaner.App
```

## Komut satırı

```powershell
# Dry-run: ölçer, raporlar, hiçbir şey silmez
ddc
ddc --report rapor.md               # raporu dosyaya da yazar (.txt/.md/.json)

# Silme: yalnızca varsayılan işaretli (Safe) hedefler
ddc --execute
ddc --execute --yes-sensitive       # hassas hedefleri de dahil eder
ddc --execute --elevate             # yönetici hedeflerini yardımcı sürece devreder

# İmzalı kural kanalını yokla (adres ayarlardan okunur)
ddc --check-rule-updates
```

`--elevate` verilmezse yönetici gerektiren hedefler **atlanır**; uygulama kendini
sessizce yükseltmez.

## Yayın ve dağıtım

Sürüm numarasının tek kaynağı `Directory.Build.props` içindeki
`DevDiskCleanerVersion`; MSI ve winget manifestleri onu okur.

```powershell
# Yalnızca ikililer (derleme + testler burada doğrulanır)
.\publish.ps1
.\publish.ps1 -CertificateThumbprint <parmakizi>

# Dağıtım paketi: yayın → MSI → winget manifestlerini güncelle
.\packagingelease.ps1 -CertificateThumbprint <parmakizi>
```

Sertifika verilmezse paket yine üretilir ama **manifestler güncellenmez** ve çıkış
kodu 2 olur: imzasız bir disk temizleyicinin paket yöneticisinden dağıtılması,
kullanıcının "bu kimden geldi" sorusunu cevaplayamaması demek.

MSI **perUser**'dır ve kurulumda yönetici yetkisi istemez; yönetici yetkisi yalnızca
yönetici hedefleri seçildiğinde, o anda istenir. Kaldırma kullanıcı verisine
(kurallar, ayarlar, günlük, raporlar) dokunmaz.

### Kural güncelleme kanalı

Kurallar uygulama güncellemesi gerektirmeden dağıtılabilir. Kanal **yalnızca imzası
doğrulanan** belgeleri kabul eder:

```powershell
# Anahtar üret (özel anahtar depoya GİRMEZ)
.	ools\sign-rules.ps1 -NewKey -KeyId ddc-2026-01 -PrivateKey C:\keys\ddc.key

# Açık anahtarı DevDiskCleaner.Core/Updates/RuleChannelKeys.cs içine ekle, sonra:
.	ools\sign-rules.ps1 -KeyId ddc-2026-01 -PrivateKey C:\keys\ddc.key `
    -RulesFile .ules.json -Output .ules-channel.json
```

- Gömülü açık anahtar yoksa kanal çalışmaz; her belge reddedilir.
- İmza doğrulanamazsa güncelleme **kullanılmaz** ve gömülü kurallar düşmez.
- İmza "bu dosya değiştirilmedi" der, "bu dosya güvenli" demez: imzalı belge de
  risk düşürme engelinden ve zorunlu güvenlik metinlerinden geçer.
- Eski `publishedAt` taşıyan belge geri alma denemesi olarak reddedilir.
- Ağ erişimi **varsayılan kapalı**; istekte makineye ait hiçbir bilgi gönderilmez.

## Proje yapısı

- **DevDiskCleaner.Core** — UI'dan bağımsız iş mantığı: tarama, kurallar,
  tespit, planlama, yürütme, güvenlik, rapor, ayarlar
- **DevDiskCleaner.App** — WPF masaüstü uygulaması (`asInvoker`)
- **DevDiskCleaner.Elevated** — yalnızca yönetici hedeflerini çalıştıran kısa ömürlü
  yardımcı süreç (`requireAdministrator`); iş emrini adlandırılmış kanaldan alır
- **DevDiskCleaner.Cli** — `ddc`, betikten kullanım için
- **DevDiskCleaner.Tests** — xUnit; özellikle `PathGuard` ve yürütme davranışları
- **packaging/** — winget manifestleri ve WiX v4 MSI tanımı
- **tools/** — kural imzalama aracı
- [Uygulama planı](DISK_CLEANER_PLAN.md) · [İlerleme](PROGRESS.md)

## Güvenlik modeli — özet

- Her silme `PathGuard.AssertDeletable`'dan geçer; sürücü kökü, korunan sistem ve
  kişisel klasörler, reparse point ve kural kapsamı dışı yollar reddedilir
- Kazanç her zaman diskte **gerçekten kaplanan** boyut (`AllocatedBytes`); sparse
  dosya mantıksal boyutuyla raporlanmaz
- "0 bayt" ile "ölçemedim" asla karıştırılmaz
- Hassas hedefler varsayılan işaretsizdir ve yazılı onay (`SİL`) ister
- Yönetici hedefleri de varsayılan işaretsizdir; UAC istemi sürpriz olmaz
- Uygulama kendi inisiyatifiyle süreç öldürmez; kilitli hedefte seçenek sunar
- Araç kendi temizleme komutunu sunuyorsa (`uv cache clean`) o kullanılır
- Ne silindiği append-only JSONL günlüğe yazılır
- Ayarlar hiçbir güvenlik kapısını gevşetemez

Otomatik veya onaysız silme kapsam dışıdır.
