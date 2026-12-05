using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DwgStreets.UI.Palette;
using Xunit;

namespace DwgStreets.UI.Tests;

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
                var host = new FakeHost();
                var vm = new TemplateEditorViewModel(host);
                vm.LoadRoad("Ось 2A3F · 142.83 м", new Core.Model.Road("id", "ул. Новая", host.Templates[1]));
                vm.Selected = vm.Left[1];
                Render(vm, "palette.png");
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

    [Fact]
    public void RendersEventsTabToPng()
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var host = new FakeHost();
                var vm = new EventsEditorViewModel(host);
                vm.Load("Ось 2A3F · 312.40 м", new Core.Model.Road("id", "ул. Новая", host.Templates[0])
                {
                    Regions = new[] { new Core.Model.Region(60, 230, host.Templates[1], 40, 30) },
                    Events = new Core.Model.RoadEvent[]
                    {
                        new Core.Model.Widening(20, 90, 1, 3.5, 25, 0, Core.Model.WideningMode.LaneInner) { Side = Core.Model.Side.Left },
                        new Core.Model.Driveway(120, 6, 8) { Side = Core.Model.Side.Right },
                        new Core.Model.BusPocket(150, 25, 30, 20, 3, 2) { Side = Core.Model.Side.Right },
                    },
                });
                vm.Selected = vm.Items.Single(i => i.Kind == "Примыкание");
                vm.Selected.Field("radius")!.Text = "x";
                Render(new EventsEditorView { DataContext = vm }, "palette-events.png");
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

    private static void Render(TemplateEditorViewModel vm, string name) => Render(new TemplateEditorView { DataContext = vm }, name);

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
