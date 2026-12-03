# DevDiskCleaner

Windows geliştirici makinelerindeki önbellek ve build artıklarını güvenli biçimde
bulup temizlemek için planlanan WPF uygulaması.

> **Durum:** Proje iskeleti. Bu sürüm dosya taramaz veya silmez.

## Gereksinimler

- Windows
- .NET 8 SDK

## Derleme ve test

```powershell
dotnet build DevDiskCleaner.sln
dotnet test DevDiskCleaner.sln
dotnet run --project DevDiskCleaner.App
```

## Proje yapısı

- **DevDiskCleaner.Core** — UI'dan bağımsız iş mantığı ve modeller
- **DevDiskCleaner.App** — WPF masaüstü uygulaması
- **DevDiskCleaner.Tests** — Core ve güvenlik davranışları için xUnit testleri
- [Uygulama planı](DISK_CLEANER_PLAN.md)

Temizlik özellikleri eklenirken tarama, dry-run, açık kullanıcı onayı ve güvenli
yol doğrulaması temel gereksinimlerdir. Otomatik veya onaysız silme kapsam dışıdır.
