using System.Collections.Concurrent;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Styling;
using Microsoft.Extensions.Logging;

namespace VRCFaceTracking.Helpers;

internal sealed class LogLevelBrushConverter : IValueConverter
{
    public static readonly LogLevelBrushConverter Instance = new();

    private const string DimKey = "TextFillColorSecondaryBrush";
    private const string WarningKey = "SystemFillColorCautionBrush";
    private const string CriticalKey = "SystemFillColorCriticalBrush";

    private readonly ConcurrentDictionary<(ThemeVariant Variant, LogLevel Level), object> _cache = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not LogLevel level)
        {
            return AvaloniaProperty.UnsetValue;
        }

        string? key = level switch
        {
            LogLevel.Trace or LogLevel.Debug => DimKey,
            LogLevel.Warning => WarningKey,
            LogLevel.Error or LogLevel.Critical => CriticalKey,
            LogLevel.Information or LogLevel.None => null,
            _ => null,
        };
        if (key is null || Application.Current is not { } app)
        {
            return AvaloniaProperty.UnsetValue;
        }

        ThemeVariant variant = app.ActualThemeVariant;
        (ThemeVariant Variant, LogLevel Level) cacheKey = (variant, level);
        if (_cache.TryGetValue(cacheKey, out object? cached))
        {
            return cached;
        }

        if (app.TryFindResource(key, variant, out object? brush) && brush is not null)
        {
            _cache[cacheKey] = brush;
            return brush;
        }

        return AvaloniaProperty.UnsetValue;
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
