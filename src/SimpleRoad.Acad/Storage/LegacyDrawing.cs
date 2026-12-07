using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using SimpleRoad.Acad.Rebuild;
using SimpleRoad.Core.Serialization;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;

namespace SimpleRoad.Acad.Storage;

/// <summary>
/// Перевод чертежа прежнего плагина DwgStreets на Simple Road при открытии: метки XData «DWGSTREETS» →
/// «SIMPLEROAD», модели улиц «DS_STREET» → «SR_STREET», узлы «SF_JUNCTIONS» → «SR_JUNCTIONS», слои по умолчанию
/// «DS_…» → «SR_…». Геометрию не трогает: план перестраивается обычным порядком.
/// </summary>
internal static class LegacyDrawing
{
    public static void Attach()
    {
        foreach (Document doc in AcApp.DocumentManager)
        {
            Migrate(doc);
        }

        AcApp.DocumentManager.DocumentCreated += (_, e) => Migrate(e.Document);
    }

    private static void Migrate(Document doc)
    {
        try
        {
            using var _ = doc.LockDocument();
            if (Run(doc.Database) is { } report)
            {
                doc.Editor.WriteMessage($"\nSimple Road: чертёж DwgStreets переведён на новое имя плагина ({report}). Сохраните чертёж.");
            }
        }
        catch (System.Exception ex)
        {
            doc.Editor.WriteMessage($"\nSimple Road: чертёж DwgStreets не переведён: {ex.Message}");
        }
    }

    /// <summary>Перевести чертёж; ничего прежнего нет — <c>null</c>, иначе — что переведено.</summary>
    public static string? Run(Database db)
    {
        using var tr = db.TransactionManager.StartTransaction();
        var apps = (RegAppTable)tr.GetObject(db.RegAppTableId, OpenMode.ForRead);
        var nod = (DBDictionary)tr.GetObject(db.NamedObjectsDictionaryId, OpenMode.ForRead);
        var layerTable = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);

        var layers = new List<(LayerTableRecord Record, string Name)>();
        foreach (var id in layerTable)
        {
            var record = (LayerTableRecord)tr.GetObject(id, OpenMode.ForRead);
            if (LegacyNames.Layer(record.Name) is { } name && !layerTable.Has(name))
            {
                layers.Add((record, name));
            }
        }

        var hasApp = apps.Has(LegacyNames.App);
        var hasJunctions = nod.Contains(LegacyNames.JunctionsKey) && !nod.Contains(JunctionStorage.Key);
        if (!hasApp && !hasJunctions && layers.Count == 0)
        {
            return null;
        }

        var (tags, streets) = (0, 0);
        if (hasApp)
        {
            RoadTag.EnsureApp(tr, db);
        }

        var blocks = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
        foreach (var blockId in blocks)
        {
            var block = (BlockTableRecord)tr.GetObject(blockId, OpenMode.ForRead);
            if (!block.IsLayout)
            {
                continue;
            }

            foreach (var id in block)
            {
                var entity = (Entity)tr.GetObject(id, OpenMode.ForRead);
                if (hasApp && MoveTag(entity))
                {
                    tags++;
                }

                if (MoveStreet(tr, entity))
                {
                    streets++;
                }
            }
        }

        if (hasJunctions)
        {
            nod.UpgradeOpen();
            nod.SetName(LegacyNames.JunctionsKey, JunctionStorage.Key);
        }

        foreach (var (record, name) in layers)
        {
            record.UpgradeOpen();
            record.Name = name;
        }

        tr.Commit();
        var parts = new List<string>();
        if (streets > 0)
        {
            parts.Add($"улиц: {streets}");
        }

        if (tags > 0)
        {
            parts.Add($"меток: {tags}");
        }

        if (hasJunctions)
        {
            parts.Add("узлы");
        }

        if (layers.Count > 0)
        {
            parts.Add($"слоёв: {layers.Count}");
        }

        return parts.Count == 0 ? null : string.Join(", ", parts);
    }

    /// <summary>XData прежнего приложения — под новым; прежние снимаются.</summary>
    private static bool MoveTag(Entity entity)
    {
        using var data = entity.GetXDataForApplication(LegacyNames.App);
        if (data is null)
        {
            return false;
        }

        var values = data.AsArray().Skip(1).ToList();
        values.Insert(0, new TypedValue((int)DxfCode.ExtendedDataRegAppName, RoadTag.App));
        entity.UpgradeOpen();
        entity.XData = new ResultBuffer(values.ToArray());
        entity.XData = new ResultBuffer(new TypedValue((int)DxfCode.ExtendedDataRegAppName, LegacyNames.App));
        return true;
    }

    /// <summary>Модель улицы под прежним ключом — под новый ключ.</summary>
    private static bool MoveStreet(Transaction tr, Entity entity)
    {
        if (entity.ExtensionDictionary.IsNull)
        {
            return false;
        }

        var dict = (DBDictionary)tr.GetObject(entity.ExtensionDictionary, OpenMode.ForRead);
        if (!dict.Contains(LegacyNames.StreetKey) || dict.Contains(StreetStorage.Key))
        {
            return false;
        }

        dict.UpgradeOpen();
        dict.SetName(LegacyNames.StreetKey, StreetStorage.Key);
        return true;
    }
}
