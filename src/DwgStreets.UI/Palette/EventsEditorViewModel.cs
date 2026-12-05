using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using DwgStreets.Core.Model;
using DwgStreets.UI.Mvvm;

namespace DwgStreets.UI.Palette;

/// <summary>
/// Вкладка «Участки и события»: список участков и событий выбранной дороги, правка полей, удаление.
/// С флажком «Сразу перестраивать» каждая правка поля без ошибок сразу уходит в чертёж.
/// </summary>
public sealed class EventsEditorViewModel : Observable
{
    private readonly IPaletteHost _host;
    private Road? _road;
    private string _axisInfo = "Ось не выбрана";
    private EventItemViewModel? _selected;
    private bool _isDirty;
    private bool _autoApply = true;
    private string _status = string.Empty;

    public EventsEditorViewModel(IPaletteHost host)
    {
        _host = host;
        PickRoadCommand = new RelayCommand(_ => _host.RequestPickRoad());
        ApplyCommand = new RelayCommand(_ => Apply(), _ => HasRoad && IsDirty && !HasErrors);
        DeleteCommand = new RelayCommand(_ => Delete(), _ => Selected is not null);
        RevertCommand = new RelayCommand(_ => Load(_axisInfo, _road), _ => IsDirty);
        ShowCommand = new RelayCommand(_ => Show(), _ => Selected?.Extent is not null);
    }

    public ObservableCollection<EventItemViewModel> Items { get; } = new();

    public RelayCommand PickRoadCommand { get; }

    public RelayCommand ApplyCommand { get; }

    public RelayCommand DeleteCommand { get; }

    public RelayCommand RevertCommand { get; }

    public RelayCommand ShowCommand { get; }

    public string AxisInfo
    {
        get => _axisInfo;
        private set => Set(ref _axisInfo, value);
    }

    public bool HasRoad => _road is not null;

    public string RoadTitle => _road is null ? "На оси нет дороги — сначала SF_ROAD или вкладка «Шаблон»." : "«" + _road.Name + "»";

    public EventItemViewModel? Selected
    {
        get => _selected;
        set => Set(ref _selected, value);
    }

    public bool IsDirty
    {
        get => _isDirty;
        private set => Set(ref _isDirty, value);
    }

    /// <summary>Сразу перестраивать после правки поля.</summary>
    public bool AutoApply
    {
        get => _autoApply;
        set => Set(ref _autoApply, value);
    }

    public bool HasErrors => Items.Any(i => i.HasErrors);

    public string Status
    {
        get => _status;
        private set => Set(ref _status, value);
    }

    public string Empty => Items.Count == 0 && HasRoad ? "Участков и событий нет. Добавляются кнопками ленты (Участок, Уширение, Остановка…)." : string.Empty;

    /// <summary>Загрузить дорогу (или сбросить список, если на оси дороги нет).</summary>
    public void Load(string axisInfo, Road? road)
    {
        AxisInfo = axisInfo;
        _road = road;
        var selectedIndex = _selected is null ? -1 : Items.IndexOf(_selected);
        Items.Clear();
        if (road is not null)
        {
            foreach (var item in road.Regions.Select(EventItemViewModel.From)
                         .Concat(road.Events.Select(EventItemViewModel.From))
                         .OrderBy(i => i.Extent?.From ?? 0))
            {
                item.Changed += (_, _) => OnItemChanged();
                Items.Add(item);
            }
        }

        Selected = selectedIndex >= 0 && selectedIndex < Items.Count ? Items[selectedIndex] : Items.FirstOrDefault();
        IsDirty = false;
        Raise(nameof(HasRoad));
        Raise(nameof(RoadTitle));
        Raise(nameof(Empty));
        Raise(nameof(HasErrors));
    }

    /// <summary>Отметка после записи в чертёж.</summary>
    public void MarkApplied(Road road, string message)
    {
        _road = road;
        IsDirty = false;
        Status = message;
    }

    private void OnItemChanged()
    {
        IsDirty = true;
        Raise(nameof(HasErrors));
        if (HasErrors)
        {
            Status = "Исправьте поля, отмеченные красным.";
            return;
        }

        if (AutoApply)
        {
            Apply();
        }
    }

    private void Delete()
    {
        if (Selected is not { } item)
        {
            return;
        }

        var index = Items.IndexOf(item);
        Items.Remove(item);
        Selected = Items.Count == 0 ? null : Items[System.Math.Min(index, Items.Count - 1)];
        IsDirty = true;
        Raise(nameof(Empty));
        Raise(nameof(HasErrors));
        if (AutoApply && !HasErrors)
        {
            Apply();
        }
    }

    private void Apply()
    {
        if (_road is null || HasErrors)
        {
            return;
        }

        var models = Items.Select(i => i.ToModel()).ToList();
        _host.RequestApplyEvents(models.OfType<Region>().OrderBy(r => r.From).ToList(), models.OfType<RoadEvent>().ToList());
        Status = "Применяется…";
    }

    private void Show()
    {
        if (Selected?.Extent is { } e)
        {
            _host.RequestShow(e.From, e.To);
        }
    }
}
