using System;
using System.IO;
using Xunit;

namespace DwgStreets.Core.Tests;

/// <summary>
/// Сравнение SVG с эталоном в <c>tests/snapshots</c>. При расхождении рядом пишется <c>*.received.svg</c>.
/// Чтобы принять новые эталоны: переменная окружения <c>DWGSTREETS_ACCEPT=1</c> и повторный прогон тестов.
/// </summary>
internal static class Snapshot
{
    public static void Match(string name, string actual)
    {
        var dir = Path.Combine(RepoRoot(), "tests", "snapshots");
        var approved = Path.Combine(dir, name + ".svg");
        var received = Path.Combine(dir, name + ".received.svg");
        actual = actual.Replace("\r\n", "\n");

        if (Environment.GetEnvironmentVariable("DWGSTREETS_ACCEPT") == "1")
        {
            File.WriteAllText(approved, actual);
            File.Delete(received);
            return;
        }

        var expected = File.Exists(approved) ? File.ReadAllText(approved).Replace("\r\n", "\n") : null;
        if (expected == actual)
        {
            File.Delete(received);
            return;
        }

        File.WriteAllText(received, actual);
        Assert.Fail(expected is null
            ? $"Нет эталона {approved}. Получено: {received}. Проверьте и примите (DWGSTREETS_ACCEPT=1)."
            : $"SVG отличается от эталона {approved}. Получено: {received}.");
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "DwgStreets.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Не найден корень репозитория (DwgStreets.sln).");
    }
}
