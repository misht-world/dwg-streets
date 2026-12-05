namespace DwgStreets.Core.Model;

/// <summary>Полоса движения проезжей части.</summary>
public sealed record Lane(double Width, LaneUsage Usage = LaneUsage.General);
