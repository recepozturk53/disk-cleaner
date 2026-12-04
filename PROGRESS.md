# DevDiskCleaner — İlerleme

Kapsam ve kurallar: [DISK_CLEANER_PLAN.md](DISK_CLEANER_PLAN.md) §11 yol haritası.
Fazları `/adim fazN` ile ilerletiyoruz; her faz `dotnet build -warnaserror` +
`dotnet test` yeşil olmadan tamamlanmış sayılmaz.

| Faz | Ad | Durum |
|---|---|---|
| 0 | Ortam + iskelet | ✅ |
| 1 | İskelet (temel güvenlik) | ✅ |
| 2 | Kurallar ve tarama | ✅ |
| 3 | Yürütme | ✅ |
| 4 | Detector'lar | ⬜ |
| 5 | Yükseltme ve cila | ⬜ |
| 6 | Dağıtım | ⬜ |

Son doğrulama: build ✅ (0 uyarı, `-warnaserror`) · test ✅ 201/201.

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

## Faz 3 — Yürütme ✅

Çıktı: Safe hedefleri **gerçekten silebilen** uygulama. Silme tek yoldan geçer:
işaretle → onay ekranı → `CleanupSelection` → `CleanupRunner`.

### Silme çekirdeği (plan §8)

- `Core/Execution/FileSystemExecutor.cs` — ★ silen tek bileşen. `ClearDirectoryContents`
  (önbellekler: içi boşalt, klasörü bırak), `DeleteDirectory`, `DeleteFiles`,
  `DeleteVersionsExcept`. **Guard yalnızca köke değil, silinen her dosya ve alt
  klasöre uygulanır**: kapsamdan çıkan yol tek dosya düzeyinde yakalanır. Junction
  izlenmez ve silinmez, "izlenmedi" diye raporlanır. Boyut silmeden **hemen önce**
  fiziksel olarak ölçülür. Salt okunur bayrağı kaldırılır.
- `Core/Execution/CleanupRunner.cs` — plan §8'in beş adımı: preflight → risk sırası
  (Safe→Moderate→Sensitive) → hedef başına try/catch → gerçek boş alan ölçümü →
  günlük. Hedefler **sıralı** yürütülür (taramanın tersine): silme geri alınamaz,
  paralelde iptal anında ne yarım kaldığı belirsizleşir.
- `Core/Safety/PreflightChecks.cs` — yürütmeden hemen önce guard kararı **yeniden**
  sorulur (yol tarama sonrası junction'a dönüşmüş olabilir), hedef hâlâ var mı,
  kilitleyen süreç var mı.
- `Core/Execution/CommandExecutor.cs` — araç komutu her zaman elle silmeye tercih
  edilir. `ArgumentList` ile çalışır, komut satırı birleştirilmez (kural dosyasından
  gelen argüman kabukta yorumlanmaz). Başarısızsa fallback, ve kullanıcıya bildirilir.
- `Core/Execution/ExecutionJournal.cs` — append-only JSONL, `%LOCALAPPDATA%`.
  Guard reddi ve hata da yazılır. **Yazılamazsa yürütme durmaz** (disk dolu olabilir,
  ki uygulamanın kullanılma sebebi bu); hata `LastError`'a düşer, UI gösterir.
- `Core/Execution/RestartManagerLockDetector.cs` — RmStartSession/RmRegisterResources/
  RmGetList. ★ `RmShutdown` **bilinçli olarak kullanılmıyor**: uygulama süreç öldürmez.
- `Core/Execution/ProcessDetails.cs` — kilitleyen sürecin tam komut satırı (CIM) ve
  parent'ı (`NtQueryInformationProcess`). Okunamazsa "bilinmiyor" yazılır, boş
  bırakılıp "zararsız süreç" izlenimi verilmez.
- `Core/Execution/` diğer: `ICleanupExecutor`, `CleanupOutcome`, `TargetExecutionResult`,
  `ExecutionReport`, `ExecutionProgress`, `DeletionTally`, `LockPolicy`, `LockingProcess`,
  `ILockDetector`, `IFreeSpaceReader` + `DriveFreeSpaceReader`.

### Onay kapısı (plan §7 adım 4)

- `Core/Planning/CleanupSelection.cs` — yürütmeye **yalnızca bu nesne** girer.
  Hassas hedef seçiliyse `"SİL"` yazılmadan `IsApproved` false kalır ve
  `CleanupRunner` `InvalidOperationException` fırlatır. Hedefler risk sırasına dizilir.
  `NotFound` hedefler seçime girmez.

### WPF (plan §7 adım 4-5)

- `ShellStep` → `Confirm`, `Executing`, `Report` eklendi; `MainViewModel` onay ve
  yürütme akışını yönetir. Guard kapsamı plandaki hedeflerden türetilir
  (`PlanBuilder.CreateScope`), bu yüzden yürütücü plan hazır olmadan kurulmaz.
- `TargetViewModel` seçilebilir; `IsSelected` varsayılanı `ScannedTarget.IsSelectedByDefault`
  (Sensitive asla işaretli gelmez). `CategoryViewModel.IsAllSelected` üç durumlu ve
  **"tümünü seç" hassas hedefleri atlar** (kabul kriteri 7).
- `MainWindow.xaml` — seçim kutuları, onay ekranı (hedef + `Consequence` + "geri
  alınamaz" uyarısı + yalnızca gerektiğinde `SİL` kutusu), yürütme ekranı (iptal),
  rapor ekranı (hedef bazında sonuç, ölçülen disk değişimi, günlük yolu).
- `ProceedThroughLocks` kutusu varsayılan kapalı; metni "süreç kapatılmaz" diyor.

### CLI

- `--execute` eklendi; varsayılan hâlâ dry-run. Hassas hedef için `--yes-sensitive`,
  kilitli hedefte denemek için `--proceed-locked` gerekir.
- `--execute` + `--paths` **reddedilir**: serbest yol silinemez (plan §3).

### Testler — 201 test (Faz 2'de 137)

- `Tests/Execution/FileSystemExecutorTests.cs` (14) — kapsam dışı yol reddi, korunan
  kişisel klasör reddi, içi boşalt/klasör kalsın, kilitli dosyada kısmi başarı,
  salt okunur dosya, **junction'ın ucundaki dosya hayatta kalır**, kapsam dışı tek
  dosyanın atlanıp diğerlerinin silinmesi, boş `keep` kümesinde hiçbir sürümün
  silinmemesi, iptal, 300+ karakter yol.
- `Tests/Execution/CleanupRunnerTests.cs` (19) — onaysız seçim yürütülmez, NotFound ≠
  0 bayt, guard reddi raporlanır ve dosya hayatta kalır, kilitli hedef atlanır ve
  **komut satırı raporlanır**, `ProceedAnyway`, bir hedef patlasa diğeri devam eder,
  risk sırası, iptalde kalan hedefler "iptal", her hedef günlüğe yazılır, ölçülen
  disk değişimi kazançtan ayrı, ölçülemezse `null`, araç komutu fallback'i +
  bildirimi, fallback yoksa dosya kalır, başarılı komutun kazancı ölçümle gelir,
  `KeepVersions` detector olmadan silmez, yönetici hedefi, kısmi başarı, ilerleme.
- `Tests/Execution/CleanupSelectionTests.cs` (10), `ExecutionJournalTests.cs` (6),
  `CommandExecutorTests.cs` (8), `PreflightChecksTests.cs` (6).
- `Tests/Execution/FakeLockDetector.cs` — gerçek Restart Manager test içinde
  deterministik kılınamadığı için sahte tespitçi; `FakeFreeSpaceReader`.
- ★ Hiçbir test gerçek sistem yolunu silmez veya kapsama almaz; guard'ın allow-list'i
  her zaman `TempDirectoryFixture` ağacı.

### Bu fazda yakalanan iki şey

1. `CommandExecutor.SplitArguments` `internal` yazılmıştı, test projesi göremedi.
   `InternalsVisibleTo` eklemek yerine public yapıldı: argüman ayırma davranışı
   (tırnaklı yolun tek argüman kalması) kural dosyası yazanı doğrudan ilgilendiren
   bir sözleşme, gizli detay değil.
2. `CleanupSelection` ilk hâlinde kendi `LockPolicyChoice` enum'unu taşıyordu;
   `Execution.LockPolicy` ile ikizdi. Planning tarafı kaldırıldı — iki enum'un
   zamanla ayrışması, "atla" demenin yürütmede "devam et" anlamına gelmesi riskiydi.

### Bilinçli ertelenenler

- **Gerçek makinede `--execute` denemesi yapılmadı.** Kullanıcı istemedi: CLI verilen
  kural dosyasını gömülü kurallarla birleştirdiği için izole deneme yapmak kural
  birleştirmeyi atlayan plan dışı bir anahtar gerektiriyordu. Silme yolu 64 yeni
  testle kapsanmış durumda; WPF kabuğu başlatılıp ayakta kaldığı doğrulandı.
- **`KeepVersions` hiçbir şey silmiyor** (hedef `Skipped` döner): korunacak sürümü
  çözecek detector Faz 4'te. Boş küme "hepsini sil" sayılmaz — yanlış NDK sürümünü
  silmek build'i kırar (plan §5).
- **Yönetici hedefleri atlanıyor** (`Skipped`, sebebi raporlanır): yükseltilmiş
  yardımcı süreç + named pipe Faz 5 (plan §9). Yönetici olarak koşan bir makinede
  hedef gerçekten silinir; test bu iki sonucun ikisini de kabul ediyor.
- **`MainViewModel` için birim testi yok** (Faz 2 gerekçesi geçerli: test projesi
  `net8.0` ve yalnızca Core'a referans veriyor). Onay kapısı ve risk sırası
  `CleanupSelection` ve `CleanupRunner` testlerinde kapsanıyor; UI o mantığı
  tekrarlamıyor, çağırıyor.
- **Süreç kapatma seçeneği UI'da yok.** Plan §8 üç seçenek sayıyor (Atla / Süreci
  kapat / Zorla devam); "Süreci kapat" yazılmadı çünkü uygulamanın süreç öldürmesi
  demek. Kullanıcı kilitleyen sürecin adını, pid'ini ve tam komut satırını görüyor
  ve kendisi kapatıp yeniden tarıyor. Plandan sapma değil, §8'in "uygulama kendi
  inisiyatifiyle süreç öldürmez" kuralının uygulanması — ama planda yazan seçenek
  listesi bu hâliyle iki maddeli.
