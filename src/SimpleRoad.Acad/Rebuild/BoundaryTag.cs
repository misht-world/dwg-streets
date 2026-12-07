using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;

namespace SimpleRoad.Acad.Rebuild;

/// <summary>
/// Метка линии границы (контур участка), до которой дотянуты въезды: XData приложения <see cref="RoadTag.App"/> со
/// списком handle основных осей улиц. Правка или стирание границы перестраивает эти улицы.
/// </summary>
internal static class BoundaryTag
{
    private const string Kind = "boundary";

    /// <summary>Handle основных осей улиц, чьи въезды дотянуты до этой линии; не граница — пусто.</summary>
    public static IReadOnlyList<string> Read(DBObject obj)
    {
        using var data = obj.GetXDataForApplication(RoadTag.App);
        if (data is null)
        {
            return new string[0];
        }

        var values = data.AsArray();
        return values.Length >= 2 && values[1].Value as string == Kind
            ? values.Skip(2).Select(v => v.Value as string).OfType<string>().ToList()
            : new string[0];
    }

    /// <summary>Добавить улицу (handle основной оси) к метке границы.</summary>
    public static void Add(Transaction tr, Database db, Entity entity, string mainHandle)
    {
        var mains = Read(entity).ToList();
        if (mains.Contains(mainHandle))
        {
            return;
        }

        mains.Add(mainHandle);
        RoadTag.EnsureApp(tr, db);
        if (!entity.IsWriteEnabled)
        {
            entity.UpgradeOpen();
        }

        var values = new List<TypedValue>
        {
            new((int)DxfCode.ExtendedDataRegAppName, RoadTag.App),
            new((int)DxfCode.ExtendedDataAsciiString, Kind),
        };
        values.AddRange(mains.Select(h => new TypedValue((int)DxfCode.ExtendedDataAsciiString, h)));
        entity.XData = new ResultBuffer(values.ToArray());
    }
}
