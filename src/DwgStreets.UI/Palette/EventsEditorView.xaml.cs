using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace DwgStreets.UI.Palette;

/// <summary>Палитра, вкладка «Участки и события». Вся логика — в <see cref="EventsEditorViewModel"/>.</summary>
public partial class EventsEditorView : UserControl
{
    public EventsEditorView()
    {
        Resources.Add("NotNull", new NotNullToVisibilityConverter());
        InitializeComponent();
    }

    /// <summary>Enter в поле — принять значение (как уход из поля).</summary>
    private void OnFieldKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && sender is TextBox box)
        {
            box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            e.Handled = true;
        }
    }

    private sealed class NotNullToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            value is null ? Visibility.Collapsed : Visibility.Visible;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }
}
