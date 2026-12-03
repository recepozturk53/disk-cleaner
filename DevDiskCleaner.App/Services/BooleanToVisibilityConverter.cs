using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace DevDiskCleaner.App.Services;

/// <summary><c>true</c> → <see cref="Visibility.Visible"/>, aksi halde gizli.</summary>
public sealed class BooleanToVisibilityConverter : IValueConverter
{
    /// <inheritdoc />
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is true ? Visibility.Visible : Visibility.Collapsed;

    /// <inheritdoc />
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is Visibility.Visible;
}
