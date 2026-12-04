using System.Diagnostics;

namespace DevDiskCleaner.Core.Execution;

/// <summary>
/// Aracın kendi temizleme komutunu çalıştırır (plan §8): <c>uv cache clean</c>,
/// <c>docker builder prune -af</c>, <c>npm cache clean --force</c>.
/// </summary>
/// <remarks>
/// ★ Araç komutu <b>her zaman</b> elle silmeye tercih edilir: araç kendi iç indeksini
/// de günceller, elle klasör silmek bazı araçlarda bozuk durum bırakır. Komut
/// başarısız olursa çağıran fallback'e düşer ve kullanıcıya bunu bildirir.
/// <para>
/// Komut satırı <b>birleştirilerek kurulmaz</b>: <see cref="ProcessStartInfo.ArgumentList"/>
/// kullanılır, böylece kural dosyasından gelen argüman kabuk üzerinden yorumlanmaz.
/// </para>
/// </remarks>
public sealed class CommandExecutor : ICommandRunner
{
    /// <summary>Bir temizleme komutuna ayrılan varsayılan süre.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Komutu çalıştırır ve sonucu döndürür. Komut bulunamaz, hata verir veya süreyi
    /// aşarsa <see cref="CommandResult.Succeeded"/> <c>false</c> olur; istisna fırlamaz.
    /// </summary>
    /// <param name="exe">Çalıştırılacak program.</param>
    /// <param name="arguments">
    /// Boşlukla ayrılmış argümanlar. Kabuk kullanılmadığı için joker karakter ve
    /// yönlendirme çalışmaz; kural dosyası bunlara güvenmez.
    /// </param>
    /// <param name="timeout">Süre sınırı; verilmezse <see cref="DefaultTimeout"/>.</param>
    /// <param name="ct">İptal belirteci. İptalde süreç öldürülür.</param>
    public async Task<CommandResult> RunAsync(
        string exe,
        string arguments,
        TimeSpan? timeout = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(exe);
        ArgumentNullException.ThrowIfNull(arguments);

        var startInfo = new ProcessStartInfo(exe)
        {
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };

        foreach (var argument in SplitArguments(arguments))
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = startInfo };

        try
        {
            if (!process.Start())
            {
                return new CommandResult(false, -1, $"'{exe}' başlatılamadı.");
            }
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception
                                              or InvalidOperationException
                                              or System.IO.FileNotFoundException)
        {
            // Araç kurulu değil: hedef fallback'e düşer, yürütme durmaz.
            return new CommandResult(false, -1, $"'{exe}' çalıştırılamadı: {exception.Message}");
        }

        using var timeoutSource = new CancellationTokenSource(timeout ?? DefaultTimeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutSource.Token);

        var outputTask = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var errorTask = process.StandardError.ReadToEndAsync(CancellationToken.None);

        try
        {
            await process.WaitForExitAsync(linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            Kill(process);

            return ct.IsCancellationRequested
                ? new CommandResult(false, -1, "komut iptal edildi")
                : new CommandResult(false, -1, "komut zaman aşımına uğradı");
        }

        var output = (await outputTask.ConfigureAwait(false)).Trim();
        var error = (await errorTask.ConfigureAwait(false)).Trim();
        var exitCode = process.ExitCode;

        var message = string.Join(
            " · ",
            new[] { output, error }.Where(part => part.Length > 0).Select(Shorten));

        return new CommandResult(
            exitCode == 0,
            exitCode,
            message.Length == 0 ? null : message,
            output);
    }

    private static void Kill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                // Bu, kullanıcının sürecini öldürmek değil: kendi başlattığımız
                // temizleme komutunu sonlandırmak (plan §8'deki yasak kullanıcının
                // çalışan süreçleri için).
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException
                                              or NotSupportedException
                                              or System.ComponentModel.Win32Exception)
        {
        }
    }

    private static string Shorten(string text)
    {
        const int limit = 300;
        var single = text.ReplaceLineEndings(" ");

        return single.Length <= limit ? single : single[..limit] + "…";
    }

    /// <summary>
    /// Argüman dizesini çift tırnağa saygı duyarak parçalar. Kabuk çağrılmadığı için
    /// ayırma burada yapılmak zorunda; joker karakter ve yönlendirme çalışmaz.
    /// </summary>
    /// <param name="arguments">Boşlukla ayrılmış, tırnaklanabilir argüman dizesi.</param>
    public static IReadOnlyList<string> SplitArguments(string arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        var result = new List<string>();
        var current = new System.Text.StringBuilder();
        var inQuotes = false;

        foreach (var character in arguments)
        {
            switch (character)
            {
                case '"':
                    inQuotes = !inQuotes;
                    break;

                case ' ' or '\t' when !inQuotes:
                    if (current.Length > 0)
                    {
                        result.Add(current.ToString());
                        current.Clear();
                    }

                    break;

                default:
                    current.Append(character);
                    break;
            }
        }

        if (current.Length > 0)
        {
            result.Add(current.ToString());
        }

        return result;
    }
}

/// <summary>Araç komutunun sonucu.</summary>
/// <param name="Succeeded">Çıkış kodu 0 mı?</param>
/// <param name="ExitCode">Çıkış kodu; süreç başlatılamadıysa -1.</param>
/// <param name="Message">
/// Kullanıcıya gösterilecek çıktı/hata özeti; yoksa <c>null</c>. Tek satıra indirilmiş
/// ve kısaltılmıştır — <b>ayrıştırmak için kullanılmaz</b>, bunun için
/// <paramref name="StandardOutput"/> vardır.
/// </param>
/// <param name="StandardOutput">
/// Standart çıktının tamamı, satırları korunarak. Detector'lar (plan §5) araç
/// durumunu bu alandan okur: <see cref="Message"/> kısaltıldığı ve hata akışıyla
/// birleştirildiği için ayrıştırmaya uygun değil.
/// </param>
public sealed record CommandResult(
    bool Succeeded,
    int ExitCode,
    string? Message,
    string StandardOutput = "");
