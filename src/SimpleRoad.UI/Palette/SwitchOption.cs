using System;
using System.Collections.Generic;
using System.Linq;
using SimpleRoad.UI.Mvvm;

namespace SimpleRoad.UI.Palette;

/// <summary>
/// Вариант переключателя (все варианты видны сразу, выбран один) — вместо выпадающего списка
/// (docs/palette-plan.md, П3).
/// </summary>
public sealed class SwitchOption : Observable
{
    private readonly int _index;
    private readonly Func<int> _current;
    private readonly Action<int> _select;

    private SwitchOption(string label, string tip, int index, Func<int> current, Action<int> select)
    {
        Label = label;
        Tip = tip;
        _index = index;
        _current = current;
        _select = select;
    }

    public string Label { get; }

    public string Tip { get; }

    /// <summary>Выбран; щелчок по выбранному ничего не меняет.</summary>
    public bool IsSelected
    {
        get => _current() == _index;
        set
        {
            if (value && !IsSelected)
            {
                _select(_index);
            }

            Raise(nameof(IsSelected));
        }
    }

    /// <summary>Значение сменилось снаружи — обновить отметку.</summary>
    public void Refresh() => Raise(nameof(IsSelected));

    /// <summary>Варианты по порядку: подписи и подсказки; выбранный — <paramref name="current"/>.</summary>
    public static IReadOnlyList<SwitchOption> List(IReadOnlyList<(string Label, string Tip)> options, Func<int> current, Action<int> select) =>
        options.Select((o, i) => new SwitchOption(o.Label, o.Tip, i, current, select)).ToList();
}
