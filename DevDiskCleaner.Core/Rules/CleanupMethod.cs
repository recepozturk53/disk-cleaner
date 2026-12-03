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
