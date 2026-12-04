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
```

`--elevate` verilmezse yönetici gerektiren hedefler **atlanır**; uygulama kendini
sessizce yükseltmez.

## Yayın

```powershell
.\publish.ps1                                   # self-contained tek dosya, imzasız (uyarı verir)
.\publish.ps1 -CertificateThumbprint <parmakizi>
```

## Proje yapısı

- **DevDiskCleaner.Core** — UI'dan bağımsız iş mantığı: tarama, kurallar,
  tespit, planlama, yürütme, güvenlik, rapor, ayarlar
- **DevDiskCleaner.App** — WPF masaüstü uygulaması (`asInvoker`)
- **DevDiskCleaner.Elevated** — yalnızca yönetici hedeflerini çalıştıran kısa ömürlü
  yardımcı süreç (`requireAdministrator`); iş emrini adlandırılmış kanaldan alır
- **DevDiskCleaner.Cli** — `ddc`, betikten kullanım için
- **DevDiskCleaner.Tests** — xUnit; özellikle `PathGuard` ve yürütme davranışları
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
