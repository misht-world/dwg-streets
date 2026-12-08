using SimpleRoad.Core.Geometry;

namespace SimpleRoad.UI.Palette;

/// <summary>Строка раздела «Проверки»: текст, «i» — сведение (обрыв), иначе «!» — предупреждение; место на чертеже.</summary>
public sealed record IssueRow(string Text, bool IsInfo, Vec2? At)
{
    public string Mark => IsInfo ? "i" : "!";
}
