namespace DevDiskCleaner.App.ViewModels;

/// <summary>Kabuğun hangi adımı gösterdiği (plan §7). Faz 2 ilk üç adımı kapsar.</summary>
public enum ShellStep
{
    /// <summary>Sürücü seçimi.</summary>
    Welcome,

    /// <summary>Tarama sürüyor; iptal edilebilir.</summary>
    Scanning,

    /// <summary>Sonuç ağacı — salt okunur, silme yok.</summary>
    Results
}
