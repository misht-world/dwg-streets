using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SimpleRoad.UI.Palette;
using Xunit;

namespace SimpleRoad.UI.Tests;

/// <summary>
/// Отрисовка палитры в PNG (artifacts/palette*.png в папке теста) — чтобы посмотреть вёрстку без AutoCAD.
/// Тест проверяет только, что XAML загружается и отрисовывается.
/// </summary>
public class PaletteRenderTests
{
    [Fact]
    public void RendersToPng()
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var host = new FakeHost { DefaultId = "four" };
                var vm = new PaletteViewModel(host);
                Render(new PaletteView { DataContext = vm }, "palette_library.png");
                var street = Core.Model.StreetTemplates.NewStreet("id", "ул. Новая", host.Templates[1]);
                var lane = host.Elements[0].Create(street, Core.Model.Side.Right, 200, 50, 150);
                street = street with { Elements = street.Elements.Append(lane).ToList() };
                vm.LoadRoad("Ось 2A3F · 142.8 м", street);
                Render(new PaletteView { DataContext = vm }, "palette_street.png");

                // Вставка доп. полосы: отгоны в строке подсказки; платформа трамвая на улице без трамвая — приглушена.
                host.Elements.Add(new Core.Model.ElementTemplate("tram_platform", "Платформа трамвая", Core.Model.AttachKind.TramPlatform, 4, 0, 0, 20, Core.Model.NeighborMode.Displace, Core.Model.Justification.Center));
                vm.RefreshLibrary();
                vm.AddElementCommand.Execute(vm.ElementTiles[0]);
                Render(new PaletteView { DataContext = vm }, "palette_adding.png");
                vm.EndAction();
                host.Elements.RemoveAt(host.Elements.Count - 1);
                vm.RefreshLibrary();
                vm.LoadRoad("Ось 2A3F · 142.8 м", street, lane.Id);
                Render(new PaletteView { DataContext = vm }, "palette.png");

                var (withArrows, arrows, lanes) = PaletteViewModelTests.ArrowsSample(host);
                vm.LoadRoad("Ось 2A3F · 142.8 м", withArrows, arrows.Id, lanes);
                Render(new PaletteView { DataContext = vm }, "palette_arrows.png");

                var editor = new TemplateEditorViewModel(host, host.Templates[1], host.LoadLibrary().Sections, "Магистральные", "ул. Новая");
                editor.Selected = editor.Left[1];
                Render(new TemplateEditorView { DataContext = editor }, "editor.png");
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(error);
    }

    private static void Render(FrameworkElement view, string name)
    {
        view.Width = 340;
        view.Height = 900;
        view.Measure(new Size(340, 900));
        view.Arrange(new Rect(0, 0, 340, 900));
        view.UpdateLayout();

        var bitmap = new RenderTargetBitmap(340, 900, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(view);
        var dir = Path.Combine(AppContext.BaseDirectory, "artifacts");
        Directory.CreateDirectory(dir);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(Path.Combine(dir, name));
        encoder.Save(stream);
    }
}
