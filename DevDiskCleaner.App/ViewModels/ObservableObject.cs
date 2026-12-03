using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace DevDiskCleaner.App.ViewModels;

/// <summary>
/// <see cref="INotifyPropertyChanged"/> için asgari temel sınıf. MVVM kütüphanesi
/// eklemek yerine elle yazıldı: UI katmanı Core'a hiçbir bağımlılık taşımaz ve
/// bu kadarı yeter.
/// </summary>
public abstract class ObservableObject : INotifyPropertyChanged
{
    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Alanı değiştirir ve değiştiyse bildirir.</summary>
    protected bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    /// <summary>Verilen özelliğin değiştiğini bildirir.</summary>
    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
