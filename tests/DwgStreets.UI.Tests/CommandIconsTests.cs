using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DwgStreets.UI.Icons;
using Xunit;

namespace DwgStreets.UI.Tests;

/// <summary>Значки ленты: все рисуются; лист artifacts/icons.png — на светлом и тёмном фоне, 32 и 16 px.</summary>
public class CommandIconsTests
{
    [Fact]
    public void AllIconsRenderOnLightAndDarkSheet()
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var commands = CommandIcons.Commands.ToList();
                Assert.Null(CommandIcons.Bitmap("SF_UNKNOWN", 32));
                const int cell = 48;
                var visual = new DrawingVisual();
                using (var dc = visual.RenderOpen())
                {
                    var backgrounds = new[] { Color.FromRgb(0xF0, 0xF0, 0xF0), Color.FromRgb(0x3B, 0x44, 0x53) };
                    for (var row = 0; row < 2; row++)
                    {
                        dc.DrawRectangle(new SolidColorBrush(backgrounds[row]), null, new Rect(0, row * cell * 2, commands.Count * cell, cell * 2));
                        for (var i = 0; i < commands.Count; i++)
                        {
                            var large = CommandIcons.Bitmap(commands[i], 32)!;
                            var small = CommandIcons.Bitmap(commands[i], 16)!;
                            Assert.Equal(32, large.PixelWidth);
                            dc.DrawImage(large, new Rect((i * cell) + 8, (row * cell * 2) + 8, 32, 32));
                            dc.DrawImage(small, new Rect((i * cell) + 16, (row * cell * 2) + 60, 16, 16));
                        }
                    }
                }

                var bitmap = new RenderTargetBitmap(commands.Count * cell, cell * 4, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(visual);
                var dir = Path.Combine(AppContext.BaseDirectory, "artifacts");
                Directory.CreateDirectory(dir);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var stream = File.Create(Path.Combine(dir, "icons.png"));
                encoder.Save(stream);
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
}
