using DevDiskCleaner.Tests.Infrastructure;

namespace DevDiskCleaner.Tests.Detectors;

/// <summary>
/// Sahte Android SDK / proje / AVD ağacı kurar (plan §10: detector'lar fixture
/// ağacında test edilir, makinenin gerçek SDK'sına dokunulmaz).
/// </summary>
internal sealed class AndroidFixture
{
    private readonly TempDirectoryFixture _temp;

    internal AndroidFixture(TempDirectoryFixture temp)
    {
        _temp = temp;
    }

    /// <summary>Kurulu NDK sürüm klasörleri oluşturur ve ndk kökünü döndürür.</summary>
    internal string CreateNdkVersions(params string[] versions)
    {
        var root = _temp.CreateDirectory("sdk", "ndk");

        foreach (var version in versions)
        {
            // Her sürüme bir dosya konur: silinip silinmediği dosya düzeyinde
            // doğrulanabilsin.
            _temp.CreateFile(Path.Combine("sdk", "ndk", version, "source.properties"), 64);
        }

        return root;
    }

    /// <summary>
    /// <c>android/build.gradle</c> içinde sabit <c>ndkVersion</c> taşıyan proje kurar.
    /// </summary>
    internal string CreateProjectWithLiteralNdk(string projectName, string ndkVersion)
    {
        var project = _temp.CreateDirectory("projects", projectName);
        _temp.CreateDirectory("projects", projectName, "android");

        File.WriteAllText(
            Path.Combine(project, "android", "build.gradle"),
            $$"""
            android {
                compileSdkVersion 35
                ndkVersion "{{ndkVersion}}"
            }
            """);

        return project;
    }

    /// <summary>
    /// <c>ndkVersion</c> yerine bir ifade kullanan ve gerçek sürümü
    /// <c>ReactAndroid/gradle.properties</c>'te taşıyan proje kurar.
    /// </summary>
    internal string CreateProjectWithReactAndroidProperties(string projectName, string ndkVersion)
    {
        var project = _temp.CreateDirectory("projects", projectName);
        _temp.CreateDirectory("projects", projectName, "android");

        File.WriteAllText(
            Path.Combine(project, "android", "build.gradle"),
            """
            android {
                ndkVersion rootProject.ext.ndkVersion
            }
            """);

        var reactAndroid = _temp.CreateDirectory(
            "projects",
            projectName,
            "node_modules",
            "react-native",
            "ReactAndroid");

        File.WriteAllText(
            Path.Combine(reactAndroid, "gradle.properties"),
            $"""
            react.internal.publishingGroup=com.facebook.react
            ndkVersion={ndkVersion}
            """);

        return project;
    }

    /// <summary>
    /// Yalnızca React Native sürümü bilinen proje kurar; NDK sürümü gömülü
    /// eşlemeden türetilmek zorunda kalır.
    /// </summary>
    internal string CreateProjectWithReactNativeVersion(string projectName, string reactNativeVersion)
    {
        var project = _temp.CreateDirectory("projects", projectName);
        _temp.CreateDirectory("projects", projectName, "android");

        File.WriteAllText(
            Path.Combine(project, "android", "build.gradle"),
            """
            android {
                ndkVersion rootProject.ext.ndkVersion
            }
            """);

        var reactNative = _temp.CreateDirectory(
            "projects",
            projectName,
            "node_modules",
            "react-native");

        File.WriteAllText(
            Path.Combine(reactNative, "package.json"),
            $$"""
            {
              "name": "react-native",
              "version": "{{reactNativeVersion}}"
            }
            """);

        return project;
    }

    /// <summary>Kurulu system-image klasörleri oluşturur ve kökü döndürür.</summary>
    /// <param name="images">
    /// <c>android-36/google_apis/x86_64</c> biçiminde göreli imaj yolları.
    /// </param>
    internal string CreateSystemImages(params string[] images)
    {
        var root = _temp.CreateDirectory("sdk", "system-images");

        foreach (var image in images)
        {
            var parts = image.Split('/', StringSplitOptions.RemoveEmptyEntries);

            _temp.CreateFile(
                Path.Combine([.. new[] { "sdk", "system-images" }.Concat(parts).Append("system.img")]),
                128);
        }

        return root;
    }

    /// <summary>
    /// AVD kurar: <c>&lt;ad&gt;.ini</c> + <c>&lt;ad&gt;.avd/config.ini</c>.
    /// </summary>
    /// <param name="name">AVD adı.</param>
    /// <param name="systemImage">
    /// <c>config.ini</c>'ye yazılacak <c>image.sysdir.1</c> değeri; <c>null</c> ise
    /// config.ini hiç yazılmaz (okunamayan config senaryosu).
    /// </param>
    internal string CreateAvd(string name, string? systemImage)
    {
        var avdRoot = _temp.CreateDirectory("avd");
        var directory = _temp.CreateDirectory("avd", name + ".avd");

        File.WriteAllText(
            Path.Combine(avdRoot, name + ".ini"),
            $"""
            avd.ini.encoding=UTF-8
            path={directory}
            target=android-36
            """);

        if (systemImage is not null)
        {
            File.WriteAllText(
                Path.Combine(directory, "config.ini"),
                $"""
                avd.ini.displayname={name}
                image.sysdir.1 = system-images\{systemImage.Replace('/', '\\')}\
                hw.ramSize=2048
                """);
        }

        return directory;
    }

    /// <summary>AVD klasörünün kökü (detector'a verilecek yol).</summary>
    internal string AvdRoot => _temp.Combine("avd");

    /// <summary>Proje aramasının yapılacağı kök.</summary>
    internal string ProjectsRoot => _temp.Combine("projects");

    /// <summary>
    /// AVD'ye snapshot ve korunması gereken kullanıcı verisi dosyası ekler.
    /// </summary>
    internal (string Snapshot, string UserData) AddSnapshotAndUserData(string avdName, string snapshotName)
    {
        var snapshot = _temp.CreateDirectory("avd", avdName + ".avd", "snapshots", snapshotName);
        _temp.CreateFile(
            Path.Combine("avd", avdName + ".avd", "snapshots", snapshotName, "ram.bin"),
            256);

        var userData = _temp.CreateFile(
            Path.Combine("avd", avdName + ".avd", "userdata-qemu.img.qcow2"),
            512);

        return (snapshot, userData);
    }
}
