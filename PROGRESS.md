# DevDiskCleaner — İlerleme

Kapsam ve kurallar: [DISK_CLEANER_PLAN.md](DISK_CLEANER_PLAN.md) §11 yol haritası.
Fazları `/adim fazN` ile ilerletiyoruz; her faz `dotnet build -warnaserror` +
`dotnet test` yeşil olmadan tamamlanmış sayılmaz.

| Faz | Ad | Durum |
|---|---|---|
| 0 | Ortam + iskelet | ✅ |
| 1 | İskelet (temel güvenlik) | ✅ |
| 2 | Kurallar ve tarama | ✅ |
| 3 | Yürütme | ⬜ |
| 4 | Detector'lar | ⬜ |
| 5 | Yükseltme ve cila | ⬜ |
| 6 | Dağıtım | ⬜ |

Son doğrulama: build ✅ (0 uyarı, `-warnaserror`) · test ✅ 137/137.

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

## Faz 2 — Kurallar ve tarama ✅

Çıktı: kuralları yükleyen, hedefleri ölçen ve raporlayan, **hiçbir şey silmeyen**
uygulama (WPF kabuğu + CLI).

### Kural şeması ve gömülü varsayılanlar (plan §6)

- `Core/Rules/CleanupMethod.cs` — ClearDirectoryContents / DeleteDirectory /
  DeleteFiles / ToolCommand (fallback'li) / KeepVersions. `AffectedPaths` ile
  tarama ve kapsam yolları türetilir.
- `Core/Rules/CleanupTarget.cs` — `SafetyRationale` + `Consequence` zorunlu alan.
  `IsSelectedByDefault` Sensitive hedefte kural ne derse desin `false`
  (kabul kriteri 7); `NeedsExplicitConsent` Sensitive'de her zaman `true`.
- `Core/Rules/RuleDocument.cs` — JSON DTO'ları (ham, doğrulanmamış girdi).
- `Core/Rules/RuleLoader.cs` — birleştirme: gömülü → `%APPDATA%\DevDiskCleaner\rules.json`
  → `--rules <path>`. **Risk düşürme engeli** burada; düşürme denemesi yok sayılır
  ve `RuleLoadIssue` olarak bildirilir. Geçersiz hedef atlanır, yükleme durmaz.
- `Core/Rules/BuiltInRules.cs` + `built-in-rules.json` (gömülü kaynak) — **21 Safe
  hedef**: Temp, CrashDumps, uv/pip/npm/yarn/pnpm/NuGet/Cargo önbellekleri,
  NVIDIA DXCache+GLCache, D3DSCache, VS Code CachedData+GPUCache, Edge/Chrome
  Cache+Code Cache+GPUCache, Gradle caches, Playwright.
- `Core/Rules/PathExpander.cs` — `%LOCALAPPDATA%` çözme. Tanımsız değişken
  **sessizce geçilmez**: `ExpandEnvironmentVariables` metni olduğu gibi döndürür ve
  ortaya göreli yol çıkar (çalışma dizinine göre çözülür → yanlış klasör riski).
  Çözülemeyen yol hedefi atlar.
- `Core/Rules/FileRuleProvider.cs`, `IRuleProvider.cs`, `RuleFormatException.cs`,
  `RuleSet.cs`, `RuleLoadIssue.cs`, `RuleJson.cs`.

### Planlama (plan §4, §7)

- `Core/Planning/ScannedTarget.cs` — `AllocatedBytes` ile kazanç; `IsMeasurementReliable`,
  `HasSparseDiscrepancy`.
- `Core/Planning/CleanupPlan.cs` + `PlanCategory` — kategori ağacı boyuta göre azalan;
  `PresentTargets` (NotFound olanlar listelenmez), `UnreliableTargets`,
  `DefaultSelectionAllocatedBytes` (Sensitive hariç).
- `Core/Planning/PlanBuilder.cs` — hedef başına paralel (≤8), hedef içinde sıralı;
  hedef başına timeout; iptalde **kısmi plan döner**, iş çöpe atılmaz.
  `CreateScope` ile hedef yollarından `IRuleScope` türetilir.
  `CombineStatus`: en kötü durum kazanır, hepsi yoksa NotFound.
- `Core/Planning/PlanProgress.cs`.

### WPF kabuk — salt okunur (plan §7 adım 1-3)

- `App/ViewModels/` — `MainViewModel` (sürücü seçimi → tarama → sonuç ağacı),
  `DriveViewModel`, `CategoryViewModel`, `TargetViewModel`, `ShellStep`,
  `ObservableObject`, `RelayCommand`.
- `App/MainWindow.xaml` — üç adım tek pencerede; `TreeView` ile kategori ağacı.
  Her hedefte `SafetyRationale` + `Consequence` **görünür** (kabul kriteri 8).
  Risk renkleri: Safe nötr, Moderate sarı, Sensitive kırmızı.
- `App/Services/ByteFormatter.cs`, `BooleanToVisibilityConverter.cs`.
- Silme çağrısı **yok**. `TargetViewModel.SizeText` ölçüm güvenilmezse boyut yerine
  "ölçülemedi" yazar — "0 B" ile karışmaz.

### CLI (Faz 1'den yükseltildi)

- `Cli/Program.cs` — artık kuralları yükleyip kategori bazında raporlar.
  `--rules <dosya>`, `--timeout <sn>`, `--paths <klasör>...` (Faz 1 davranışı).
  Tam ölçülemeyen hedef veya iptal varsa çıkış kodu 1.
- `Cli/AdHocRules.cs` — `--paths` hedefleri Sensitive + `enabledByDefault: false`:
  serbest yol ölçülebilir ama silinebilir hedef sayılmaz (plan §3).
- `Cli/ConsoleProgressLine.cs` — artık `IProgress<PlanProgress>` de uyguluyor.

### Testler — 137 test (Faz 1'de 82)

- `Tests/Rules/RuleLoaderTests.cs` (17) — birleştirme, devre dışı bırakma,
  **risk düşürme engeli**, risk yükseltme, bozuk kullanıcı dosyası gömülü kuralları
  düşürmez, desteklenmeyen şema sürümü, eksik zorunlu metin/id/risk/method,
  geçersiz güncelleme önceki geçerli hâli bozmaz, ToolCommand fallback, iptal.
- `Tests/Rules/BuiltInRulesTests.cs` (9) — her hedefte güvenlik metinleri, id'ler
  tekil, **Faz 2 yalnızca Safe hedef sevk eder**, tarayıcı hedefleri profil kökünü
  işaret etmez (yalnızca Cache/Code Cache/GPUCache/ShaderCache), hiçbir hedef
  korunan kişisel klasörün kendisi değil, paket önbelleklerinde araç komutu tercih
  edilir, her hedefin en az bir yolu var.
- `Tests/Rules/PathExpanderTests.cs` (9), `Tests/Rules/CleanupTargetTests.cs` (5).
- `Tests/Planning/PlanBuilderTests.cs` (15) — ölçüm, NotFound ≠ 0 bayt, dosya hedefi,
  ilerleme bildirimi, iptalde kısmi plan, junction izlenmez, **sparse dosya fiziksel
  boyutla raporlanır** (kabul kriteri 2), kategori sıralaması, Sensitive varsayılan
  seçime girmez, kapsam türetme, geçersiz paralellik.
- `Tests/Planning/ScopeIntegrationTests.cs` (2) — **gömülü kuralların her yolu
  PathGuard'ı geçer** (Faz 3 köprüsü), kapsam dışı yol reddedilir.
- Tüm testler geçici ağaçta; gerçek sistem yolu silinmez veya kapsama alınmaz.

### Bu fazda yakalanan bir hata

`SkippedReparsePointCount` junction'larda **her zaman 0** kalıyor:
`EnumerationOptions.AttributesToSkip = ReparsePoint` junction'ı numaralandırmadan
önce eliyor, bu yüzden `DirectoryScanner`'ın kendi kontrolü hiç görmüyor. Junction
yine de izlenmiyor (davranış doğru), ama "0 junction atlandı" ≠ "junction yok".
Önce bu sayaca dayanan bir test yazıp doğrulama sırasında yakaladım; test gerçek
davranışı (hedefin boş ölçülmesi) doğrulayacak şekilde düzeltildi ve
`ScannedTarget.SkippedReparsePointCount` XML dokümanına bu uyarı yazıldı. UI sayıyı
yalnızca pozitifken gösteriyor.

### Bilinçli ertelenenler

- **Moderate/Sensitive gömülü hedefler → Faz 4.** Hepsi detector'a bağlı
  (kullanılmayan NDK, AVD/system-image eşlemesi, Docker kategorileri + volume
  itemization, IDE workspaceStorage). Kural şeması bunları şimdiden destekliyor
  (`detector`, `itemizedConsent`, `requiresExplicitConsent`, `KeepVersions`).
- **`MainViewModel` için birim testi yok.** Test projesi `net8.0` ve yalnızca Core'a
  referans veriyor; WPF projesine referans vermek `net8.0-windows`'a geçmeyi ve
  `CoreArchitectureTests`'in koruduğu sınırı zayıflatmayı gerektirirdi. ViewModel
  mantığı `PlanBuilder` üzerinde ince bir katman (o tam test edilmiş); XAML bağlama
  ve `DataContext` kurulumu uygulamayı başlatarak doğrulandı (pencere açılıyor ve
  ayakta kalıyor). Gerçek kapsama Faz 3'te onay akışıyla birlikte gelecek.
- **Seçim kutuları ve "tümünü seç" → Faz 3.** Faz 2 ağacı salt okunur; hangi hedefin
  varsayılan işaretli geleceği modelde hesaplanıyor (`IsSelectedByDefault`) ama UI'da
  seçim kontrolü yok, çünkü seçimin tek amacı silme.
- `RiskLevel.Moderate` hiçbir gömülü kuralda kullanılmıyor; enum ve UI rengi hazır.
