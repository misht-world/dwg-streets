using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using SimpleRoad.Acad.Convert;
using SimpleRoad.Acad.Layers;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;
using SimpleRoad.Core.Serialization;

namespace SimpleRoad.Acad.Rebuild;

/// <summary>
/// Вспомогательные оси элементов на чертеже: перестраиваются из профилей (источник истины), недостающие создаются
/// на слое осей, оси удалённых элементов стираются. Вызывается внутри транзакции вызывающего.
/// </summary>
internal static class ElementAxisWriter
{
    /// <summary>
    /// Приводит оси элементов улицы к профилям; возвращает улицу с handle осей.
    /// <paramref name="previous"/> — модель, записанная в оси до правки: оси её элементов, которых больше нет, стираются.
    /// </summary>
    public static Street Sync(Transaction tr, Polyline main, Path2 mainPath, Street street, Street? previous, LayerConfig config, ICollection<string> warnings)
    {
        var db = main.Database;
        var mainHandle = main.Handle.ToString();
        var layer = ObjectId.Null;
        var elements = new List<StreetElement>();
        foreach (var e in street.Elements)
        {
            var path = ElementAxes.Build(mainPath, street, e);
            if (path is null)
            {
                warnings.Add($"элемент {e.Id} за пределами основной оси — его ось не перестроена");
                elements.Add(e);
                continue;
            }

            var id = Handles.Find(db, e.AxisHandle);
            var axis = id.IsNull ? null : tr.GetObject(id, OpenMode.ForRead) as Polyline;
            if (axis is not null && IsLocked(tr, axis))
            {
                warnings.Add($"ось элемента {e.Id} на заблокированном слое — не перестроена");
                elements.Add(e);
                continue;
            }

            if (axis is null)
            {
                if (layer.IsNull)
                {
                    layer = LayerManager.Ensure(tr, db, config.Axes);
                }

                axis = new Polyline { LayerId = layer };
                var space = (BlockTableRecord)tr.GetObject(main.OwnerId, OpenMode.ForWrite);
                space.AppendEntity(axis);
                tr.AddNewlyCreatedDBObject(axis, true);
            }

            // Ось на чертеже та же по форме — не перерисовывается: точки пользователя остаются, новые не появляются.
            if (!SameShape(axis, main, path))
            {
                if (!axis.IsWriteEnabled)
                {
                    axis.UpgradeOpen();
                }

                GeometryConvert.WritePath(axis, path);
                axis.Elevation = main.Elevation;
            }

            AxisTag.Write(tr, db, axis, new AxisLink(mainHandle, e.Id));
            elements.Add(e with { AxisHandle = axis.Handle.ToString() });
        }

        if (previous is not null)
        {
            var kept = new HashSet<string>(elements.Select(e => e.AxisHandle).OfType<string>());
            foreach (var handle in previous.Elements.Select(e => e.AxisHandle).OfType<string>().Where(h => !kept.Contains(h)))
            {
                Erase(tr, db, handle, mainHandle);
            }
        }

        return street with { Elements = elements };
    }

    /// <summary>Ось на чертеже совпадает по форме с осью по профилю (и на той же отметке, что основная).</summary>
    private static bool SameShape(Polyline axis, Polyline main, Path2 path)
    {
        if (axis.NumberOfVertices < 2 || axis.Elevation != main.Elevation)
        {
            return false;
        }

        try
        {
            return ElementAxes.Matches(GeometryConvert.ToPath2(axis), path);
        }
        catch (System.Exception ex) when (ex is GeometryException or System.ArgumentException)
        {
            return false;
        }
    }

    private static bool IsLocked(Transaction tr, Entity entity) =>
        ((LayerTableRecord)tr.GetObject(entity.LayerId, OpenMode.ForRead)).IsLocked;

    /// <summary>Стереть ось элемента улицы с основной осью <paramref name="mainHandle"/> (чужие полилинии не трогаются).</summary>
    public static void Erase(Transaction tr, Database db, string? handle, string mainHandle)
    {
        var id = Handles.Find(db, handle);
        if (!id.IsNull && tr.GetObject(id, OpenMode.ForRead) is Polyline axis && AxisTag.Read(axis)?.MainHandle == mainHandle && !IsLocked(tr, axis))
        {
            axis.UpgradeOpen();
            axis.Erase();
        }
    }
}
