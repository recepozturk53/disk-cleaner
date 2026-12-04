using System.Text.RegularExpressions;

namespace DevDiskCleaner.Core.Detectors;

/// <summary>
/// Yerel projelerden Android NDK gereksinimini okur (plan §5).
/// </summary>
/// <remarks>
/// <para>
/// Plan §5'in sırası burada uygulanır:
/// </para>
/// <list type="number">
/// <item><c>android/build.gradle</c> → <c>ndkVersion</c> sabit yazılmışsa o kullanılır.</item>
/// <item>Değer <c>rootProject.ext.ndkVersion</c> gibi bir ifadeyse
/// <c>node_modules/react-native/ReactAndroid/gradle.properties</c> okunur.</item>
/// <item>O da yoksa <c>node_modules/react-native/package.json</c> sürümünden
/// <see cref="ReactNativeNdkMap"/> ile türetilir.</item>
/// </list>
/// <para>
/// ★ Birden fazla proje varsa <b>hepsinin</b> gereksinimi toplanır ve birleşimi
/// korunur: iki projeden birinin NDK'sını silmek o projenin build'ini kırar.
/// </para>
/// <para>
/// Hiçbir projeden sürüm türetilemezse sonuç <b>boş</b> döner. Boş küme "hepsi
/// silinebilir" anlamına gelmez; çağıran bunu kararsızlık sayar.
/// </para>
/// </remarks>
public sealed class AndroidProjectScanner
{
    /// <summary>Proje aranırken inilecek en fazla klasör derinliği.</summary>
    public const int DefaultMaxDepth = 4;

    private static readonly Regex LiteralNdkVersion = new(
        """ndkVersion\s*[=\s]\s*["']([0-9]+(?:\.[0-9]+)*)["']""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex PropertyNdkVersion = new(
        """^\s*ndkVersion\s*=\s*([0-9]+(?:\.[0-9]+)*)\s*$""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Multiline);

    private static readonly Regex PackageVersion = new(
        """""
        "version"\s*:\s*"([^"]+)"
        """"",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// Verilen köklerin altındaki projeleri tarar ve gereken NDK sürümlerinin
    /// birleşimini döndürür.
    /// </summary>
    /// <param name="projectRoots">Proje klasörlerinin arandığı kökler.</param>
    /// <param name="maxDepth">İnilecek en fazla derinlik.</param>
    /// <param name="ct">İptal belirteci.</param>
    /// <returns>
    /// Gereken NDK sürümleri ve her birinin hangi projeden/nasıl türetildiği.
    /// Hiçbir şey bulunamazsa boş.
    /// </returns>
    public IReadOnlyList<NdkRequirement> FindRequirements(
        IEnumerable<string> projectRoots,
        int maxDepth = DefaultMaxDepth,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(projectRoots);

        var found = new Dictionary<string, NdkRequirement>(StringComparer.OrdinalIgnoreCase);

        foreach (var root in projectRoots)
        {
            ct.ThrowIfCancellationRequested();

            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            {
                continue;
            }

            foreach (var projectDirectory in EnumerateProjects(root, maxDepth, ct))
            {
                if (Inspect(projectDirectory, ct) is not { } requirement)
                {
                    continue;
                }

                // İlk bulunan kaynak korunur: aynı sürümü iki proje gerektiriyorsa
                // kullanıcıya biri gösterilir, küme yine aynı.
                found.TryAdd(requirement.NdkVersion, requirement);
            }
        }

        return [.. found.Values.OrderBy(item => item.NdkVersion, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// Tek bir proje klasörünü inceler; NDK gereksinimi çıkarılamazsa <c>null</c>.
    /// </summary>
    /// <param name="projectDirectory">Projenin kökü (içinde <c>android</c> klasörü olan).</param>
    /// <param name="ct">İptal belirteci.</param>
    public NdkRequirement? Inspect(string projectDirectory, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectDirectory);
        ct.ThrowIfCancellationRequested();

        var projectName = Path.GetFileName(projectDirectory.TrimEnd(
            Path.DirectorySeparatorChar,
            Path.AltDirectorySeparatorChar));

        // 1) android/build.gradle içinde sabit yazılmış sürüm.
        foreach (var gradleFile in GradleCandidates(projectDirectory))
        {
            if (ReadText(gradleFile) is not { } gradle)
            {
                continue;
            }

            if (LiteralNdkVersion.Match(gradle) is { Success: true } literal)
            {
                return new NdkRequirement(
                    literal.Groups[1].Value,
                    projectName,
                    $"{projectName}: android/build.gradle içinde ndkVersion sabit yazılmış");
            }
        }

        // 2) ReactAndroid/gradle.properties — ndkVersion bir ifadeyse gerçek değer burada.
        var reactAndroidProperties = Path.Combine(
            projectDirectory,
            "node_modules",
            "react-native",
            "ReactAndroid",
            "gradle.properties");

        if (ReadText(reactAndroidProperties) is { } properties
            && PropertyNdkVersion.Match(properties) is { Success: true } property)
        {
            return new NdkRequirement(
                property.Groups[1].Value,
                projectName,
                $"{projectName}: react-native/ReactAndroid/gradle.properties");
        }

        // 3) React Native sürümünden gömülü tabloyla türet.
        var reactNativePackage = Path.Combine(
            projectDirectory,
            "node_modules",
            "react-native",
            "package.json");

        if (ReadText(reactNativePackage) is { } packageJson
            && PackageVersion.Match(packageJson) is { Success: true } version
            && ReactNativeNdkMap.ResolveNdkVersion(version.Groups[1].Value) is { } mapped)
        {
            return new NdkRequirement(
                mapped,
                projectName,
                $"{projectName}: React Native {version.Groups[1].Value} → NDK {mapped} (gömülü eşleme)");
        }

        return null;
    }

    private static IEnumerable<string> GradleCandidates(string projectDirectory)
    {
        yield return Path.Combine(projectDirectory, "android", "build.gradle");
        yield return Path.Combine(projectDirectory, "android", "build.gradle.kts");
        yield return Path.Combine(projectDirectory, "android", "app", "build.gradle");
        yield return Path.Combine(projectDirectory, "android", "app", "build.gradle.kts");
    }

    private static IEnumerable<string> EnumerateProjects(string root, int maxDepth, CancellationToken ct)
    {
        var queue = new Queue<(string Path, int Depth)>();
        queue.Enqueue((root, 0));

        while (queue.Count > 0)
        {
            ct.ThrowIfCancellationRequested();

            var (current, depth) = queue.Dequeue();

            if (Directory.Exists(Path.Combine(current, "android")))
            {
                yield return current;

                // Projenin içine inilmez: node_modules altında binlerce klasör var,
                // tarama dakikalara çıkar (plan §2 performans notu).
                continue;
            }

            if (depth >= maxDepth)
            {
                continue;
            }

            foreach (var child in SafeEnumerateDirectories(current))
            {
                queue.Enqueue((child, depth + 1));
            }
        }
    }

    private static IEnumerable<string> SafeEnumerateDirectories(string path)
    {
        try
        {
            return Directory.EnumerateDirectories(path, "*", new EnumerationOptions
            {
                IgnoreInaccessible = true,
                RecurseSubdirectories = false,
                // Junction izlenmez (plan §3): bağlantının ucundaki ağaç bu kökün
                // parçası sayılmaz.
                AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System
            });
        }
        catch (Exception exception) when (exception is IOException
                                              or UnauthorizedAccessException)
        {
            // Erişim reddi taramayı durdurmaz (plan §4).
            return [];
        }
    }

    private static string? ReadText(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }
        catch (Exception exception) when (exception is IOException
                                              or UnauthorizedAccessException)
        {
            return null;
        }
    }
}

/// <summary>Tek bir projenin NDK gereksinimi.</summary>
/// <param name="NdkVersion">Korunması gereken NDK klasör adı (<c>"27.1.12297006"</c>).</param>
/// <param name="ProjectName">Gereksinimi doğuran proje.</param>
/// <param name="Source">
/// Sürümün nereden türetildiği. Kullanıcı bunu görmeli: "neden bu sürüm korunuyor"
/// sorusunun cevabı.
/// </param>
public sealed record NdkRequirement(string NdkVersion, string ProjectName, string Source);
