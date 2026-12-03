# DevDiskCleaner — İlerleme

Kapsam ve kurallar: [DISK_CLEANER_PLAN.md](DISK_CLEANER_PLAN.md) §11 yol haritası.
Fazları `/adim fazN` ile ilerletiyoruz; her faz `dotnet build -warnaserror` +
`dotnet test` yeşil olmadan tamamlanmış sayılmaz.

| Faz | Ad | Durum |
|---|---|---|
| 0 | Ortam + iskelet | ✅ |
| 1 | İskelet (temel güvenlik) | ✅ |
| 2 | Kurallar ve tarama | ⬜ |
| 3 | Yürütme | ⬜ |
| 4 | Detector'lar | ⬜ |
| 5 | Yükseltme ve cila | ⬜ |
| 6 | Dağıtım | ⬜ |

Son doğrulama: build ✅ (0 uyarı, `-warnaserror`) · test ✅ 82/82.

---

## Faz 0 — Ortam + iskelet ✅

- .NET 8 SDK kuruldu (8.0.428); projeler `net8.0` / `net8.0-windows` hedefliyor.
- Çözüm yapısı mevcut: `DevDiskCleaner.Core`, `DevDiskCleaner.App` (WPF),
  `DevDiskCleaner.Tests` (xUnit).
- `DevDiskCleaner.Core/Rules/RiskLevel.cs` — Safe / Moderate / Sensitive.
- `DevDiskCleaner.Tests/CoreArchitectureTests.cs` — Core'un WPF'e referans
  vermediğini doğrular.
- `.claude/skills/adim/` — faz yürütücüsü skill.

## Faz 1 — İskelet (temel güvenlik) ✅

### Güvenlik (plan §3)

- `Core/Safety/UnsafePathException.cs` — reddedilen yol + Türkçe gerekçe.
- `Core/Safety/IRuleScope.cs`, `RuleScope.cs` — silinmesine izin verilen kökler.
  Kardeş yol tuzağı (`target-backup`, `target` ile başlar ama altında değil) kapalı.
- `Core/Safety/PathGuard.cs` — `AssertDeletable` / `IsDeletable`. Reddettikleri:
  boş yol, göreli yol, sürücü kökü, korunan sistem/kişisel klasörler (profil,
  Belgeler, Masaüstü, Resimler, Videolar, Müzik, OneDrive, AppData kökleri),
  12 karakterden kısa yol, UNC ve cihaz yolu, 8.3 kısa ad, reparse point,
  kural kapsamı dışı yol.

### Tarama (plan §2, §4)

- `Core/Scanning/IDiskUsageReader.cs` + `FileSize.cs` — mantıksal ve fiziksel boyut
  ayrı alanlar.
- `Core/Scanning/Win32DiskUsageReader.cs` — `GetCompressedFileSizeW` P/Invoke;
  yalnızca `SparseFile`/`Compressed` bayrağı varsa çağrılır (performans notu),
  okuma hatasında 0 döner, çökmez.
- `Core/Scanning/LongPath.cs` — `\\?\` öneki ekleme/kaldırma (260 karakter sınırı).
- `Core/Scanning/DirectoryScanner.cs` — `IAsyncEnumerable` ile akış (biriktirme yok),
  `IgnoreInaccessible = true`, `AttributesToSkip = ReparsePoint`, hedef başına
  timeout, `CancellationToken`.
- `Core/Scanning/ScanStatus.cs` — Ok / PartiallyDenied / NotFound / Locked /
  TimedOut / Cancelled. "0 bayt" ile "ölçemedim" ayrı.
- `Core/Scanning/ScanCounters.cs`, `ScannedFile.cs`, `ScanProgress.cs`,
  `DirectoryScanSummary.cs` (`HasSparseDiscrepancy` ile sparse farkı).

### Konsol dry-run (Faz 1 çıktısı — UI yok, silme yok)

- Yeni proje `DevDiskCleaner.Cli` (`net8.0`, çıktı adı `ddc`), çözüme eklendi.
- `Cli/Program.cs` — verilen klasörleri tarar, fiziksel boyutu ve PathGuard
  kararını yazar; `--timeout <sn>`, Ctrl+C ile iptal. Tam ölçülemeyen hedef varsa
  çıkış kodu 1.
- `Cli/ConsoleProgressLine.cs` — tek satırda ilerleme; `Progress<T>` kullanılmıyor
  (kuyruğa alınan bildirimler özet satırlarının arasına düşüyordu). Çıktı
  yönlendirilmişse ilerleme hiç basılmaz.
- `Cli/ByteFormatter.cs` — Türkçe (virgüllü) bayt biçimleme.

### Testler — 82 test

- `Tests/Infrastructure/TempDirectoryFixture.cs` — `IDisposable` geçici ağaç;
  `mklink /J` ile junction, `fsutil sparse` ile sparse dosya üretir. Hiçbir test
  gerçek sistem yolunu silmez veya kapsama almaz.
- `Tests/Safety/PathGuardTests.cs` — kod yazılmadan önce yazıldı. Tüm kötü yol
  vakaları + ret gerekçesinin doğruluğu.
- `Tests/Safety/RuleScopeTests.cs`, `Tests/Scanning/LongPathTests.cs`.
- `Tests/Scanning/Win32DiskUsageReaderTests.cs` — 512 GB mantıksal / ~0 fiziksel
  sparse dosyada fiziksel boyut doğrulanır.
- `Tests/Scanning/DirectoryScannerTests.cs` — junction izlenmemesi, kendine dönen
  junction'da sonsuz döngü olmaması, kilitli dosya, iptal, timeout, 300+ karakter
  yol, akış halinde sayım.

### Bu fazda yakalanan iki hata

1. `PathGuard` uzunluk kontrolünü korunan-klasör kontrolünden önce yapıyordu;
   `C:\Windows` "yol köke çok yakın" gerekçesiyle reddediliyordu. Sıra düzeltildi,
   gerekçeyi sabitleyen test eklendi.
2. 8.3 kısa ad kontrolü yalnızca normalleştirme sonrası yapılıyordu;
   `Path.GetFullPath` var olan kısa adı uzun adına çevirdiği için kontrol boşa
   çıkıyordu. Artık ham girdide de kontrol ediliyor.

### Plandan bilinçli sapma

`PathGuard` planda `static`; burada kural kapsamı (`IRuleScope`) kurucuya verilen
bir sınıf. Sebep plan §10'un kendi gereği: testlerin allow-list'i geçici test
ağacıyla sınırlaması gerekiyor, statik global kapsamla bu yapılamaz.
`AssertDeletable` çağırma zorunluluğu değişmedi.

### Sonraki faza bırakılanlar (plan gereği)

- `RuleScope` şimdilik çağırandan kök listesi alıyor; gerçek kaynağı Faz 2'de
  kural dosyası olacak.
- `CleanupTarget`, `ScannedTarget`, `PlanBuilder`, WPF kabuğu → Faz 2.
- Silme kodu yok; `FileSystemExecutor`/`LockDetector`/journal → Faz 3.
