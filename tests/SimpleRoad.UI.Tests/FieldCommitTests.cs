using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using SimpleRoad.Core.Model;
using SimpleRoad.UI.Palette;
using Xunit;

namespace SimpleRoad.UI.Tests;

/// <summary>
/// Поля палитры (замечание 4): Enter применяет сразу, Esc возвращает, непринятое подсвечено.
/// Проверяется на настоящей палитре — ширина площадки в карточке элемента и ширина полосы в разрезе.
/// </summary>
public class FieldCommitTests
{
    private static void OnSta(Action test)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                test();
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null)
        {
            throw new Xunit.Sdk.XunitException(error.ToString());
        }
    }

    private static PaletteView Shown(PaletteViewModel vm)
    {
        var view = new PaletteView { DataContext = vm };
        view.Measure(new Size(340, 900));
        view.Arrange(new Rect(0, 0, 340, 900));
        view.UpdateLayout();
        return view;
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t)
            {
                yield return t;
            }

            foreach (var d in Descendants<T>(child))
            {
                yield return d;
            }
        }
    }

    /// <summary>Поле, привязанное к свойству <paramref name="path"/> объекта типа <typeparamref name="TSource"/>.</summary>
    private static TextBox Field<TSource>(FrameworkElement view, string path) => Descendants<TextBox>(view).Single(b =>
        b.GetBindingExpression(TextBox.TextProperty) is { ResolvedSource: TSource } e && e.ParentBinding.Path.Path == path);

    private static void Press(TextBox box, Key key, HwndSource source) =>
        box.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });

    private static HwndSource Source() => new(new HwndSourceParameters("test") { Width = 1, Height = 1 });

    [Fact]
    public void EnterAppliesPlatformWidthAtOnce()
    {
        OnSta(() =>
        {
            var host = new FakeHost();
            var vm = new PaletteViewModel(host);
            var street = StreetTemplates.NewStreet("id", "ул. Новая", host.Templates[1]);
            var platform = host.Elements[2].Create(street, Side.Right, 200, 60);
            street = street with { Elements = street.Elements.Append(platform).ToList() };
            vm.LoadRoad("Ось", street, platform.Id);
            var box = Field<ElementPropertiesViewModel>(Shown(vm), "Width");
            using var source = Source();

            // Набрано — ещё не применено: поле подсвечено, правки нет.
            box.Text = "4,5";
            Assert.True(FieldCommit.GetIsPending(box));
            Assert.Equal(Color.FromRgb(0xFF, 0xF4, 0xC2), Assert.IsType<SolidColorBrush>(box.Background).Color);
            Assert.Empty(host.Edits);

            // Enter — правка ушла сразу, поле показывает принятое значение и больше не подсвечено.
            Press(box, Key.Enter, source);
            var (id, change) = Assert.Single(host.Edits);
            Assert.Equal(platform.Id, id);
            Assert.Equal(4.5, ElementEdits.WidthOf(change(street).Elements.Single(e => e.Id == platform.Id)));
            Assert.Equal("4.5", box.Text);
            Assert.False(FieldCommit.GetIsPending(box));

            // Esc — набранное отменено, правки нет.
            box.Text = "9";
            Assert.True(FieldCommit.GetIsPending(box));
            Press(box, Key.Escape, source);
            Assert.Equal("4.5", box.Text);
            Assert.False(FieldCommit.GetIsPending(box));
            Assert.Single(host.Edits);

            // Не число — модель не приняла: в поле прежнее значение.
            box.Text = "abc";
            Press(box, Key.Enter, source);
            Assert.Equal("4.5", box.Text);
            Assert.False(FieldCommit.GetIsPending(box));
            Assert.Single(host.Edits);
        });
    }

    [Fact]
    public void NumberFieldOfCrossSectionIsPendingUntilEnter()
    {
        OnSta(() =>
        {
            var host = new FakeHost();
            var vm = new PaletteViewModel(host);
            vm.EditTileCommand.Execute(vm.Sections[0].Tiles[0]);
            vm.CrossSection!.Symmetric = false;
            vm.CrossSection.SelectBand(vm.CrossSection.Bands.Last());
            var selected = vm.CrossSection.Selected!;
            var box = Field<ElementViewModel>(Shown(vm), "Width");
            using var source = Source();

            // Показано тем же конвертером, что и в привязке: без подсветки.
            Assert.False(FieldCommit.GetIsPending(box));

            // «2,5» с запятой — не применено; Enter — принято и показано с точкой.
            box.Text = "2,5";
            Assert.True(FieldCommit.GetIsPending(box));
            Press(box, Key.Enter, source);
            Assert.Equal(2.5, selected.Width);
            Assert.Equal("2.5", box.Text);
            Assert.False(FieldCommit.GetIsPending(box));
        });
    }
}
