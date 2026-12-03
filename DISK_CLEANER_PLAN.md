# DevDiskCleaner — Uygulama Planı

**Yığın:** C# / .NET 8 + WPF · **Kapsam:** geliştirici makinelerine dağıtılabilir · **Silme modeli:** dry-run → onay → doğrudan silme

---

## 0. Neden bu plan böyle

Bu plan 3 Aralık 2026'da gerçek bir makinede (C: 0 GB boş → 71,46 GB) yapılan temizliğin
notlarından çıktı. Aşağıdaki kuralların çoğu teorik değil: o oturumda bir şey ters gittiği
için yazıldı. Her birinin yanında nedeni duruyor.

**Uygulamanın tek cümlelik işi:** geliştirici makinesindeki *türetilmiş* veriyi (önbellek,
build artığı, eski SDK sürümü, dangling container imajı) bulup, kullanıcıya ne kadar yer
kazanacağını göstererek, onun onayıyla silmek. *Türetilmiş olmayan* hiçbir şeye dokunmamak.

---

## 1. Mimari

```
DevDiskCleaner.sln
├── DevDiskCleaner.Core/            → iş mantığı, UI'dan tamamen bağımsız, test edilebilir
│   ├── Scanning/
│   │   ├── IDiskUsageReader.cs     → mantıksal vs. gerçek (allocated) boyut
│   │   ├── Win32DiskUsageReader.cs → GetCompressedFileSizeW P/Invoke
│   │   └── DirectoryScanner.cs     → paralel, iptal edilebilir, hata toleranslı
│   ├── Rules/
│   │   ├── CleanupTarget.cs        → tek bir temizlik hedefinin modeli
│   │   ├── RiskLevel.cs            → Safe / Moderate / Sensitive
│   │   ├── IRuleProvider.cs
│   │   ├── BuiltInRules.cs         → gömülü varsayılan kurallar (JSON)
│   │   └── RuleLoader.cs           → kullanıcı kuralları (%APPDATA%) ile birleştirir
│   ├── Detectors/                  → "bu makinede bu araç var mı, hangi sürüm aktif?"
│   │   ├── IToolDetector.cs
│   │   ├── AndroidSdkDetector.cs   → NDK/system-image/AVD, HANGİSİ KULLANILIYOR
│   │   ├── DockerDetector.cs
│   │   ├── NodeToolchainDetector.cs→ npm/yarn/pnpm/bun
│   │   ├── PythonToolchainDetector.cs → uv/pip/poetry
│   │   ├── IdeDetector.cs          → VS Code/Cursor/JetBrains/Android Studio
│   │   └── GenericCacheDetector.cs → gradle/.m2/.nuget/.cargo/playwright
│   ├── Planning/
│   │   ├── CleanupPlan.cs          → onaya sunulan nesne
│   │   └── PlanBuilder.cs          → tarama + kural + tespit → plan
│   ├── Execution/
│   │   ├── ICleanupExecutor.cs
│   │   ├── FileSystemExecutor.cs   → dosya/klasör silme
│   │   ├── CommandExecutor.cs      → `docker builder prune` gibi araç komutları
│   │   ├── LockDetector.cs         → dosyayı kim kilitliyor (RestartManager)
│   │   └── ExecutionJournal.cs     → ne silindi, JSONL append-only
│   └── Safety/
│       ├── PathGuard.cs            → ★ kritik, aşağıda
│       └── PreflightChecks.cs      → süreç çalışıyor mu, yeterli yer var mı
├── DevDiskCleaner.App/             → WPF UI (MVVM)
│   ├── Views/ ViewModels/ Services/
│   ├── app.manifest                → requireAdministrator DEĞİL, aşağıya bak
│   └── Assets/
└── DevDiskCleaner.Tests/           → xUnit; Core'un tamamı, özellikle PathGuard
```

**Neden Core ayrı:** silme mantığını UI'dan ayırmak test edilebilirlik için şart. Disk
silen bir uygulamada `PathGuard`'ın %100 test kapsamı olmalı; UI'a bağlı kodu test edemezsin.

**WPF, WinUI 3 değil:** WinUI 3'ün yükseltilmiş (elevated) süreçte paketlenmemiş dağıtımı
hâlâ sorunlu. WPF + .NET 8 self-contained tek dosya, yönetici olarak sorunsuz çalışır.

---

## 2. Veri modeli

```csharp
public enum RiskLevel { Safe, Moderate, Sensitive }

public sealed record CleanupTarget
{
    public required string Id { get; init; }              // "uv.cache", "android.ndk.unused"
    public required string DisplayName { get; init; }
    public required string Category { get; init; }        // "Paket Önbelleği", "Android SDK"
    public required RiskLevel Risk { get; init; }

    /// Kullanıcıya gösterilecek: NEDEN silmek güvenli
    public required string SafetyRationale { get; init; }
    /// Silinirse ne kaybedilir / ne yavaşlar
    public required string Consequence { get; init; }

    public required CleanupMethod Method { get; init; }
    public bool RequiresExplicitConsent { get; init; }    // Sensitive → her zaman true
    public string[] BlockingProcesses { get; init; } = [];// "qemu-system-x86_64"
}

public abstract record CleanupMethod
{
    /// Klasörün İÇİNİ siler, klasörü bırakır (araçlar klasörün varlığına güvenir)
    public sealed record ClearDirectoryContents(string Path) : CleanupMethod;
    public sealed record DeleteDirectory(string Path) : CleanupMethod;
    public sealed record DeleteFiles(string[] Paths) : CleanupMethod;
    /// Aracın kendi temizleme komutu — her zaman elle silmeye tercih edilir
    public sealed record ToolCommand(string Exe, string Args, string? SuccessPattern) : CleanupMethod;
    /// Birden fazla sürümden kullanılanları KORU, gerisini sil
    public sealed record KeepVersions(string RootPath, Func<IReadOnlySet<string>> ResolveKeep) : CleanupMethod;
}

public sealed record ScannedTarget(
    CleanupTarget Target,
    long LogicalBytes,      // dosya boyutları toplamı
    long AllocatedBytes,    // ★ diskte GERÇEKTEN kaplanan yer
    int FileCount,
    DateTime? LastWriteUtc,
    ScanStatus Status);     // Ok / PartiallyDenied / NotFound / Locked
```

### ★ `AllocatedBytes` neden ayrı bir alan

Oturumun en büyük hatası buydu. İlk tarama `C:\Users` için **740 GB** dedi; gerçek
kullanım bunun çok altındaydı. Sebep: Play Games emülatörünün `userdata.img` dosyası
**512 GB mantıksal, ~1,8 GB fiziksel** bir *sparse* dosya.

`FileInfo.Length` mantıksal boyutu verir ve sparse/sıkıştırılmış dosyalarda yalan söyler.
Uygulama **her zaman** `GetCompressedFileSizeW` ile fiziksel boyutu okumalı ve kazanç
tahminini ona göre yapmalı:

```csharp
[DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
private static extern uint GetCompressedFileSizeW(string lpFileName, out uint high);

public static long GetAllocatedSize(string path)
{
    uint low = GetCompressedFileSizeW(path, out uint high);
    if (low == 0xFFFFFFFF)
    {
        int err = Marshal.GetLastWin32Error();
        if (err != 0) return 0;     // erişim yok / yol uzun → 0 say, çökme yok
    }
    return ((long)high << 32) | low;
}
```

UI her iki değeri de göstermeli; farklıysa açıkça belirtmeli:
`"512 GB (diskte 1,8 GB — sparse dosya)"`. Yoksa kullanıcıya 512 GB kazanç vaat eder,
1,8 GB teslim eder.

**Performans notu:** her dosya için P/Invoke pahalı. Sadece `FileInfo.Attributes`'ta
`SparseFile` veya `Compressed` bayrağı varsa çağır, yoksa `Length` kullan. Bu optimizasyon
olmadan tarama dakikalar sürer — oturumda bir tarama 10 dakikayı aştı ve OOM ile öldü.

---

## 3. ★ PathGuard — en kritik bileşen

Silme işlemi yapan bir uygulamada tek gerçek tehlike: yanlış yolu silmek. Her silme
çağrısı istisnasız buradan geçer.

```csharp
public static class PathGuard
{
    // Asla, hiçbir koşulda silinmez (kendisi veya tamamı)
    private static readonly string[] NeverDelete =
    [
        @"C:\", @"C:\Windows", @"C:\Program Files", @"C:\Program Files (x86)",
        @"C:\ProgramData", @"C:\Users",
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
        // ... Pictures, Videos, Music, OneDrive kökü
    ];

    public static void AssertDeletable(string path)
    {
        var full = Path.GetFullPath(path).TrimEnd('\\');

        if (string.IsNullOrWhiteSpace(full)) throw new UnsafePathException(path, "boş yol");
        if (full.Length < 12) throw new UnsafePathException(path, "yol kökе çok yakın");

        // 1. Kök veya korunan klasörün kendisi mi?
        if (NeverDelete.Any(p => string.Equals(full, p.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)))
            throw new UnsafePathException(path, "korunan sistem klasörü");

        // 2. Sürücü kökü mü? (C:\, D:\)
        if (full.Length <= 3 && full[1] == ':') throw new UnsafePathException(path, "sürücü kökü");

        // 3. Junction / symlink mi? → İZLEMEDEN reddet
        //    ★ AppData\Local altında Windows'un eski uyumluluk junction'ları var.
        //    "Application Data" → "AppData\Local" kendine döner; recursive silme
        //    bunları izlerse profili yok eder.
        var attrs = File.GetAttributes(full);
        if (attrs.HasFlag(FileAttributes.ReparsePoint))
            throw new UnsafePathException(path, "reparse point (junction/symlink)");

        // 4. Bir kuralın kapsamında mı? Serbest yol silmek yasak.
        if (!RuleScope.IsWithinAnyKnownTarget(full))
            throw new UnsafePathException(path, "hiçbir kuralın kapsamında değil");
    }
}
```

**Kurallar:**
- `AssertDeletable` çağırmayan hiçbir silme kodu merge edilmez. Code review maddesi.
- Testleri önce yaz: `C:\`, `C:\Windows`, `D:\`, `""`, `"   "`, `C:\Users\X`,
  junction yolu, `..` içeren yol, UNC yolu, 8.3 kısa ad (`PROGRA~1`) → hepsi fırlatmalı.
- `RuleScope` kontrolü şart: kullanıcı UI'da elle yol giremez, sadece tespit edilmiş
  hedeflerden seçer.

---

## 4. Tarama motoru

```csharp
public async Task<ScanResult> ScanAsync(
    IReadOnlyList<CleanupTarget> targets,
    IProgress<ScanProgress> progress,
    CancellationToken ct)
```

**Zorunlu davranışlar — her biri oturumda bir hatadan doğdu:**

| Kural | Neden |
|---|---|
| `EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = ReparsePoint }` | Erişim reddi tüm taramayı öldürmemeli; junction'lar izlenmemeli |
| Hedef başına paralel, hedef içinde sıralı | 8 hedefi paralel taramak hızlı; tek klasörde 100 bin dosyayı paralel taramak diski kilitler |
| Sonuçlar akış halinde (streaming), listede birikmeyen | Oturumda tüm dosya listesini bellekte tutan bir script **OutOfMemoryException** ile öldü |
| Her hedef kendi timeout'una sahip | Bir yavaş hedef (ağ sürücüsü, OneDrive) tüm taramayı askıda bırakmamalı |
| `ScanStatus.PartiallyDenied` ayrı durum | "0 GB" ile "ölçemedim" karıştırılırsa kullanıcı yanlış karar verir |
| Uzun yol desteği (`\\?\` öneki) | `node_modules` iç içe yapıları 260 karakteri aşar; aşan dosyalar sessizce atlanırsa boyut yanlış çıkar |

---

## 5. Detector'lar — "neyi koruyacağımı bilmek"

Bu, uygulamayı "klasör silen script"ten ayıran kısım. Oturumdaki en değerli kararlar
hedefleri bulmaktan değil, **hangisinin kullanımda olduğunu tespit etmekten** çıktı.

### AndroidSdkDetector

```
Girdi:  %LOCALAPPDATA%\Android\Sdk, %USERPROFILE%\.android
Çıktı:  kullanılan NDK sürümü, kullanılan system-image'lar, AVD'ler
```

**NDK:** Projeden türet, sürüm numarasına göre "en yenisi kalsın" deme.
- `android/build.gradle` → `ndkVersion` (sabit olabilir)
- `rootProject.ext.ndkVersion` ise → `node_modules/react-native/ReactAndroid/gradle.properties`
- RN sürümü → NDK eşleme tablosu (gömülü, güncellenebilir)
- *Oturumda:* RN 0.83 / Expo 55 → NDK **27.1.12297006**. En yeni kurulu sürüm 28.2'ydi;
  "en yeniyi tut" kuralı yanlış sürümü korur, build kırılır.
- Birden fazla proje varsa **hepsinin** gereksinimini topla, birleşimini koru.

**system-images:** Her AVD'nin `config.ini` → `image.sysdir.1` okunur.
```ini
image.sysdir.1 = system-images\android-36\google_apis\x86_64\
```
Hiçbir AVD'nin referans vermediği imaj silinebilir. *Oturumda:* `android-34` (4,16 GB)
hiçbir AVD'ye bağlı değildi; `android-36\google_apis` kullanımdaydı.
**Not:** `google_apis` ≠ `google_apis_playstore` — varyant adını tam eşleştir.

**AVD snapshot:** `snapshots\default_boot` silinebilir (cold boot olur, veri kalır).
Ama `userdata-qemu.img.qcow2` **asla** — kullanıcı verisi. Oturumda 3,59 GB'lık bu
dosyayı korudum, 2,01 GB snapshot'ı sildim.

### DockerDetector

Elle `.vhdx` silmek yasak — bozulma riski. Her zaman Docker'ın kendi komutları:

| Hedef | Komut | Risk |
|---|---|---|
| Build cache | `docker builder prune -af` | Safe |
| Dangling imaj | `docker image prune -f` | Safe |
| Durmuş konteyner | `docker container prune -f` | Safe — ★ volume'leri silmez |
| Etiketli eski imaj | `docker rmi <tag>` (seçilenler) | Moderate |
| **Volume** | `docker volume prune` | **Sensitive — varsayılan KAPALI** |

★ **Volume kuralı:** Oturumda 43 volume'den 36'sı "kullanılmıyor" görünüyordu ama
içlerinde `blackcave_postgres_data`, `cosmos-bot_postgres_data`, `vfs_db_data` vardı —
bunlar gerçek veritabanı verisi. Kullanıcı haklı olarak onaylamadı.

Uygulama volume'leri **asla** toplu silme olarak sunmaz. Tek tek listeler, her birinin
adını, boyutunu, son kullanım tarihini gösterir, her biri için ayrı onay ister. `prune`
komutu bu kategoride hiç kullanılmaz.

**Daemon kontrolü:** Docker kapalıyken `docker system df` **0 değer döndürür** ve bu
"temiz" gibi görünür. Oturumda tam bu oldu. Detector önce daemon'ı kontrol etmeli:
```csharp
// docker info --format "{{.ServerVersion}}" → boş ise daemon kapalı
if (string.IsNullOrWhiteSpace(serverVersion))
    return DockerState.DaemonStopped;   // UI: "Docker'ı açın" + yeniden tara butonu
```
Kapalıysa "0 GB" değil, "ölçülemedi" göster.

### PythonToolchainDetector (uv/pip)

`uv cache clean` elle silmeye tercih edilir. Ama:

★ **Kilit sorunu:** Oturumda `uv cache clean` "Cache is currently in-use" ile 300 saniye
bekledi ve timeout'a düştü. Sebep: çalışan bir `uvx` süreci (bir MCP sunucusu) cache'i
kilitliyordu.

Uygulama:
1. Kilidi tespit et (`.lock` dosyası + çalışan `uv`/`uvx` süreçleri)
2. Süreci **kim başlattı** bilgisini göster — `Win32_Process.CommandLine` + parent
   (oturumda bu, kilidin Serena MCP sunucusu olduğunu ortaya çıkardı; süreci körlemesine
   öldürmek kullanıcının aktif oturumunu bozacaktı)
3. Kullanıcıya üç seçenek: **zorla (`--force`)** / **süreci kapat ve devam** / **atla**
4. Asla sessizce süreç öldürme

### IdeDetector

VS Code / Cursor / Antigravity / JetBrains için:
- `CachedData`, `Cache`, `Code Cache`, `GPUCache`, `logs` → Safe
- `User\workspaceStorage` → Moderate (proje başına geçmiş; silinirse IDE yeniden indeksler)
- `User\globalStorage`, `User\settings.json`, `User\keybindings.json` → **asla**
- `extensions` → **asla otomatik.** Oturumda `.vscode\extensions` 3,36 GB'dı ama bunlar
  kurulu araç, önbellek değil. Ayrı bir "kullanılmayan eklentiler" ekranı gerekir.

### Tarayıcı önbellekleri

★ **Keskin ayrım gerekli.** Oturumda Edge'de 4,23 GB vardı:
- `Default\Cache`, `Code Cache`, `GPUCache` → 0,28 GB, Safe, silindi
- Geri kalan 3,3 GB: geçmiş, çerez, **kayıtlı şifreler**, oturum belirteçleri → **asla**

"Edge 4,23 GB, sil" demek kullanıcıyı tüm sitelerden çıkarır ve şifrelerini silebilir.
Kural dosyasında tarayıcı hedefleri **sadece** `Cache`/`Code Cache`/`GPUCache`/
`ShaderCache` alt yollarını işaret eder, profil kökünü asla.

---

## 6. Kural dosyası formatı

Kurallar koddan ayrı, JSON. Kod sabit kalır, kurallar güncellenir.

```json
{
  "schemaVersion": 1,
  "targets": [
    {
      "id": "uv.cache",
      "displayName": "uv paket önbelleği",
      "category": "Paket Önbelleği",
      "risk": "Safe",
      "detector": "PythonToolchain",
      "path": "%LOCALAPPDATA%\\uv\\cache",
      "method": { "type": "ToolCommand", "exe": "uv", "args": "cache clean" },
      "fallback": { "type": "ClearDirectoryContents" },
      "blockingProcesses": ["uv", "uvx"],
      "safetyRationale": "Sadece indirilmiş paket arşivleri ve git klonları. Hiçbir sanal ortam veya proje kodu burada tutulmaz.",
      "consequence": "Sonraki paket kurulumu yeniden indirir (bağlantı hızına göre 1-5 dk)."
    },
    {
      "id": "nvidia.dxcache",
      "displayName": "NVIDIA shader önbelleği",
      "category": "GPU Önbelleği",
      "risk": "Safe",
      "path": "%LOCALAPPDATA%\\NVIDIA\\DXCache",
      "method": { "type": "ClearDirectoryContents" },
      "safetyRationale": "GPU shader derleme sonuçları — %100 türetilmiş veri.",
      "consequence": "Oyun/uygulama ilk açılışta shader'ları yeniden derler, kısa takılma olur."
    },
    {
      "id": "docker.volumes",
      "displayName": "Kullanılmayan Docker volume'leri",
      "category": "Docker",
      "risk": "Sensitive",
      "detector": "Docker",
      "requiresExplicitConsent": true,
      "enabledByDefault": false,
      "itemizedConsent": true,
      "safetyRationale": "Hiçbir konteynere bağlı olmayan volume'ler.",
      "consequence": "GERİ ALINAMAZ. Volume'ler veritabanı verisi içerebilir — adlarını tek tek inceleyin."
    }
  ]
}
```

**Birleştirme sırası:** gömülü kurallar → `%APPDATA%\DevDiskCleaner\rules.json` →
`--rules <path>`. Kullanıcı kuralı `risk` seviyesini **düşürемez** (Sensitive'i Safe
yapamaz); sadece hedef ekleyebilir veya devre dışı bırakabilir.

---

## 7. UI akışı

```
┌─ 1. Hoş geldin ──────────────────────────────────────────┐
│ Sürücü seçimi (C: 347 GB kullanılan / 0 GB boş)         │
│ [Taramayı Başlat]                                        │
└──────────────────────────────────────────────────────────┘
                          ↓
┌─ 2. Tarama (iptal edilebilir) ───────────────────────────┐
│ ▓▓▓▓▓▓▓░░░░  Android SDK taranıyor... (12/31)           │
│ Şu ana kadar bulunan: 48,2 GB                            │
└──────────────────────────────────────────────────────────┘
                          ↓
┌─ 3. Sonuçlar — kategori ağacı ──────────────────────────┐
│ ☑ Paket Önbellekleri                    54,4 GB          │
│   ☑ uv paket önbelleği                  47,9 GB  [Safe]  │
│   ☑ Yarn Cache                           2,9 GB  [Safe]  │
│ ☑ Android SDK                           20,6 GB          │
│   ☑ Kullanılmayan NDK (8/9 sürüm)       14,4 GB  [Orta]  │
│     ⓘ Korunan: 27.1.12297006 (RN 0.83 gerektiriyor)      │
│   ☑ system-images android-34             4,2 GB  [Orta]  │
│ ☐ Docker                                19,1 GB          │
│   ☑ Build cache                         10,4 GB  [Safe]  │
│   ☐ Volume'ler (36)                      2,7 GB  [HASSAS]│
│     ⚠ Veritabanı verisi olabilir — tek tek inceleyin     │
│                                                           │
│ Seçilen: 68,9 GB          [Raporu Gör] [Temizliği Başlat]│
└──────────────────────────────────────────────────────────┘
                          ↓
┌─ 4. Dry-run raporu (zorunlu adım) ──────────────────────┐
│ 31 hedef · 68,9 GB · 412.883 dosya                       │
│                                                           │
│ Her satır: yol, boyut, risk, NEDEN GÜVENLİ, SONUÇ        │
│ [Panoya Kopyala] [Dosyaya Kaydet]                        │
│                                                           │
│ ⚠ Çalışan süreçler 2 hedefi engelliyor:                 │
│   • qemu-system-x86_64 → AVD snapshot                    │
│   • uvx (Serena MCP) → uv cache                          │
│   [Süreçleri Yönet]                                      │
│                                                           │
│ Yazarak onayla: [        ] ("SİL" yazın)                 │
│                            [Geri]  [Onayla ve Sil]       │
└──────────────────────────────────────────────────────────┘
                          ↓
┌─ 5. Yürütme ────────────────────────────────────────────┐
│ ▓▓▓▓▓▓▓▓▓░░  uv cache temizleniyor...                   │
│ Kazanılan: 54,2 GB · Boş alan: 54,2 GB                  │
│ [İptal]  (tamamlanan hedefler geri alınmaz)             │
└──────────────────────────────────────────────────────────┘
                          ↓
┌─ 6. Özet ───────────────────────────────────────────────┐
│ ✓ 68,4 GB kazanıldı · C: 0 GB → 68,4 GB boş             │
│ ⚠ 2 hedef atlandı (kilitli) — [Tekrar Dene]             │
│ 1 hedef kısmi (bazı dosyalar erişilemedi)                │
│ [Günlüğü Aç] [Raporu Kaydet] [Yeniden Tara]             │
└──────────────────────────────────────────────────────────┘
```

**Tasarım kuralları:**
- `SafetyRationale` ve `Consequence` **her hedefte zorunlu alan** ve UI'da görünür.
  Kullanıcı neyi neden sildiğini bilmeli — bugünkü oturumda bunu her hedef için
  açıkça yazmam işin en değerli kısmıydı.
- Risk renkleri: Safe = nötr, Moderate = sarı, Sensitive = kırmızı + uyarı ikonu
- Sensitive hedefler **varsayılan işaretsiz**, kategori "tümünü seç" onları atlar
- Yazarak onay (`"SİL"`) sadece Sensitive hedef seçiliyse istenir
- Boyutlar `AllocatedBytes`; mantıksal boyut farklıysa tooltip'te açıklanır

---

## 8. Yürütme güvenliği

### Kilit tespiti — süreç öldürmeden önce

```csharp
// Windows Restart Manager: dosyayı hangi süreçler tutuyor
public IReadOnlyList<LockingProcess> GetLockingProcesses(string[] paths)
// RmStartSession / RmRegisterResources / RmGetList
```

Her engelleyici süreç için göster: ad, PID, **tam komut satırı**, parent süreç.
Oturumda bu bilgi kritikti — `uvx` sürecinin komut satırı onun Serena MCP sunucusu
olduğunu ve parent'ının `claude.exe` olduğunu gösterdi. Körlemesine öldürmek kullanıcının
aktif çalışmasını bozacaktı.

Kullanıcı seçenekleri: **Atla** (varsayılan) / **Süreci kapat** / **Zorla devam**.
Uygulama kendi inisiyatifiyle süreç öldürmez.

### Yürütme sırası

1. **Preflight:** disk hâlâ aynı mı, hedefler hâlâ var mı, engelleyici süreç var mı
2. Hedefleri **risk sırasına göre** çalıştır: Safe → Moderate → Sensitive
   (ilk hedefler hızlı kazanç verir; kullanıcı iptal ederse en güvenli iş yapılmış olur)
3. Her hedef kendi try/catch'inde — biri patlarsa diğerleri devam eder
4. Her hedef sonrası gerçek boş alanı ölç ve göster
5. Journal'a yaz (append-only JSONL, her satır: zaman, hedef id, yol, bayt, sonuç)

### Araç komutu vs. elle silme

Araç kendi temizleme komutunu sunuyorsa **her zaman** o kullanılır
(`uv cache clean`, `docker builder prune`, `npm cache clean --force`, `go clean -cache`).
Sebep: araç kendi iç indeksini de günceller. Elle klasör silmek bazı araçlarda bozuk
durum bırakır. Komut başarısız olursa fallback olarak klasör içeriği silinir.

### Klasörün kendisini silme vs. içini boşaltma

Önbellek hedeflerinde **içini boşalt, klasörü bırak**. Bazı araçlar klasörün varlığına
güvenir ve yoksa hata verir. Oturumda tüm önbellek temizliklerinde bu yaklaşımı kullandım.

---

## 9. Yönetici yetkisi

**Manifest'te `requireAdministrator` KULLANMA.** Uygulama normal kullanıcı olarak başlar.

Sebep: hedeflerin %90'ı kullanıcı profilinde (`%LOCALAPPDATA%`, `%USERPROFILE%`) ve
yönetici gerektirmez. Her zaman yükseltilmiş çalışmak gereksiz risk.

Yönetici gerektiren hedefler ayrı: `C:\Windows\Temp`, `SoftwareDistribution\Download`,
DISM işlemleri, başka kullanıcıların profilleri. Bunlar için:
- UI'da kalkan ikonu + "yönetici gerekir" etiketi
- Kullanıcı seçerse: ayrı yükseltilmiş yardımcı süreç (`DevDiskCleaner.Elevated.exe`)
  başlatılır, sadece o hedefleri çalıştırır, biter
- Yardımcı süreç hedef listesini **adlandırılmış kanal** üzerinden alır, komut satırından
  değil (komut satırı enjeksiyonunu önler)

---

## 10. Test stratejisi

| Katman | Kapsam | Nasıl |
|---|---|---|
| `PathGuard` | **%100, pazarlık yok** | Tüm kötü yol vakaları; her biri fırlatmalı |
| `Win32DiskUsageReader` | sparse/sıkıştırılmış/normal | `fsutil sparse` ile test dosyası üret, boyutları doğrula |
| `DirectoryScanner` | izin reddi, junction, uzun yol, iptal | Geçici ağaç kur; junction için `mklink /J` |
| Detector'lar | sürüm çözümleme | Sahte SDK/gradle/config.ini ağaçları, fixture olarak |
| `FileSystemExecutor` | kilitli dosya, kısmi başarı | Dosyayı açık tut, davranışı doğrula |
| `RuleLoader` | birleştirme, risk düşürme engeli | Bozuk/kötü niyetli JSON'lar |
| Entegrasyon | tam akış | **Geçici ağaçta**, gerçek sistem yollarında asla |

★ Hiçbir test gerçek sistem yolunu silmez. CI'da `PathGuard`'ın allow-list'i test
klasörüyle sınırlandırılır.

---

## 11. Yol haritası

### Faz 1 — İskelet (temel güvenlik)
- Çözüm yapısı, Core/App/Tests
- `PathGuard` + tam test takımı ← **ilk yazılan kod**
- `Win32DiskUsageReader` (sparse farkındalığı)
- `DirectoryScanner` (streaming, iptal, hata toleransı)
- Çıktı: konsol dry-run, UI yok

### Faz 2 — Kurallar ve tarama
- Kural şeması + gömülü varsayılanlar (Safe hedefler: Temp, paket önbellekleri, GPU cache)
- `PlanBuilder`, `ScannedTarget`
- WPF kabuk: sürücü seçimi → tarama → sonuç ağacı (salt okunur)
- Çıktı: tarayan ve raporlayan, **hiçbir şey silmeyen** uygulama

### Faz 3 — Yürütme
- `FileSystemExecutor` + `CommandExecutor`
- `LockDetector` (RestartManager) + süreç yönetim diyaloğu
- Dry-run raporu + onay ekranı
- `ExecutionJournal`
- Çıktı: Safe hedefleri silebilen çalışan uygulama

### Faz 4 — Detector'lar
- AndroidSdkDetector (NDK sürüm çözümleme, AVD/system-image eşleme)
- DockerDetector (daemon durumu, kategoriler, volume itemization)
- Node/Python toolchain, IDE, tarayıcı (dar yollar)
- Çıktı: Moderate hedefler + akıllı koruma

### Faz 5 — Yükseltme ve cila
- Yükseltilmiş yardımcı süreç (named pipe)
- Yönetici hedefleri (Windows Temp, DISM — opsiyonel, geri alınamaz uyarısıyla)
- Rapor dışa aktarma, ayarlar, kural düzenleyici
- Self-contained tek dosya yayın, kod imzalama

### Faz 6 — Dağıtım
- Winget manifest veya imzalı MSI
- Kural güncelleme kanalı (imzalı JSON, uygulama güncellemesi gerektirmez)

---

## 12. Kapsam dışı (bilinçli)

| Dışarıda | Neden |
|---|---|
| Zamanlanmış otomatik temizlik | Gözetimsiz silme bu uygulamanın güvenlik modeliyle çelişir |
| Kayıt defteri "temizleme" | Ölçülebilir faydası yok, kırma riski yüksek |
| WinSxS / DISM `/ResetBase` varsayılan | Geri alınamaz, güncellemeler kaldırılamaz hale gelir — sadece açık onayla, Faz 5 |
| Docker volume toplu silme | Veri kaybı riski; sadece tek tek onayla |
| `node_modules` toplu silme | Proje bağımlılığı, türetilmiş sayılsa da kullanıcı projesine müdahale |
| Tarayıcı profili (önbellek hariç) | Şifre/çerez/geçmiş kaybı |
| IDE eklentileri | Kurulu araç, önbellek değil — ayrı özellik olabilir |
| Sparse dosyaları "sıkıştırma" | Zaten sıkışık; boyut raporlamasını düzeltmek yeterli |

---

## 13. Kabul kriterleri

Sürüm 1.0 için:

1. `PathGuard` testleri %100 geçer; `C:\`, `C:\Windows`, sürücü kökü, junction, boş yol
   vakalarının **hepsi** reddedilir
2. Sparse dosya içeren bir hedefte raporlanan boyut fiziksel boyuta eşittir (±%1)
3. Dry-run raporundaki hedef sayısı/boyutu, yürütme sonucuyla tutarlıdır
4. Erişim reddi veya kilitli dosya taramayı veya yürütmeyi **durdurmaz**
5. Docker kapalıyken "0 GB" değil "ölçülemedi" gösterilir
6. NDK koruma mantığı, projenin gerçek gereksinimini (RN sürümünden türetilmiş) korur;
   "en yeni sürüm" heuristiği kullanılmaz
7. Sensitive hedefler varsayılan işaretsizdir ve "tümünü seç" onları atlar
8. Her hedefin `SafetyRationale` ve `Consequence` metni vardır ve UI'da görünür
9. Yürütme sonrası journal, silinen her hedefi yol ve bayt bazında içerir
10. Uygulama normal kullanıcı olarak başlar; yönetici sadece gerektiğinde istenir
