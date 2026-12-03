using System;
using System.Windows.Input;

namespace DevDiskCleaner.App.ViewModels;

/// <summary><see cref="ICommand"/>'ın temel uygulaması.</summary>
public sealed class RelayCommand : ICommand
{
    private readonly Action _execute;
    private readonly Func<bool>? _canExecute;

    /// <param name="execute">Komutun gövdesi.</param>
    /// <param name="canExecute">Çalıştırılabilirlik koşulu; yoksa her zaman çalışır.</param>
    public RelayCommand(Action execute, Func<bool>? canExecute = null)
    {
        ArgumentNullException.ThrowIfNull(execute);

        _execute = execute;
        _canExecute = canExecute;
    }

    /// <inheritdoc />
    public event EventHandler? CanExecuteChanged;

    /// <inheritdoc />
    public bool CanExecute(object? parameter) => _canExecute?.Invoke() ?? true;

    /// <inheritdoc />
    public void Execute(object? parameter) => _execute();

    /// <summary>Çalıştırılabilirlik durumunun yeniden sorgulanmasını ister.</summary>
    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}
