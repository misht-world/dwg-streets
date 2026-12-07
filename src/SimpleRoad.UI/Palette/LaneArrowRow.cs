using System;
using System.Windows.Input;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Model;
using SimpleRoad.UI.Mvvm;

namespace SimpleRoad.UI.Palette;

/// <summary>
/// Строка палитры «Стрелки»: полоса и её манёвры галочками. Галочка — манёвры полосы вручную; «Авто» — снова по
/// перекрёстку впереди. Все галочки сняты — стрелки на полосе нет.
/// </summary>
public sealed class LaneArrowRow : Observable
{
    private readonly Action<Side, int, Maneuver?> _apply;
    private readonly Maneuver _auto;
    private Maneuver? _manual;

    public LaneArrowRow(LaneArrow lane, bool bothSides, Action<Side, int, Maneuver?> apply)
    {
        Side = lane.Side;
        Index = lane.Index;
        _auto = lane.Auto;
        _manual = lane.Manual;
        _apply = apply;
        var what = lane.Bike ? (lane.Reverse ? "Вело встречн." : "Вело") : $"{lane.Index + 1}";
        Name = bothSides ? $"{(lane.Side == Side.Left ? "Слева" : "Справа")} {what}" : lane.Bike ? what : $"Полоса {what}";
        AutoCommand = new RelayCommand(_ => SetManual(null), _ => IsManual);
    }

    public Side Side { get; }

    /// <summary>Номер полосы от основной оси (0 — левая по ходу).</summary>
    public int Index { get; }

    public string Name { get; }

    public bool IsManual => _manual is not null;

    /// <summary>«авто» или «вручную».</summary>
    public string State => IsManual ? "вручную" : "авто";

    public ICommand AutoCommand { get; }

    public bool Straight { get => Has(Maneuver.Straight); set => Toggle(Maneuver.Straight, value); }

    public bool Left { get => Has(Maneuver.Left); set => Toggle(Maneuver.Left, value); }

    public bool Right { get => Has(Maneuver.Right); set => Toggle(Maneuver.Right, value); }

    public bool SlightLeft { get => Has(Maneuver.SlightLeft); set => Toggle(Maneuver.SlightLeft, value); }

    public bool SlightRight { get => Has(Maneuver.SlightRight); set => Toggle(Maneuver.SlightRight, value); }

    public bool UTurn { get => Has(Maneuver.UTurn); set => Toggle(Maneuver.UTurn, value); }

    /// <summary>Что рисуется на полосе.</summary>
    public Maneuver Kinds => _manual ?? _auto;

    private bool Has(Maneuver m) => (Kinds & m) != 0;

    private void Toggle(Maneuver m, bool on)
    {
        if (on == Has(m))
        {
            return;
        }

        SetManual(on ? Kinds | m : Kinds & ~m);
    }

    private void SetManual(Maneuver? kinds)
    {
        _manual = kinds;
        _apply(Side, Index, kinds);
        foreach (var name in new[] { nameof(Straight), nameof(Left), nameof(Right), nameof(SlightLeft), nameof(SlightRight), nameof(UTurn), nameof(IsManual), nameof(State) })
        {
            Raise(name);
        }

        CommandManager.InvalidateRequerySuggested();
    }
}
