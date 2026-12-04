namespace DevDiskCleaner.Core.Rules;

/// <summary>
/// Bir hedefin nasıl temizleneceği (plan §2). Yürütme Faz 3'te gelir; bu tipler
/// yalnızca modeli ve tarama kapsamını tanımlar.
/// </summary>
/// <remarks>
/// Plan §8: aracın kendi temizleme komutu (<see cref="ToolCommand"/>) her zaman elle
/// silmeye tercih edilir — araç kendi iç indeksini de günceller. Önbellek hedeflerinde
/// klasörün kendisi değil <b>içi</b> boşaltılır (<see cref="ClearDirectoryContents"/>):
/// bazı araçlar klasörün varlığına güvenir.
/// </remarks>
public abstract record CleanupMethod
{
    private CleanupMethod()
    {
    }

    /// <summary>
    /// Taramanın ve (Faz 3'te) silmenin dokunacağı kökler. <c>IRuleScope</c>
    /// bu yollardan kurulur: kapsamda olmayan hiçbir yol silinemez.
    /// </summary>
    public abstract IReadOnlyList<string> AffectedPaths { get; }

    /// <summary>
    /// Klasörün <b>içini</b> siler, klasörü bırakır. Önbellekler için varsayılan yöntem.
    /// </summary>
    /// <param name="Path">Boşaltılacak klasör.</param>
    public sealed record ClearDirectoryContents(string Path) : CleanupMethod
    {
        /// <inheritdoc />
        public override IReadOnlyList<string> AffectedPaths => [Path];
    }

    /// <summary>Klasörü içeriğiyle birlikte siler.</summary>
    /// <param name="Path">Silinecek klasör.</param>
    public sealed record DeleteDirectory(string Path) : CleanupMethod
    {
        /// <inheritdoc />
        public override IReadOnlyList<string> AffectedPaths => [Path];
    }

    /// <summary>Tek tek dosyaları siler.</summary>
    /// <param name="Paths">Silinecek dosyalar.</param>
    public sealed record DeleteFiles(IReadOnlyList<string> Paths) : CleanupMethod
    {
        /// <inheritdoc />
        public override IReadOnlyList<string> AffectedPaths => Paths;
    }

    /// <summary>
    /// Aracın kendi temizleme komutu (<c>uv cache clean</c>, <c>docker builder prune -af</c>).
    /// Komut başarısız olursa <paramref name="Fallback"/> kullanılır.
    /// </summary>
    /// <param name="Exe">Çalıştırılacak program.</param>
    /// <param name="Arguments">Komut satırı argümanları.</param>
    /// <param name="MeasuredPath">
    /// Kazancın ölçüleceği klasör. Komut neyi sildiğini bayt olarak söylemediği için
    /// boyut bu yoldan taranır; yol yoksa <c>null</c>.
    /// </param>
    /// <param name="Fallback">
    /// Komut başarısız olursa uygulanacak yöntem; yoksa <c>null</c> (hedef atlanır).
    /// </param>
    public sealed record ToolCommand(
        string Exe,
        string Arguments,
        string? MeasuredPath,
        CleanupMethod? Fallback) : CleanupMethod
    {
        /// <inheritdoc />
        public override IReadOnlyList<string> AffectedPaths =>
            MeasuredPath is null ? [] : [MeasuredPath];
    }

    /// <summary>
    /// Kökün <b>altındaki</b> öğelerden yalnızca tek tek onaylananlar silinir; kök
    /// hiçbir koşulda silinmez.
    /// </summary>
    /// <param name="RootPath">
    /// Öğeleri içeren kök. Tarama ve kural kapsamı bu yoldan kurulur, ama silme
    /// yalnızca detector'ın bulduğu ve kullanıcının onayladığı alt yollara uygulanır.
    /// </param>
    /// <remarks>
    /// ★ Bu tip, <see cref="DeleteDirectory"/> yerine var olmak için var. Kök
    /// <c>%USERPROFILE%\.android\avd</c> gibi kullanıcı verisi içeren bir klasör
    /// olabilir (emülatör diskleri, <c>userdata-qemu.img.qcow2</c>). Kökü silebilen
    /// bir yöntemle tek tek onay mantığındaki tek bir hata, kullanıcının emülatör
    /// verisini silerdi; bu tip o hatayı mümkün kılmaz.
    /// </remarks>
    public sealed record ItemPaths(string RootPath) : CleanupMethod
    {
        /// <inheritdoc />
        public override IReadOnlyList<string> AffectedPaths => [RootPath];
    }

    /// <summary>
    /// Tek tek onaylanan her öğe için aracın kendi komutu ayrı ayrı çalıştırılır
    /// (<c>docker volume rm &lt;ad&gt;</c>).
    /// </summary>
    /// <param name="Exe">Çalıştırılacak program.</param>
    /// <param name="Arguments">
    /// Öğe kimliğinin yerine <see cref="ItemPlaceholder"/> yazılmış argümanlar
    /// (<c>"volume rm {item}"</c>). Komut satırı birleştirilmez; argümanlar ayrı ayrı
    /// geçirilir, bu yüzden öğe adı kabukta yorumlanmaz.
    /// </param>
    /// <remarks>
    /// ★ Plan §5: bu yöntem <b>toplu</b> komut çalıştırmaz. <c>docker volume prune</c>
    /// hiç kullanılmaz; onaylanmayan öğeye hiç dokunulmaz. Hiçbir yol taşımadığı için
    /// (<see cref="AffectedPaths"/> boş) dosya sistemi üzerinden silme de yapılamaz:
    /// bu hedefi silmenin tek yolu onaylanan öğe başına komuttur.
    /// </remarks>
    public sealed record ItemCommand(string Exe, string Arguments) : CleanupMethod
    {
        /// <summary>Argümanlarda öğe kimliğinin yerini tutan metin.</summary>
        public const string ItemPlaceholder = "{item}";

        /// <inheritdoc />
        public override IReadOnlyList<string> AffectedPaths => [];

        /// <summary>
        /// Verilen öğe için komut argümanlarını üretir.
        /// </summary>
        /// <param name="itemId">Onaylanan öğenin kimliği (volume adı).</param>
        public string BuildArguments(string itemId)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(itemId);

            return Arguments.Replace(ItemPlaceholder, itemId, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Kök altındaki sürümlerden kullanımda olanları KORUR, gerisini siler.
    /// Korunacak sürümler Faz 4'teki detector'lardan gelir.
    /// </summary>
    /// <param name="RootPath">Sürümlerin bulunduğu kök (ör. <c>...\Android\Sdk\ndk</c>).</param>
    /// <remarks>
    /// Plan §5: "en yeni sürümü tut" heuristiği kullanılmaz — oturumda RN 0.83
    /// NDK 27.1 gerektiriyordu, en yeni kurulu sürüm 28.2'ydi; yanlış sürümü korumak
    /// build'i kırar. Korunacak küme projenin gerçek gereksiniminden türetilir.
    /// </remarks>
    public sealed record KeepVersions(string RootPath) : CleanupMethod
    {
        /// <inheritdoc />
        public override IReadOnlyList<string> AffectedPaths => [RootPath];
    }
}
