using Autodesk.AutoCAD.DatabaseServices;

namespace SimpleRoad.Acad.Rebuild;

/// <summary>Связь вспомогательной оси с элементом: handle основной оси улицы и id элемента.</summary>
internal sealed record AxisLink(string MainHandle, string ElementId);

/// <summary>
/// Метка вспомогательной оси элемента: XData приложения <see cref="RoadTag.App"/>. При COPY метка копируется вместе
/// с полилинией; копия узнаётся по handle, не совпадающему с записанным в элементе.
/// </summary>
internal static class AxisTag
{
    private const string Kind = "axis";

    public static void Write(Transaction tr, Database db, Entity entity, AxisLink link)
    {
        if (Read(entity) == link)
        {
            return;
        }

        RoadTag.EnsureApp(tr, db);
        if (!entity.IsWriteEnabled)
        {
            entity.UpgradeOpen();
        }

        entity.XData = new ResultBuffer(
            new TypedValue((int)DxfCode.ExtendedDataRegAppName, RoadTag.App),
            new TypedValue((int)DxfCode.ExtendedDataAsciiString, Kind),
            new TypedValue((int)DxfCode.ExtendedDataAsciiString, link.MainHandle),
            new TypedValue((int)DxfCode.ExtendedDataAsciiString, link.ElementId));
    }

    /// <summary>Связь, если объект — вспомогательная ось; иначе <c>null</c>.</summary>
    public static AxisLink? Read(DBObject obj)
    {
        using var data = obj.GetXDataForApplication(RoadTag.App);
        if (data is null)
        {
            return null;
        }

        var values = data.AsArray();
        return values.Length >= 4 && values[1].Value as string == Kind && values[2].Value is string main && values[3].Value is string element
            ? new AxisLink(main, element)
            : null;
    }

    /// <summary>Снять связь: остаётся обычная полилиния.</summary>
    public static void Remove(Entity entity)
    {
        if (Read(entity) is null)
        {
            return;
        }

        if (!entity.IsWriteEnabled)
        {
            entity.UpgradeOpen();
        }

        // XData приложения удаляется записью буфера только с именем приложения.
        entity.XData = new ResultBuffer(new TypedValue((int)DxfCode.ExtendedDataRegAppName, RoadTag.App));
    }
}
