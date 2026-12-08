using System.Collections.Generic;
using System.IO;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Model;
using SimpleRoad.Core.Serialization;
using Xunit;

namespace SimpleRoad.Core.Tests.Debug;

/// <summary>Основные шаблоны (пользователь, 2026-12-08): МУОЗ 1–3 кл., МУРЗ, УЗЖЗ — по 60 м, ось слева направо.</summary>
public class MainTemplatesSnapshotTests
{
    /// <summary>Поставляемый шаблон по id.</summary>
    internal static RoadTemplate Load(string id) => TemplateLibrary.Load(Path.Combine(Snapshot.RepoRoot(), "data", "templates")).Find(id)!;

    [Fact]
    public void MainTemplates()
    {
        var library = TemplateLibrary.Load(Path.Combine(Snapshot.RepoRoot(), "data", "templates"));
        var roads = new Dictionary<string, JunctionRoad>();
        var y = 0.0;
        foreach (var id in new[] { "muoz_1", "muoz_2", "muoz_3", "murz", "uzhz" })
        {
            var t = library.Find(id)!;
            roads[id] = new(JunctionSnapshotTests.Line(0, y, 60, y), StreetTemplates.NewStreet(id, t.Name, t));
            y -= 75;
        }

        Snapshot.Match("templates_main", FillSnapshotTests.Render("Основные шаблоны: МУОЗ 1, 2, 3 кл., МУРЗ, УЗЖЗ (сверху вниз; велодорожка — слева по ходу оси)", roads, null));
    }
}
