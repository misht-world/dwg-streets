namespace DwgStreets.Core.Model;

/// <summary>
/// Участок оси со своим шаблоном поперечника: пикеты [<see cref="From"/>, <see cref="To"/>].
/// Отгоны — внутри участка: в начале (<see cref="TransitionIn"/>) от предыдущего поперечника к шаблону участка,
/// в конце (<see cref="TransitionOut"/>) обратно к основному. Если следующий участок начинается вплотную,
/// отгон в конце не делается — переход задаёт отгон в начале следующего участка. Отгон 0 — скачок ширины.
/// </summary>
public sealed record Region(double From, double To, RoadTemplate Template, double TransitionIn = 0, double TransitionOut = 0);
