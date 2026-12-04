namespace DevDiskCleaner.App.ViewModels;

/// <summary>Kabuğun hangi adımı gösterdiği (plan §7). Faz 3 beş adımın tamamını kapsar.</summary>
public enum ShellStep
{
    /// <summary>Sürücü seçimi.</summary>
    Welcome,

    /// <summary>Tarama sürüyor; iptal edilebilir.</summary>
    Scanning,

    /// <summary>Sonuç ağacı — hedefler işaretlenir.</summary>
    Results,

    /// <summary>
    /// Onay ekranı: ne silinecek, ne kaybedilecek, hassas hedef varsa yazılı onay
    /// (plan §7 adım 4). Buradan geçmeden hiçbir şey silinmez.
    /// </summary>
    Confirm,

    /// <summary>Silme sürüyor; iptal edilebilir.</summary>
    Executing,

    /// <summary>Yürütme raporu: ne silindi, ne atlandı, ne engellendi.</summary>
    Report
}
