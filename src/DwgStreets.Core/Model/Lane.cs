namespace DwgStreets.Core.Model;

/// <summary>Полоса движения проезжей части.</summary>
public sealed record Lane(double Width, LaneUsage Usage = LaneUsage.General)
{
    /// <summary>Ширина выделенной полосы ОТ по умолчанию, м (пользователь, 2026-12-07).</summary>
    public const double BusWidth = 3.75;
}
