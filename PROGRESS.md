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
| 4 | Detector'lar | ✅ |
| 5 | Yükseltme ve cila | ✅ |
| 6 | Dağıtım | ✅ |

Son doğrulama: build ✅ (0 uyarı, `-warnaserror`) · test ✅ 450/450.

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

## Faz 4 — Detector'lar ✅

Çıktı: Moderate/Sensitive hedefler + akıllı koruma. Artık uygulama "hangi klasör
büyük" değil **"hangisi kullanımda"** sorusunu cevaplıyor.

### Detector sözleşmesi (plan §5)

- `Core/Detectors/IToolDetector.cs` — hedefi inceler, **hiçbir şey silmez ve
  değiştirmez**; istisna fırlatmaz (okunamayan durum sonuç olarak döner).
- `Core/Detectors/DetectionStatus.cs` — Detected / NotInstalled / **Unavailable** /
  Inconclusive. ★ `NotInstalled` ("araç yok", güvenilir cevap) ile `Unavailable`
  ("araç var, soramadım") bilinçli olarak ayrı: kabul kriteri 5 bu ayrımdır.
- `Core/Detectors/DetectionResult.cs` — korunacak sürümler, tek tek onaylanacak
  öğeler, kullanıcıya gösterilecek not. **Varsayılan güvenli:** detector bir şeyi
  silinebilir kılmak için *açıkça* söylemeli; sessiz kalması "sil" değil.
  `WithKeep` boş küme verilirse sonucu `Inconclusive`'e çevirir.
- `Core/Detectors/DetectedItem.cs` — ad + boyut + son kullanım + yol. Boyut `long?`:
  `0` ("boş") ile `null` ("bilmiyorum") karışmaz.
- `Core/Detectors/DetectorRegistry.cs` — ad → detector. ★ **Tanınmayan detector adı
  hedefi silinebilir yapmaz** (`Inconclusive`); alternatifi kuralın güvenlik amacını
  tersine çevirirdi. Detector istisna fırlatırsa hedef atlanır, tarama durmaz;
  iptal yutulmaz.
- `Core/Execution/ICommandRunner.cs` — `CommandExecutor` arkasına arayüz; detector
  testleri gerçek `docker`/`uv` çağırmaz (plan §10).
- `Core/Detectors/DirectorySizeProbe.cs` — öğe boyutları her zaman `AllocatedBytes`.

### AndroidSdkDetector — kabul kriteri 6

- `AndroidProjectScanner.cs` — plan §5'in sırası: `android/build.gradle`'daki sabit
  `ndkVersion` → `ReactAndroid/gradle.properties` → RN sürümünden gömülü eşleme.
  **Birden fazla projenin gereksinimi toplanır, birleşimi korunur.** `android`
  klasörü görülünce o dalın içine inilmez (`node_modules` taranmaz).
- `ReactNativeNdkMap.cs` + `react-native-ndk-map.json` (gömülü) — RN → NDK tablosu.
  Tabloda olmayan yeni sürüm için en yakın **küçük-eşit** girdi kullanılır: tahmin
  yukarı yapılmaz, fazladan sürüm korunur (fazladan sürüm silinmez).
- `AvdInventory.cs` — her AVD'nin `config.ini` → `image.sysdir.1`. Varyant adı **tam**
  eşleşir (`google_apis` ≠ `google_apis_playstore`). `ProtectedAvdFiles`:
  `userdata-qemu.img.qcow2`, `sdcard.img` vb. listeye hiç alınmaz.
- `AndroidSdkDetector.cs` — üç hedefi ayrı ele alır (`…ndk`, `…system-images`,
  `…snapshot`). Silmeyi reddettiği durumlar: proje kökü tanımsız, hiçbir projeden
  gereksinim türetilemedi, **gereken sürüm kurulu değil**, bir AVD'nin `config.ini`'si
  okunamadı, hiç AVD bulunamadı. Hepsinde "en yeniyi tut" varsayımı yapılmaz.
  Imaj silme **ABI klasörü** düzeyinde: üst klasörü silmek kullanımdaki kardeş
  varyantı da silerdi.

### DockerDetector — kabul kriteri 5

- ★ **Daemon kontrolü ilk iş:** `docker info --format {{.ServerVersion}}`. Çıkış kodu
  0 olsa bile sunucu sürümü boşsa `Stopped` → "0 GB" değil **"ölçülemedi + Docker
  Desktop'ı açıp yeniden tarayın"**. Daemon kapalıyken volume listesi hiç sorulmaz.
- Çıkış kodu -1 (süreç başlatılamadı) → `NotInstalled`: hedef hiç listelenmez.
- ★ **Volume itemization:** `volume ls --filter dangling=true` ile tek tek listeler;
  `docker volume prune` **hiç çağrılmaz** (test bunu zorluyor). Boyut
  `system df -v`'den gelir; okunamazsa "bilinmiyor" kalır, 0 yazılmaz.
- `ParseDockerSize` — Docker **SI** öneki kullanır (kB=1000); ikilik varsayılsa
  raporlanan kazanç %7 şişerdi. Çözülemeyen metin `null`, 0 değil.

### ToolPresenceDetector

Python/Node/IDE/tarayıcı/genel önbellek: yol var mı + `blockingProcesses` çalışıyor
mu. ★ Kilit **uyarı**, engel değil; metin "uygulama süreç kapatmaz" diyor (plan §8).
Oturumdaki `uv cache clean` → 300 sn timeout → sebebi `uvx` (MCP sunucusu) senaryosu.

### Yeni yöntem tipleri (kural şeması)

- `CleanupMethod.ItemPaths` — ★ **kökü silemez**, yalnızca onaylanan alt yolları.
  `DeleteDirectory` yerine var olmak için var: AVD kökü (`.android\avd`) emülatör
  disklerini içeriyor, kökü silebilen bir yöntemle onay mantığındaki tek bir hata
  kullanıcının emülatör verisini silerdi.
- `CleanupMethod.ItemCommand` — öğe başına araç komutu (`docker volume rm {item}`).
  `RuleLoader` **`{item}` yer tutucusu yoksa hedefi reddeder**: yer tutucusuz komut
  her öğe için aynı çalışır ve toplu silmeye dönüşür. `AffectedPaths` boş → dosya
  sistemi üzerinden silinmesi mümkün değil.

### Onay ve yürütme

- `CleanupSelection` — `approvedItems` (hedef id → öğe id'leri). ★ Tek tek onay
  isteyen hedef için **hiç öğe onaylanmadıysa hedef seçimden çıkar**; detector'ın
  bulmadığı bir kimlik onaylanmış sayılmaz.
- `CleanupRunner` — tespit `IsActionable` değilse hedef atlanır ve **sebep raporlanır**.
  `KeepVersions` artık gerçekten siliyor (`DeleteVersionsExcept`, korunan sürümler
  rapora/günlüğe yazılır). ★ Gate `target.ItemizedConsent` üzerinde, `Items.Count`
  üzerinde değil: "onaylanacak öğe yok" sonucu "o zaman hepsini sil" değildir.
- `ScanStatus.DetectionFailed` — kilitlilikten ayrı yeni durum. "Docker kapalı" ile
  "dosya kilitli" farklı eylem gerektirir (Docker'ı açmak / süreci kapatmak);
  tek durumda birleştirmek kullanıcıyı yanlış işe yönlendiriyordu.
- `PreflightChecks` — `ItemCommand` de komut hedefi sayılır (yolu yok ama işi var).
- `DeletionTally.Absorb` — öğe başına silmelerin sayaçlarını birleştirir.

### Kural dosyası — 9 yeni hedef (toplam 30)

`android.ndk` (KeepVersions), `android.system-images`, `android.avd.snapshots`
(ItemPaths + itemized), `docker.builder-cache`, `docker.dangling-images`,
`docker.stopped-containers`, `docker.volumes` (Sensitive + ItemCommand + itemized),
`vscode.workspace-storage`, `cursor.workspace-storage`.
Docker hedeflerinin **hiçbirinin yolu yok**: silme işini Docker'ın kendisi yapar,
`.vhdx`'e elle dokunulmaz (plan §5).

### UI ve CLI

- `App/ViewModels/DetectedItemViewModel.cs` — öğe satırı; **asla varsayılan işaretli
  değil**. Boyut ölçülemezse "ölçülemedi".
- `TargetViewModel` — `Items`, `DetectionNote`, `IsActionable`. `CanSelect` artık
  tespiti başarısız hedefi **işaretlenemez** kılıyor (hedef listede kalır, sebebi
  yazar). `MainWindow.xaml` — detector notu + öğe listesi (ad/boyut/son kullanım).
- `CategoryViewModel` — "tümünü seç" **tek tek onay isteyen hedefleri de atlar**:
  öğeleri okumadan toplu işaretlemek onayın anlamını yok eder.
- `MainViewModel.BuildSelection` — onaylanan öğeleri seçime taşır.
- CLI — `--projects <klasör>...` (NDK gereksiniminin aranacağı kökler), tespit notu,
  öğe listesi. Tek tek onay isteyen hedefler **sessizce düşmez**, atlandıkları
  satır satır yazılır: CLI öğe öğe onay toplamıyor ve "hepsini onayla" kısayolu
  bilinçli olarak yok.

### Testler — 276 test (Faz 3'te 201)

- `Tests/Detectors/AndroidSdkDetectorTests.cs` (13) — ★ **27.1 kuruluyken 28.2 varken
  27.1 korunur** (kabul kriteri 6), gradle/properties/RN-sürümü üç yol, projelerin
  birleşimi, proje yok → silme yok, gereken sürüm kurulu değil → silme yok,
  kullanılmayan imaj listelenir, **varyant adı tam eşleşir**, okunamayan `config.ini`
  tüm imaj silmeyi engeller, snapshot listelenir ama `userdata-qemu` **asla**.
- `Tests/Detectors/DockerDetectorTests.cs` (17) — ★ **kapalı daemon = "ölçülemedi"**,
  daemon ilk kontrol edilir (volume listesi sorulmaz), kurulu değil ≠ kapalı,
  volume'ler tek tek listelenir, **prune hiç çağrılmaz**, okunamayan liste silmeyi
  engeller, boyut bilinmemesi listelemeyi engellemez, SI birim ayrıştırma.
- `Tests/Detectors/DetectionIntegrationTests.cs` (11) — plandan yürütmeye: **kullanılmayan
  NDK silinir, gereken kalır**; tespit edilemezse hiçbir sürüm silinmez; yalnızca
  onaylanan imaj silinir; onaysız itemized hedef **hiç yürütülmez**; detector'ın
  bulmadığı kimlik silme yetkisi vermez; ★ **`itemizedConsent` kaybolsa bile kök
  hayatta kalır**; onaylanan snapshot silinir, `userdata-qemu` kalır; Docker kapalı →
  `DetectionFailed` ≠ `Locked`; kurulu olmayan araç listelenmez; volume'ler öğe
  başına komutla silinir; hassas hedef hâlâ yazılı onay ister.
- `Tests/Detectors/DetectorRegistryTests.cs` (6), `ReactNativeNdkMapTests.cs` (14),
  `ToolPresenceDetectorTests.cs` (5), `Tests/Rules/ItemizedRuleSafetyTests.cs` (5).
- `Tests/Detectors/AndroidFixture.cs` — sahte SDK/proje/AVD ağacı;
  `FakeCommandRunner.cs` — sahte `docker`.
- ★ Hiçbir test gerçek sistem yolunu silmez; guard'ın kapsamı her zaman geçici ağaç.

### Bu fazda yakalanan üç şey

1. **`itemizedConsent` kapısı yanlış yerdeydi.** İlk hâlinde `NeedsItemizedConsent`
   (= kural bayrağı **ve** `Items.Count > 0`) üzerinde duruyordu; detector öğe
   bulamadığında hedef kökün tamamına uygulanan `DeleteDirectory`'ye düşüyordu —
   yani AVD kökü silinebilirdi. Kapı kural bayrağına taşındı ve ayrıca `ItemPaths`
   yöntemi eklendi: artık iki bağımsız savunma var. `ItemizedRuleSafetyTests` ve
   `ItemizedRootSurvivesEvenWhenTheConsentFlagIsLost` bunu sabitliyor.
2. **Tespit başarısızlığı `ScanStatus.Locked` olarak raporlanıyordu.** Gerçek makinede
   CLI çıktısı Docker kapalıyken "ölçülemedi — kilitli" diyordu; kullanıcıyı süreç
   kapatmaya yönlendiren yanlış bir sebep. `DetectionFailed` durumu eklendi.
3. **`CommandResult.Message` ayrıştırmaya uygun değildi** (300 karaktere kısaltılıyor
   ve hata akışıyla birleşiyor). Detector'lar `docker volume ls` çıktısını okuduğu
   için ayrı `StandardOutput` alanı eklendi.

### Gerçek makinede doğrulandı (dry-run, silme yapılmadı)

- Android: 4,01 GB snapshot bulundu ve **öğe olarak** listelendi; `userdata-qemu`
  listeye girmedi.
- Docker kapalıydı → "ölçülemedi — tespit doğrulanamadı · Docker Desktop'ı açıp
  yeniden tarayın". **Kabul kriteri 5 canlı doğrulandı.**
- NDK: varsayılan kökte (kullanıcı profili) proje yok → hiçbir sürüm silinmedi.
  `--projects D:/projects` ile projeler bulundu ve NDK 25.1/26.1/27.0 gereksinimi
  çıktı; kurulu tek sürüm 27.1 olduğu için detector **silmeyi reddetti**.
  Kabul kriteri 6'nın korumacı dalı gerçek veride çalıştı.

### Bilinçli ertelenenler

- **Docker volume'ü için `--execute` CLI'dan yapılamaz** (tek tek onay arayüz işi).
  Yürütme yolu testlerle kapsandı; UI'da öğe kutuları var.
- **Kullanılmayan IDE eklentileri ekranı yok** — plan §12 bunu kapsam dışı sayıyor
  (kurulu araç, önbellek değil). `extensions` hiçbir kurala girmedi.
- **Proje kökü ayarı UI'da yok:** `DetectorRegistry.DefaultProjectRoots()` kullanıcı
  profilini tarıyor; sürücü kökleri bilinçli olarak eklenmedi (plan §2 performans
  uyarısı). Projesi profil dışında olan kullanıcıda NDK hedefi hiçbir şey silmez.
  Kural düzenleyici ve ayarlar Faz 5'te; CLI'da `--projects` zaten var.
- **`docker rmi <tag>` (etiketli eski imaj, plan §5 tablosunda Moderate)** yazılmadı:
  hangi etiketin "eski" olduğu kullanıcı kararı, itemization gerektiriyor ve Docker
  kapalıyken denenemiyor. Kural şeması (`ItemCommand`) bunu şimdiden destekliyor.
- **`MainViewModel` için birim testi yok** (Faz 2-3 gerekçesi geçerli: test projesi
  `net8.0`, yalnızca Core'a referans veriyor). Öğe onayı mantığı
  `CleanupSelection` ve `CleanupRunner` testlerinde kapsanıyor.

## Faz 5 — Yükseltme ve cila ✅

Çıktı: yönetici hedeflerini ayrı yükseltilmiş süreçte çalıştıran, raporunu dışa
aktarabilen, ayarlanabilir ve kural düzenleyicisi olan uygulama + imzalanabilir
self-contained tek dosya yayın.

### Yükseltilmiş yardımcı süreç (plan §9)

- `Core/Elevation/ElevationRequest.cs` — kanal sözleşmesi. **Yol taşımaz, hedef
  id'si taşır**; yolu yükseltilmiş süreç kendi kurallarından çözer. `TryParse` ham
  girdi kabul eder: bozuk JSON, tanınmayan sürüm, boş liste, yol ayırıcısı veya
  kabuk karakteri taşıyan id → `null`, istisna yok. Bir id bozuksa **istek tümden**
  reddedilir (kısmi kabul yok).
- `Core/Elevation/ElevationResponse.cs`, `ElevationStatus.cs` — Completed /
  DeclinedByUser / Rejected / Cancelled / Failed / Unavailable. UAC reddi bir hata
  değil, ayrı durum.
- `Core/Elevation/ElevationPipe.cs` — satır temelli protokol; kanal adı her çağrıda
  yeni GUID (`IsValidName` ile süzülür), okuma **64 KiB ile sınırlı** (satır sonu
  göndermeyen karşı taraf belleği tüketemez).
- `Core/Elevation/ElevationRequestHandler.cs` — yükseltilmiş taraftaki son savunma:
  bilinmeyen id, `requiresElevation` olmayan hedef ve eksik yazılı onay reddedilir.
  **Onay ikinci kez doğrulanır; çağırana güvenilmez.** Ölçüm yapmaz, yalnızca siler.
- `Core/Elevation/NamedPipeElevationBroker.cs` — sunucu **yükseltilmemiş** tarafta
  (kanalı biz yaratırız, yardımcı bize bağlanır), tek örnekli, bağlanma ve iş için
  ayrı zaman aşımı. Yanıt okunamazsa "0 bayt" denmez, "günlüğe bakın" denir.
- `Core/Elevation/ElevatedProcessLauncher.cs` — `runas`; `ERROR_CANCELLED` (1223)
  → `DeclinedByUser`. Yardımcı `AppContext.BaseDirectory`'de aranır, **PATH'te
  değil** (aynı adlı başka program yükseltilemez).
- Yeni proje `DevDiskCleaner.Elevated` (`net8.0-windows`, konsol) + `app.manifest`
  `requireAdministrator`. UI yok, tarama yok, komut satırından **yalnızca kanal adı**
  alır. Kuralları kendi yükler; istekteki `rulesPath` kural yüklemek için
  kullanılmaz (kanala yazabilen taraf silinecek yolu belirleyemez).
- `App/app.manifest` — **`asInvoker`** (plan §9). App'in csproj'u Elevated'ı
  `ReferenceOutputAssembly=false` ile yanına kopyalar.
- `CleanupRunner` — artık opsiyonel `IElevationBroker` alır. Yönetici hedefleri
  seçimden çıkarılır ve **tek çağrıda** devredilir (hedef başına UAC istemi yok);
  devretme olmazsa hedefler "atlandı" olarak raporlanır. `isElevated` enjekte
  edilebilir: testler yükseltilmiş kabukta da aynı sonucu verir.

### Yönetici hedefleri (plan §9, §12)

`built-in-rules.json`'a "Yönetici Hedefleri" kategorisi: `windows.temp` (Safe),
`windows.update-download` ve `windows.cbs-logs` (Moderate, varsayılan kapalı),
`windows.component-store-reset` (DISM `/ResetBase`, **Sensitive + açık onay +
fallback YOK**; WinSxS'e elle dokunulmaz). Her birinin `Consequence` metni
"Yönetici izni istenir" ile biter ve `/ResetBase` "GERİ ALINAMAZ" diyor.

### Rapor dışa aktarma (plan §7 adım 4 ve 6)

- `Core/Reporting/ReportWriter.cs` — dry-run ve sonuç raporu; düz metin, Markdown,
  JSON. Her satırda yol, boyut, risk, **neden güvenli** ve **sonuç**. Ölçülemeyen
  hedefte boyut yerine "ölçülemedi". JSON **ham bayt** yazar (yuvarlanmış metin
  yeniden toplanamaz) ve `measurementReliable` ayrı alan.
- `Core/Reporting/ByteText.cs`, `ReportFormat.cs`.
- App: onay ve rapor ekranlarında "Panoya Kopyala" / "Dosyaya Kaydet" /
  "Günlüğü Aç". CLI: `--report <dosya>`, `--report-format`, biçim uzantıdan türetilir.

### Ayarlar ve kural düzenleyici

- `Core/Settings/AppSettings.cs`, `SettingsStore.cs` —
  `%APPDATA%\DevDiskCleaner\settings.json`. **Güvenlik kapısı kapatan anahtar yok**
  (yazılı onay, guard, risk düşürme engeli ayarlanamaz); `Normalized()` aralık dışı
  zaman aşımı/paralelliği düzeltir. Bozuk dosya varsayılanlara düşer ve sebep
  `LastError`'da bildirilir — sessizce yutulmaz.
- `Core/Rules/RuleEditor.cs`, `TextRuleProvider.cs`, `RuleValidation` — doğrulama
  **gerçek `RuleLoader`'ı** çalıştırır (risk düşürme engeli ve zorunlu metinler aynı
  koddan geçer), ayrıca `PathGuard`'ı sorar: silinemeyecek yol kaydetme anında
  söylenir. Geçersiz metin dosyaya **dokunmaz**; kaydetme atomik (tmp + move).
- `App/ViewModels/SettingsViewModel.cs` + `MainWindow.xaml`'de ayar paneli
  (`ShellStep.Settings`).

### Yayın (plan §11)

- `publish.ps1` — build `-warnaserror` + test yeşil olmadan yayın üretmez.
  Self-contained tek dosya, ReadyToRun, **trimming KAPALI** (WPF trim'i
  desteklemiyor; XAML'den yansımayla çözülen tür sessizce kaybolur). App ve Elevated
  **aynı klasöre** yayınlanır; yardımcı eksikse betik hata verir. İmzalama
  `-CertificateThumbprint` ile; sertifika yoksa yayın üretilir ama **uyarı** yazar.

### Testler — 371 test (Faz 4'te 276)

- `Tests/Elevation/ElevationContractTests.cs` (34) — sözleşme gidip gelmesi, bozuk
  metin, tanınmayan sürüm, **yol/kabuk karakteri taşıyan id**, bir id bozuksa
  tümden ret, kanal adı tahmin edilemezliği, yarım mesaj, **sınırsız okuma yok**.
- `Tests/Elevation/ElevationRequestHandlerTests.cs` (7) — bilinmeyen id reddi,
  yükseltme gerektirmeyen hedef reddi, **yazılı onayın ikinci kez doğrulanması**,
  kapsam dışı yolun yükseltilmiş süreçte de guard'a takılması, iptal.
- `Tests/Elevation/NamedPipeElevationBrokerTests.cs` (6) — **gerçek adlandırılmış
  kanal** üzerinden uçtan uca (yardımcı rolü test içinde; UAC açılmaz), her çağrıda
  yeni kanal adı, süreç başlatılamaması, UAC reddi, bağlanmama zaman aşımı,
  yönetici hedefi yoksa istem açılmaması.
- `Tests/Elevation/ManifestTests.cs` (3) — App `asInvoker`, Elevated
  `requireAdministrator`, `longPathAware`. Bir kod incelemesinin hatırlamasına
  güvenilmiyor.
- `Tests/Reporting/ReportWriterTests.cs` (15) — gerekçe/sonuç metinleri, ölçülemedi
  ≠ 0 B, sparse açıklaması, yönetici işareti, JSON ham bayt, **Markdown'da boru
  işareti kaçırma**, atlanan/reddedilen hedefin raporda görünmesi.
- `Tests/Settings/SettingsStoreTests.cs` (16), `Tests/Rules/RuleEditorTests.cs` (7).
- `Tests/Execution/CleanupRunnerTests.cs` +4 — broker'a devretme, **UAC reddi
  atlandı olarak raporlanır ve dosya yerinde kalır**, yükseltilmiş sonucun ana
  günlüğe yazılması, broker yoksa devretme yapılmaması.
- `Tests/Rules/BuiltInRulesTests.cs` +3 — yönetici hedefleri varsayılan işaretsiz ve
  metni "Yönetici izni istenir" diyor, `/ResetBase` Sensitive + fallback'siz,
  `windows.temp` Windows klasörünün kendisi değil.
- `Tests/Infrastructure/WindowsOnlyFactAttribute.cs`, `Execution/FakeElevationBroker.cs`.
- ★ Hiçbir test gerçek sistem yolunu silmez, hiçbiri gerçek bir süreci yükseltmez.

### Bu fazda yakalanan iki şey

1. **Yönetici hedefi varsayılan işaretli geliyordu.** `windows.temp` Safe ve
   `enabledByDefault: true` olduğu için `IsSelectedByDefault` `true` dönüyordu:
   taramadan sonra "Temizliği Başlat"a basan kullanıcıya beklemediği bir UAC istemi
   çıkardı ve onayın anlamını zayıflatırdı. `CleanupTarget.IsSelectedByDefault`
   artık `RequiresElevation` hedeflerini de kural ne derse desin dışlıyor —
   `Sensitive` ile aynı mantık. Testi doğrulama sırasında yakaladı.
2. **`ElevationRequestHandler`'ın yürütücüsü hedefleri atlıyordu.** `CleanupRunner`
   yükseltilmemiş süreçte `RequiresElevation` hedefini atladığı için, yükseltilmiş
   süreçte de atlıyordu (test süreci yönetici değil). Yürütücü artık
   `isElevated: () => true` ile kuruluyor; bu aynı zamanda testleri yükseltilmiş
   kabuktan bağımsız kıldı.

### Gerçek makinede doğrulandı (dry-run, silme yapılmadı)

- `ddc --report rapor.md` → 28 hedef, 8,1 GB; Markdown tablosu gerekçe ve sonuç
  metinleriyle üretildi.
- Yönetici hedefleri tarandı ve ölçüldü (`C:\Windows\Temp` 14,5 MB, CBS 8,9 MB,
  SoftwareDistribution\Download 8,6 MB), üçü de "yönetici" etiketiyle ve
  **varsayılan işaretsiz** listelendi.
- Yayın gerçekten üretildi ve **gömülü manifestler Win32 kaynak API'siyle okundu**:
  `DevDiskCleaner.App.exe` → `asInvoker`, `DevDiskCleaner.Elevated.exe` →
  `requireAdministrator`. Yardımcıyı yükseltilmemiş kabuktan çalıştırma denemesi
  Windows tarafından reddedildi (beklenen davranış).

### Bilinçli ertelenenler

- **Tarama paralelliği ayarı sonraki açılışta etkili.** `PlanBuilder` paralelliği
  kurucuda sabitliyor; ayarı anında uygulamak için builder'ı yeniden kurmak gerekir.
  Sessizce yok saymak yerine ayar panelinde kullanıcıya yazıldı.
- **`AutoSaveReport` ayarı tutuluyor ama App'te otomatik kaydetme tetiklenmiyor;**
  kullanıcı "Raporu Kaydet"e basıyor. CLI'da `--report` zaten var.
- **Kod imzalama çalıştırılmadı** — sertifika yok. `publish.ps1` imzalama ve
  doğrulama adımlarını içeriyor ve sertifikasız yayında uyarı veriyor; gerçek imza
  Faz 6'nın işi.
- **Rapor kaydetmede dosya seçme penceresi yok;** rapor ayarlardaki klasöre
  zaman damgalı adla yazılıyor ve yol durum satırında gösteriliyor.
- **`MainViewModel`/`SettingsViewModel` için birim testi yok** (Faz 2-4 gerekçesi:
  test projesi `net8.0`, yalnızca Core'a referans veriyor). Rapor üretimi, ayar
  doğrulama ve kural doğrulama mantığının tamamı Core'da ve test altında.

## Faz 6 — Dağıtım ✅

Çıktı: imzalanabilir dağıtım paketi (winget + MSI) ve **imzalı kural güncelleme
kanalı** — kurallar uygulama güncellemesi gerektirmeden dağıtılabilir.

### İmzalı kural kanalı (plan §11, Faz 6)

- `Core/Updates/SignedRuleEnvelope.cs` — zarf: `payload` (**ham metin**) + `signature`
  + `keyId` + `publishedAt`. Payload bilinçli olarak ayrıştırılmadan tutulur: JSON'u
  nesneye çevirip yeniden seri hale getirmek imzayı bozar veya daha kötüsü,
  doğrulanan bayt ile kullanılan baytı ayırır.
- `Core/Updates/RsaRuleSignatureVerifier.cs` — RSA-SHA256/PKCS#1. Yalnızca **açık**
  anahtar tutar; kısa anahtar (<2048 bit) ve bozuk gömülü anahtar reddedilir.
- `Core/Updates/RuleChannelKeys.cs` — gömülü güven kökü. **Liste şimdilik boş**:
  yayın öncesi gerçek anahtar eklenmeli. Boşken kanal çalışmaz (her belge
  `UnknownKey`) — varsayılan güvenli tarafta.
- `Core/Updates/SignedRuleProvider.cs` — `IRuleProvider`. İmza geçmezse
  `RuleFormatException` → `RuleLoadIssue`; **gömülü kurallar düşmez.**
- `Core/Updates/RuleUpdateClient.cs` — indir → imza → şema → geri alma koruması →
  **atomik** önbellek yazımı (geçici dosya + `File.Move`). Herhangi bir kapı
  geçilmezse diskteki dosyaya dokunulmaz.
- `Core/Updates/HttpRuleChannelSource.cs` — yalnızca `https`, 2 MB yanıt sınırı
  (`Content-Length`'e güvenilmez, akış da sınırlanır). İstekte kullanıcıya/makineye
  ait hiçbir bilgi gönderilmez.
- `Core/Updates/RuleUpdateService.cs` — ayarlara göre kontrol; anahtar yoksa veya
  adres yoksa **istek yapılmaz**.
- `Core/Updates/RuleUpdateStatus.cs`, `RuleUpdateResult.cs`, `SignatureVerdict.cs`,
  `IRuleChannelSource.cs`, `IRuleSignatureVerifier.cs`,
  `RuleChannelUnreachableException.cs`, `RuleChannelJson.cs`.
- `Core/Rules/RuleLoader.cs` — zincir artık: gömülü → **imzalı kanal** → kullanıcı
  dosyası → `--rules`. Kanal kullanıcı dosyasından **önce**: kullanıcının kapattığı
  bir hedef güncellemeyle sessizce geri açılmamalı.
- `Core/Settings/AppSettings.cs` — `ruleUpdateChannelUrl`,
  `checkRuleUpdatesOnStartup` (**varsayılan kapalı**). `Normalized()` https olmayan
  veya ayrıştırılamayan adresi düşürür ve kontrolü de kapatır.

### Paketleme

- `Directory.Build.props` — **sürümün tek kaynağı** (`DevDiskCleanerVersion` 0.6.0).
  MSI ve winget manifestleri buradan okur; test ayrışmayı yakalar.
- `packaging/winget/` — v1.6 üç dosyalı manifest. `Scope: user`.
- `packaging/msi/Product.wxs` — WiX v4, **perUser**, yardımcı süreç ana uygulamanın
  yanında. Kaldırma kullanıcı verisine (kurallar, ayarlar, **günlük**, raporlar)
  dokunmaz.
- `packaging/msi/build-msi.ps1` — MSI + imzalama. İmzasızken bilinçli olarak
  **çıkış kodu 2** döner: "dağıtılabilir" ile "yerel deneme" makine tarafından
  ayırt edilebilir olsun.
- `packaging/release.ps1` — yayın → MSI → manifest. SHA256 **imzalı** dosyadan
  hesaplanır. Sertifika yoksa manifest güncellenmez.
- `tools/sign-rules.ps1` — anahtar üretme + kural imzalama. Özel anahtar depoya
  girmez (`.gitignore`: `*.pem`, `*.pfx`, `*.snk`, `*.key`).

### Arayüz

- `App/ViewModels/SettingsViewModel.cs` + `App/MainWindow.xaml` — kanal adresi,
  "açılışta kontrol et" (varsayılan kapalı) ve "şimdi denetle" düğmesi.
  Adres https değilse onay kutusu ve düğme kapalı.
- `Cli/Program.cs` — `--check-rule-updates`. Ayarda açıksa açılışta da yoklanır;
  "güncelleyemedim" sessizce geçmez, stderr'e uyarı yazılır.

### Testler — 450 test (Faz 5'te 371)

- `Tests/Updates/RsaRuleSignatureVerifierTests.cs` (13) — doğru imza, **payload
  değişikliği**, başka anahtarla imza, tanınmayan kimlik, boş anahtar listesi,
  eksik payload/imza, Base64 olmayan imza, tanınmayan zarf sürümü, kısa anahtar,
  bozuk gömülü anahtar.
- `Tests/Updates/RuleUpdateClientTests.cs` (15) — yazma, **imza geçersizse önbelleğe
  dokunulmaz**, aynı zaman = güncelleme yok, **geri alma reddi**, `publishedAt` yok,
  ağ hatası, bozuk zarf, imzalı ama bozuk payload, desteklenmeyen şema, bozuk
  önbellek, iptal, geçici dosya bırakmama, tanınmayan anahtar, **BOM**.
- `Tests/Updates/SignedRuleProviderTests.cs` (11) — **kurcalanmış kanal gömülü
  kuralları düşürmez**, kanal **risk düşüremez**, zorunlu güvenlik metinlerini
  atlayamaz, kullanıcı dosyası kanalın üstünde kalır, BOM, önbellek konumu.
- `Tests/Updates/RuleUpdateServiceTests.cs` (4) — **varsayılan ayarlarla hiçbir istek
  yapılmaz**, kontrol kapalı, anahtar yok, http adres.
- `Tests/Updates/ChannelWiringTests.cs` (4) — kanal gerçekten
  `RuleLoader.CreateDefault()` zincirinde ve **doğru sırada**. Bu test olmadan tüm
  Faz 6 kodu ölü kod olabilirdi.
- `Tests/Updates/HttpRuleChannelSourceTests.cs` (6), `Tests/Settings/ChannelSettingsTests.cs` (11),
  `Tests/Packaging/PackagingManifestTests.cs` (10) — sürüm senkronu, perUser,
  yardımcı süreç pakette, kaldırma kullanıcı verisini silmez, ProductCode eşleşmesi,
  açıklama dürüstlüğü, depoda özel anahtar yok.
- Hiçbir test ağa çıkmaz (`IRuleChannelSource` sahtesi) ve gerçek `%APPDATA%` /
  `%LOCALAPPDATA%` dosyalarına dokunmaz.

### Bu fazda yakalanan üç hata

Üçü de **imza doğru olduğu hâlde güncellemenin hiçbir kurulumda uygulanmaması**na
yol açıyordu ve hiçbiri birim testinde görünmüyordu — imzalama aracının çıktısı
gerçekten Core'a verilerek yakalandı:

1. `ExportPkcs8PrivateKeyPem` / `ImportFromPem` yalnızca .NET Core'da var. Betik
   Windows PowerShell 5.1'de (bu makinede kurulu tek sürüm) çöküyordu, yani
   imzalama hiç yapılamıyordu. Anahtar artık `ToXmlString`/`FromXmlString` ile
   tutuluyor; açık anahtarın SubjectPublicKeyInfo DER'i betikte elle kodlanıyor.
2. `Set-Content -Encoding utf8` (PS 5.1) **BOM** yazıyor; `System.Text.Json` metinden
   ayrıştırırken BOM'u kabul etmiyor ve zarf "geçersiz JSON" diye reddediliyordu.
   Araç artık BOM'suz yazıyor **ve** okuyucu BOM'a toleranslı (editörden geçen dosya
   da BOM kazanabilir). İki regresyon testi eklendi.
3. `Get-Content -Raw` süslenmiş bir dizge döndürüyor; `ConvertTo-Json` onu dizge
   yerine **nesne** olarak yazıyordu (`payload.value`, `payload.PSPath`, ...).
   Artık `File::ReadAllText` kullanılıyor ve araç **kendi çıktısını okuyup**
   alanların dizge olduğunu ve payload'ın imzalanan metinle birebir aynı olduğunu
   doğruluyor; aksi halde zarf üretilmiyor.

Ayrıca `--check-rule-updates` argümanı ilk hâlinde `index++` yapıp `readingPaths`
sıfırlamıyordu ve ardından gelen `--paths` yutuluyordu; CLI elle çalıştırılarak
görüldü ve düzeltildi.

### Yayın öncesi yapılması gerekenler (kod değil, işlem)

Bunlar bilinçli olarak kodda boş bırakıldı; doldurulmadan dağıtım yapılmamalı:

1. `RuleChannelKeys.PublicKeys` — gerçek yayın anahtarı eklenmeli. Boşken kanal
   çalışmaz (güvenli varsayılan), ama kural güncellemesi de dağıtılamaz.
2. Kod imzalama sertifikası — `publish.ps1` / `release.ps1` `-CertificateThumbprint`
   olmadan dağıtılabilir paket üretmez.
3. `packaging/winget/` içindeki `InstallerUrl` / yayıncı adresleri gerçek depo ve
   yayın adresleriyle değiştirilmeli; `release.ps1` URL ve SHA256'yı doldurur.
4. Winget manifestleri `microsoft/winget-pkgs` deposuna PR olarak gönderilmeli.
