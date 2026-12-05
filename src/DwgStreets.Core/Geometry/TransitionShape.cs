namespace DwgStreets.Core.Geometry;

/// <summary>Форма отгона — участка, где ширина (смещение границы) меняется по длине.</summary>
public enum TransitionShape
{
    /// <summary>Прямая (линейное изменение смещения).</summary>
    Linear,

    /// <summary>S-кривая из двух сопряжённых дуг одного радиуса, касательная к оси на концах.</summary>
    TwoArcs,
}

/// <summary>Отгон [<see cref="From"/>, <see cref="To"/>] (расстояния от начала оси), который скругляется радиусом <see cref="Radius"/>.</summary>
public sealed record RoundedRamp(double From, double To, double Radius);
