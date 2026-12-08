using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using SimpleRoad.Core.Tests.Debug;
using Xunit;

namespace SimpleRoad.Core.Tests;

/// <summary>
/// Палитра и лента запускают команды строкой (<c>Send("_SR_ADD ")</c>): каждая такая команда должна быть
/// объявлена (<c>[CommandMethod("SIMPLEROAD", "SR_ADD", …)]</c>). После переименования DwgStreets → Simple Road
/// палитра слала <c>_DS_…</c> — команд с такими именами уже не было.
/// </summary>
public class CommandNamesTests
{
    [Fact]
    public void CommandsSentAsTextAreDeclared()
    {
        var sources = Directory.GetFiles(Path.Combine(Snapshot.RepoRoot(), "src", "SimpleRoad.Acad"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .Select(File.ReadAllText)
            .ToList();
        var declared = sources.SelectMany(s => Regex.Matches(s, "CommandMethod\\(\"SIMPLEROAD\", \"(\\w+)\"").Select(m => m.Groups[1].Value)).ToHashSet();
        var sent = sources.SelectMany(s => Regex.Matches(s, "Send\\(\"_(\\w+) \"\\)").Select(m => m.Groups[1].Value)).ToList();
        var ribbon = sources.SelectMany(s => Regex.Matches(s, "\\(\"(SR_\\w+)\", \"").Select(m => m.Groups[1].Value)).ToList();

        Assert.NotEmpty(sent);
        Assert.Contains("SR_ADD", declared);
        Assert.All(sent.Concat(ribbon), name => Assert.Contains(name, declared));

        // У каждой кнопки ленты — значок (без него AutoCAD показывает пустую кнопку).
        var icons = File.ReadAllText(Path.Combine(Snapshot.RepoRoot(), "src", "SimpleRoad.UI", "Icons", "CommandIcons.cs"));
        var drawn = Regex.Matches(icons, @"\[""(SR_\w+)""\] =").Select(m => m.Groups[1].Value).ToHashSet();
        Assert.All(ribbon, name => Assert.Contains(name, drawn));
    }
}
