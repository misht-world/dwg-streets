using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace DwgStreets.UI.Palette;

/// <summary>Редактор поперечника (содержимое окна). Вся логика — в <see cref="TemplateEditorViewModel"/>.</summary>
public partial class TemplateEditorView : UserControl
{
    public TemplateEditorView()
    {
        Resources.Add("InverseBool", new InverseBoolConverter());
        Resources.Add("NotNull", new NotNullToVisibilityConverter());
        Resources.Add("Number", new NumberConverter());
        InitializeComponent();
    }

    private sealed class InverseBoolConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is not true;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => value is not true;
    }

    /// <summary>Число: показывается с точкой, вводить можно с точкой или запятой.</summary>
    internal sealed class NumberConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            value is double d ? d.ToString("0.###", CultureInfo.InvariantCulture) : string.Empty;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            double.TryParse((value as string ?? string.Empty).Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var d)
                ? d
                : DependencyProperty.UnsetValue;
    }

    private sealed class NotNullToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            value is null ? Visibility.Collapsed : Visibility.Visible;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }
}
