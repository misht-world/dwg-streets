using System;
using System.Collections.Generic;
using System.IO;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using SimpleRoad.Acad.Storage;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Model;
using SimpleRoad.Core.Serialization;

namespace SimpleRoad.Acad.Layers;

/// <summary>
/// Слои плагина: создаются по layers.json, если их нет. Существующие слои не меняются — это настройки пользователя.
/// </summary>
internal static class LayerManager
{
    public static LayerConfig LoadConfig(Action<string>? report = null)
    {
        var file = DataPaths.LayersFile;
        if (file is null)
        {
            return LayerConfig.Default;
        }

        try
        {
            return LayerConfig.Parse(File.ReadAllText(file));
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            report?.Invoke($"\n{file}: {ex.Message} Использую слои по умолчанию.");
            return LayerConfig.Default;
        }
    }

    /// <summary>Id слоёв для всех логических слоёв и слоя вставки блока дороги.</summary>
    public static (Dictionary<OutputLayer, ObjectId> Layers, ObjectId Road) Ensure(Transaction tr, Database db, LayerConfig config)
    {
        var layers = new Dictionary<OutputLayer, ObjectId>();
        foreach (OutputLayer key in Enum.GetValues(typeof(OutputLayer)))
        {
            layers[key] = Ensure(tr, db, config[key]);
        }

        return (layers, Ensure(tr, db, config.Road));
    }

    /// <summary>Id слоёв заливок по типу заливки (<see cref="Fills.Kind"/>).</summary>
    public static Dictionary<ElementType, ObjectId> EnsureFills(Transaction tr, Database db, LayerConfig config)
    {
        var result = new Dictionary<ElementType, ObjectId>();
        foreach (var type in new[] { ElementType.Carriageway, ElementType.Sidewalk, ElementType.Bike, ElementType.Green })
        {
            result[type] = Ensure(tr, db, config.Fill(type)!);
        }

        return result;
    }

    /// <summary>Id слоя по стилю; если слоя нет — создаётся.</summary>
    public static ObjectId Ensure(Transaction tr, Database db, LayerStyle style)
    {
        var table = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
        var name = style.Name;
        try
        {
            SymbolUtilityServices.ValidateSymbolName(name, false);
        }
        catch (Autodesk.AutoCAD.Runtime.Exception)
        {
            name = "SR_INVALID_NAME";
        }

        if (table.Has(name))
        {
            return table[name];
        }

        var record = new LayerTableRecord
        {
            Name = name,
            Color = Color.FromColorIndex(ColorMethod.ByAci, style.Color),
            LinetypeObjectId = Linetype(tr, db, style.Linetype),
            IsPlottable = style.Plot,
        };

        table.UpgradeOpen();
        var id = table.Add(record);
        tr.AddNewlyCreatedDBObject(record, true);

        // Прозрачность слоя задаётся только слою в чертеже (до добавления — eNoDatabase).
        if (style.Transparency > 0)
        {
            record.Transparency = new Transparency((byte)Math.Round(255 * (100 - style.Transparency) / 100.0));
        }

        return id;
    }

    /// <summary>Тип линии из чертежа или из acadiso.lin / acad.lin; если не нашёлся — Continuous.</summary>
    private static ObjectId Linetype(Transaction tr, Database db, string name)
    {
        var table = (LinetypeTable)tr.GetObject(db.LinetypeTableId, OpenMode.ForRead);
        if (table.Has(name))
        {
            return table[name];
        }

        foreach (var file in new[] { "acadiso.lin", "acad.lin" })
        {
            try
            {
                db.LoadLineTypeFile(name, file);
                table = (LinetypeTable)tr.GetObject(db.LinetypeTableId, OpenMode.ForRead);
                if (table.Has(name))
                {
                    return table[name];
                }
            }
            catch (Autodesk.AutoCAD.Runtime.Exception)
            {
                // Нет файла или типа линии в нём — пробуем следующий.
            }
        }

        return db.ContinuousLinetype;
    }
}
