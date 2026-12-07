using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace SimpleRoad.UI.Palette;

/// <summary>
/// Поле ввода палитры: Enter — применить сразу, Esc — вернуть прежнее, ушёл фокус (в том числе щелчок в чертёж) —
/// применить. Пока введённое не применено, <see cref="IsPendingProperty"/> = <c>true</c> — стиль подсвечивает поле.
/// В палитре AutoCAD щелчок вне палитры не снимает логический фокус, поэтому привязка «по уходу фокуса» сама не
/// срабатывает — применяется здесь.
/// </summary>
public static class FieldCommit
{
    public static readonly DependencyProperty IsEnabledProperty =
        DependencyProperty.RegisterAttached("IsEnabled", typeof(bool), typeof(FieldCommit), new PropertyMetadata(false, OnEnabled));

    public static readonly DependencyProperty IsPendingProperty =
        DependencyProperty.RegisterAttached("IsPending", typeof(bool), typeof(FieldCommit), new PropertyMetadata(false));

    public static bool GetIsEnabled(DependencyObject d) => (bool)d.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(DependencyObject d, bool value) => d.SetValue(IsEnabledProperty, value);

    public static bool GetIsPending(DependencyObject d) => (bool)d.GetValue(IsPendingProperty);

    public static void SetIsPending(DependencyObject d, bool value) => d.SetValue(IsPendingProperty, value);

    private static void OnEnabled(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox box)
        {
            return;
        }

        box.PreviewKeyDown -= OnKey;
        box.TextChanged -= OnText;
        box.LostKeyboardFocus -= OnLost;
        if ((bool)e.NewValue)
        {
            box.PreviewKeyDown += OnKey;
            box.TextChanged += OnText;
            box.LostKeyboardFocus += OnLost;
        }
    }

    private static void OnKey(object sender, KeyEventArgs e)
    {
        var box = (TextBox)sender;
        if (e.Key == Key.Enter)
        {
            Commit(box);
            box.SelectAll();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && GetIsPending(box))
        {
            box.GetBindingExpression(TextBox.TextProperty)?.UpdateTarget();
            Refresh(box);
            box.SelectAll();
            e.Handled = true;
        }
    }

    private static void OnText(object sender, TextChangedEventArgs e) => Refresh((TextBox)sender);

    private static void OnLost(object sender, KeyboardFocusChangedEventArgs e)
    {
        var box = (TextBox)sender;
        if (GetIsPending(box))
        {
            Commit(box);
        }
    }

    /// <summary>
    /// Введённое уходит в модель (правка — в чертёж). Принятое поле показывает значение модели как есть («3,5» → «3.5»,
    /// отвергнутое моделью — прежнее); не разобранное число остаётся в поле подсвеченным.
    /// </summary>
    public static void Commit(TextBox box)
    {
        var expression = box.GetBindingExpression(TextBox.TextProperty);
        if (expression is null)
        {
            return;
        }

        expression.UpdateSource();
        if (!expression.HasError)
        {
            expression.UpdateTarget();
        }

        Refresh(box);
    }

    /// <summary>Не применено: текст поля отличается от значения модели, как его показала бы привязка.</summary>
    internal static void Refresh(TextBox box) => SetIsPending(box, Shown(box) is { } shown && !string.Equals(shown, box.Text, StringComparison.Ordinal));

    /// <summary>Значение модели под полем текстом (через конвертер привязки); привязки нет — <c>null</c>.</summary>
    internal static string? Shown(TextBox box)
    {
        var expression = box.GetBindingExpression(TextBox.TextProperty);
        if (expression?.ResolvedSource is not { } source || expression.ResolvedSourcePropertyName is not { } name
            || source.GetType().GetProperty(name) is not { } property)
        {
            return null;
        }

        var binding = expression.ParentBinding;
        var culture = binding.ConverterCulture ?? box.Language.GetSpecificCulture();
        var value = property.GetValue(source);
        if (binding.Converter is { } converter)
        {
            value = converter.Convert(value, typeof(string), binding.ConverterParameter, culture);
        }

        return value is null ? string.Empty : System.Convert.ToString(value, culture);
    }
}
