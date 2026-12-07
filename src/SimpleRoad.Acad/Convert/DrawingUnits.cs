using Autodesk.AutoCAD.DatabaseServices;

namespace SimpleRoad.Acad.Convert;

/// <summary>Единицы чертежа: плагин считает, что 1 единица = 1 м.</summary>
internal static class DrawingUnits
{
    /// <summary>Предупреждение, если в чертеже явно заданы не метры; иначе <c>null</c>.</summary>
    public static string? Warning(Database db) =>
        db.Insunits is UnitsValue.Meters or UnitsValue.Undefined
            ? null
            : $"\nВнимание: единицы чертежа (INSUNITS) — {db.Insunits}. Simple Road считает 1 единицу = 1 м.";
}
