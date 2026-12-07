using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace SimpleRoad.UI.Palette;

/// <summary>Крупный разрез в палитре. Вся логика — в <see cref="CrossSectionViewModel"/>.</summary>
public partial class CrossSectionView : UserControl
{
    public CrossSectionView()
    {
        Resources.Add("NotVisible", new NotVisibleConverter());
        Resources.Add("Number", new NumberConverter());
        InitializeComponent();
    }

    /// <summary><c>true</c> — скрыть.</summary>
    private sealed class NotVisibleConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            value is true ? Visibility.Collapsed : Visibility.Visible;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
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
}
