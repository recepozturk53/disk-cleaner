using System.Windows;

namespace DevDiskCleaner.App;

/// <summary>
/// Kabuk penceresi. Tüm durum <see cref="ViewModels.MainViewModel"/>'de; bu sınıf
/// yalnızca XAML'i bağlar.
/// </summary>
public partial class MainWindow : Window
{
    /// <summary>Pencereyi kurar.</summary>
    public MainWindow()
    {
        InitializeComponent();
    }
}
