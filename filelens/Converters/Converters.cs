using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using System.Globalization;
using Windows.UI;

namespace filelens.Converters;

/// <summary>True when the bound object is non-null; pass "invert" for the opposite.</summary>
public sealed class ObjectToBoolConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        bool invert = parameter is string p && p.Equals("invert", StringComparison.OrdinalIgnoreCase);
        bool present = value is not null;
        return invert ? !present : present;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}

/// <summary>Turns a local file path into a BitmapImage for Image.Source.</summary>
public sealed class PathToImageSourceConverter : IValueConverter
{
    public object? Convert(object value, Type targetType, object parameter, string language)
    {
        var path = value as string;
        if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path)) return null;
        try
        {
            return new BitmapImage(new Uri(path, UriKind.Absolute));
        }
        catch { return null; }
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}

public sealed class BoolVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        bool invert = parameter is string p && p.Equals("invert", StringComparison.OrdinalIgnoreCase);
        bool visible = value is bool b && b;
        if (invert) visible = !visible;
        return visible ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        value is Visibility v && v == Visibility.Visible;
}

/// <summary>Visible when the bound object is non-null; pass "invert" for the opposite.</summary>
public sealed class ObjectVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        bool invert = parameter is string p && p.Equals("invert", StringComparison.OrdinalIgnoreCase);
        bool visible = value is not null;
        if (invert) visible = !visible;
        return visible ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}

/// <summary>Visible when the string is non-empty; pass "invert" for the opposite.</summary>
public sealed class StringVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        bool invert = parameter is string p && p.Equals("invert", StringComparison.OrdinalIgnoreCase);
        bool visible = !string.IsNullOrEmpty(value as string);
        if (invert) visible = !visible;
        return visible ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}

/// <summary>
/// Compares value.ToString() with the parameter. Prefix the parameter with '!'
/// to invert. Used for switching preview sections by PreviewKind.
/// </summary>
public sealed class EqualsVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        var expected = parameter as string ?? "";
        bool invert = expected.StartsWith('!');
        if (invert) expected = expected[1..];
        bool equal = value is not null && value.ToString() == expected;
        if (invert) equal = !equal;
        return equal ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}

/// <summary>Visible when a number or collection is not empty; "invert" flips it.</summary>
public sealed class CountVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        bool invert = parameter is string p && p.Equals("invert", StringComparison.OrdinalIgnoreCase);
        bool has = value switch
        {
            int i => i > 0,
            System.Collections.ICollection c => c.Count > 0,
            null => false,
            _ => true,
        };
        if (invert) has = !has;
        return has ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}

public sealed class ViewModeConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        var expected = parameter as string ?? "List";
        var actual = value?.ToString() ?? "List";
        return string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase);
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        value is bool b && b ? filelens.ViewModels.ViewMode.List : filelens.ViewModels.ViewMode.Grid;
}

public sealed class ColorToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        var hex = value as string ?? "#7A8794";
        try
        {
            hex = hex.TrimStart('#');
            if (hex.Length == 6) hex = "FF" + hex;
            byte a = byte.Parse(hex[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            byte r = byte.Parse(hex[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            byte g = byte.Parse(hex[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            byte b = byte.Parse(hex[6..8], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return new SolidColorBrush(Color.FromArgb(a, r, g, b));
        }
        catch { return new SolidColorBrush(Color.FromArgb(255, 122, 135, 148)); }
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}
