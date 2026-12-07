using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using SimpleRoad.Core.Model;
using SimpleRoad.UI.Mvvm;

namespace SimpleRoad.UI.Palette;

/// <summary>Полоса проезжей части в редакторе.</summary>
public sealed class LaneViewModel : Observable
{
    private double _width;
    private LaneUsage _usage;

    public LaneViewModel(Lane lane)
    {
        _width = lane.Width;
        _usage = lane.Usage;
    }

    public double Width
    {
        get => _width;
        set => Set(ref _width, value);
    }

    /// <summary>Назначение; выделенная полоса ОТ уже 3,75 м — становится 3,75 м (пользователь, 2026-12-07).</summary>
    public LaneUsage Usage
    {
        get => _usage;
        set
        {
            if (Set(ref _usage, value) && value == LaneUsage.BusDedicated && Width < Lane.BusWidth)
            {
                Width = Lane.BusWidth;
            }
        }
    }

    public Lane ToModel() => new(Width, Usage);
}

/// <summary>Элемент шаблона в редакторе.</summary>
public sealed class ElementViewModel : Observable
{
    private ElementType _type;
    private double _width;
    private bool _bidirectional;
    private double _trackSpacing;

    public ElementViewModel(TemplateElement element)
    {
        _type = element.Type;
        _width = element.Type == ElementType.Carriageway ? 0 : element.Width;
        _bidirectional = element.Bidirectional;
        _trackSpacing = element.TrackSpacing;
        Lanes = new ObservableCollection<LaneViewModel>(element.Lanes.Select(l => new LaneViewModel(l)));
        Lanes.CollectionChanged += OnLanesChanged;
        foreach (var lane in Lanes)
        {
            lane.PropertyChanged += OnLaneChanged;
        }
    }

    /// <summary>Любое изменение элемента или его полос.</summary>
    public event EventHandler? Changed;

    public ObservableCollection<LaneViewModel> Lanes { get; }

    public ElementType Type
    {
        get => _type;
        set
        {
            if (!Set(ref _type, value))
            {
                return;
            }

            // Смена типа: проезжей части нужна хотя бы одна полоса, прочим — ширина.
            if (value == ElementType.Carriageway && Lanes.Count == 0)
            {
                Lanes.Add(new LaneViewModel(new Lane(_width > 0 ? _width : 3.5)));
            }
            else if (value != ElementType.Carriageway && !(_width > 0))
            {
                Width = Math.Max(Lanes.Sum(l => l.Width), 1);
            }

            // Трамвай: два пути с расстоянием между осями по умолчанию, если полотно позволяет.
            if (value == ElementType.TramBed && !(_trackSpacing > 0) && _width > TemplateElement.TramTrackSpacing)
            {
                TrackSpacing = TemplateElement.TramTrackSpacing;
            }

            Raise(nameof(IsCarriageway));
            Raise(nameof(HasWidth));
            Raise(nameof(IsBike));
            Raise(nameof(IsTram));
            OnChanged();
        }
    }

    public double Width
    {
        get => _width;
        set
        {
            if (Set(ref _width, value))
            {
                OnChanged();
            }
        }
    }

    public bool Bidirectional
    {
        get => _bidirectional;
        set
        {
            if (Set(ref _bidirectional, value))
            {
                OnChanged();
            }
        }
    }

    public double TrackSpacing
    {
        get => _trackSpacing;
        set
        {
            if (Set(ref _trackSpacing, value))
            {
                OnChanged();
            }
        }
    }

    public bool IsCarriageway => Type == ElementType.Carriageway;

    public bool HasWidth => !IsCarriageway;

    public bool IsBike => Type == ElementType.Bike;

    public bool IsTram => Type == ElementType.TramBed;

    public double TotalWidth => IsCarriageway ? Lanes.Sum(l => l.Width) : Width;

    /// <summary>Строка списка: «Проезжая часть · 2 пол. · 7 м».</summary>
    public string Title => IsCarriageway
        ? string.Format(CultureInfo.InvariantCulture, "{0} · {1} пол. · {2:0.##} м", Labels.Of(Type), Lanes.Count, TotalWidth)
        : string.Format(CultureInfo.InvariantCulture, "{0} · {1:0.##} м", Labels.Of(Type), TotalWidth);

    public string Color => Labels.ColorOf(Type);

    public TemplateElement ToModel() => new(
        Type,
        IsCarriageway ? 0 : Width,
        IsCarriageway ? Lanes.Select(l => l.ToModel()).ToArray() : null,
        IsBike && Bidirectional,
        IsTram ? TrackSpacing : 0);

    public void AddLane() => Lanes.Add(new LaneViewModel(new Lane(Lanes.LastOrDefault()?.Width ?? 3.5)));

    private void OnLanesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (LaneViewModel lane in e.NewItems ?? Array.Empty<LaneViewModel>())
        {
            lane.PropertyChanged += OnLaneChanged;
        }

        OnChanged();
    }

    private void OnLaneChanged(object? sender, PropertyChangedEventArgs e) => OnChanged();

    private void OnChanged()
    {
        Raise(nameof(TotalWidth));
        Raise(nameof(Title));
        Raise(nameof(Color));
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
