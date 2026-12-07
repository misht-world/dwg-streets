using System;

namespace SimpleRoad.Core.Geometry;

/// <summary>Геометрическая операция невозможна (вырождение, разрыв, неподдерживаемый случай).</summary>
public sealed class GeometryException : Exception
{
    public GeometryException(string message)
        : base(message)
    {
    }
}
