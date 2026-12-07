using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Model;
using SimpleRoad.Core.Serialization;
using SimpleRoad.UI.Mvvm;

namespace SimpleRoad.UI.Palette;

/// <summary>Плитка шаблона: схема поперечника, имя, отметка «по умолчанию».</summary>
public sealed record TemplateTile(RoadTemplate Template, string Section, IReadOnlyList<PreviewItem> Preview, bool IsDefault)
{
    /// <summary>Ширина схемы на плитке, px.</summary>
    public const double PreviewWidth = 136;

    public string Name => Template.Name;

    public string Tip => string.Format(CultureInfo.InvariantCulture, "{0} — {1:0.##} м\nЩелчок — применить к линиям", Template.Name, Template.TotalWidth);

    public string DefaultTip => IsDefault ? "Шаблон по умолчанию для SR_STREET" : "Сделать шаблоном по умолчанию для SR_STREET";
}

/// <summary>Раздел библиотеки в палитре.</summary>
public sealed record SectionView(string Name, IReadOnlyList<TemplateTile> Tiles)
{
    public bool IsEmpty => Tiles.Count == 0;
}

/// <summary>
/// Палитра: выбранная улица (название, поперечник, «Изменить поперечник…») и библиотека шаблонов по разделам.
/// Щелчок по плитке — шаблон к линиям; ☆ на плитке — шаблон по умолчанию для SR_STREET.
/// </summary>
public sealed class PaletteViewModel : Observable
{
    /// <summary>Ширина схемы поперечника улицы, px.</summary>
    public const double PreviewWidth = 300;

    private readonly IPaletteHost _host;
    private IReadOnlyList<TemplateSection> _library = Array.Empty<TemplateSection>();
    private string? _defaultId;
    private Street? _street;
    private string _axisInfo = "Улица не выбрана";
    private string _roadName = string.Empty;
    private string _status = string.Empty;
    private ElementPropertiesViewModel? _element;

    public PaletteViewModel(IPaletteHost host)
    {
        _host = host;
        PickRoadCommand = new RelayCommand(_ => _host.RequestPickRoad());
        ApplyTileCommand = new RelayCommand(p => ApplyTile(p as TemplateTile), p => p is TemplateTile);
        SetDefaultCommand = new RelayCommand(p => SetDefault(p as TemplateTile), p => p is TemplateTile { IsDefault: false });
        EditTileCommand = new RelayCommand(p => EditTile(p as TemplateTile), p => p is TemplateTile);
        DuplicateTileCommand = new RelayCommand(p => DuplicateTile(p as TemplateTile), p => p is TemplateTile);
        EditStreetCommand = new RelayCommand(_ => EditStreet(), _ => _street is not null);
        RefreshLibraryCommand = new RelayCommand(_ => RefreshLibrary());
        AddElementCommand = new RelayCommand(p => AddElement(p as ElementTile), p => p is ElementTile);

        _defaultId = _host.LoadDefaultTemplateId();
        RefreshLibrary();
    }

    public ObservableCollection<SectionView> Sections { get; } = new();

    public ObservableCollection<PreviewItem> StreetPreview { get; } = new();

    /// <summary>Шаблоны элементов: доп. полоса, карман.</summary>
    public ObservableCollection<ElementTile> ElementTiles { get; } = new();

    /// <summary>Элемент, ось которого выбрана; <c>null</c> — выбрана основная ось.</summary>
    public ElementPropertiesViewModel? Element
    {
        get => _element;
        private set
        {
            Set(ref _element, value);
            Raise(nameof(HasElement));
        }
    }

    public bool HasElement => _element is not null;

    public RelayCommand AddElementCommand { get; }

    public RelayCommand PickRoadCommand { get; }

    public RelayCommand ApplyTileCommand { get; }

    public RelayCommand SetDefaultCommand { get; }

    public RelayCommand EditTileCommand { get; }

    public RelayCommand DuplicateTileCommand { get; }

    public RelayCommand EditStreetCommand { get; }

    public RelayCommand RefreshLibraryCommand { get; }

    public bool HasStreet => _street is not null;

    public string AxisInfo
    {
        get => _axisInfo;
        private set => Set(ref _axisInfo, value);
    }

    /// <summary>Название улицы; изменение сразу записывается в чертёж.</summary>
    public string RoadName
    {
        get => _roadName;
        set
        {
            var name = value.Trim();
            if (_street is null || name.Length == 0 || name == _street.Name)
            {
                Raise(nameof(RoadName));
                return;
            }

            _roadName = name;
            _street = _street with { Name = name };
            _host.RequestApply(name, _street.Template);
            Raise(nameof(RoadName));
        }
    }

    public string StreetTemplateInfo => _street is null
        ? string.Empty
        : string.Format(CultureInfo.InvariantCulture, "{0} · {1:0.##} м", _street.Template.Name, _street.Template.TotalWidth);

    public string Status
    {
        get => _status;
        set => Set(ref _status, value);
    }

    private bool _taperFirst = true;

    private bool _taperSecond = true;

    /// <summary>Доп. полоса: отгон у первой точки (начало). У оси другой улицы или проезда отгона нет и так.</summary>
    public bool TaperFirst
    {
        get => _taperFirst;
        set => Set(ref _taperFirst, value);
    }

    /// <summary>Доп. полоса: отгон (возврат) у второй точки (конец).</summary>
    public bool TaperSecond
    {
        get => _taperSecond;
        set => Set(ref _taperSecond, value);
    }

    /// <summary>
    /// Улица выбрана в чертеже (или <c>null</c>, если на линии нет улицы). <paramref name="elementId"/> — выбрана ось
    /// этого элемента: в палитре показываются его свойства.
    /// </summary>
    public void LoadRoad(string axisInfo, Street? street, string? elementId = null, IReadOnlyList<LaneArrow>? lanes = null)
    {
        _street = street;
        var element = street?.Elements.FirstOrDefault(e => e.Id == elementId);
        Element = element is null ? null : new ElementPropertiesViewModel(_host, element, m => Status = m, lanes);
        _roadName = street?.Name ?? string.Empty;
        AxisInfo = street is null ? axisInfo + " — не улица" : axisInfo;
        StreetPreview.Clear();
        if (street is not null)
        {
            foreach (var item in PreviewItem.Of(street.Template, PreviewWidth))
            {
                StreetPreview.Add(item);
            }
        }

        Status = street is null ? "Щёлкните шаблон в библиотеке и выберите эту линию — она станет улицей." : string.Empty;
        Raise(nameof(HasStreet));
        Raise(nameof(RoadName));
        Raise(nameof(StreetTemplateInfo));
    }

    public void RefreshLibrary()
    {
        var (elements, elementErrors) = _host.LoadElements();
        ElementTiles.Clear();
        foreach (var t in elements)
        {
            ElementTiles.Add(new ElementTile(t));
        }

        var (sections, libraryErrors) = _host.LoadLibrary();
        var errors = libraryErrors.Concat(elementErrors).ToList();
        _library = sections;
        var defaultId = _defaultId ?? sections.SelectMany(s => s.Templates).FirstOrDefault()?.Id;
        Sections.Clear();
        foreach (var s in sections)
        {
            Sections.Add(new SectionView(
                s.Name,
                s.Templates.Select(t => new TemplateTile(t, s.Name, PreviewItem.Of(t, TemplateTile.PreviewWidth), t.Id == defaultId)).ToList()));
        }

        Status = errors.Count > 0 ? "Не прочитаны: " + string.Join("; ", errors) : Status;
    }

    private void ApplyTile(TemplateTile? tile)
    {
        if (tile is not null)
        {
            Status = $"«{tile.Name}»: выберите линии в чертеже.";
            _host.RequestApplyToLines(tile.Template, tile.Section);
        }
    }

    private void AddElement(ElementTile? tile)
    {
        if (tile is not null)
        {
            Status = tile.Template.Kind switch
            {
                AttachKind.ExtraLane => $"«{tile.Name}»: щёлкните у кромки проезжей части начало, затем конец (на оси другой улицы или проезда — без отгона).",
                AttachKind.SideRoad => $"«{tile.Name}»: щёлкните у кромки проезжей части начало съезда, затем конец въезда.",
                AttachKind.Platform => $"«{tile.Name}»: щёлкните у кромки начало площадки (в кармане — в нём).",
                AttachKind.TramPlatform => $"«{tile.Name}»: щёлкните на трамвайном полотне со стороны платформы её начало — проезжая часть отогнётся.",
                AttachKind.Stop => $"«{tile.Name}»: щёлкните у кромки проезжей части начало заезда — карман и площадка встанут вместе.",
                AttachKind.Driveway => $"«{tile.Name}»: щёлкните у кромки место въезда, затем конец или «Граница».",
                AttachKind.CrossSidewalk or AttachKind.BikeCrossing => $"«{tile.Name}»: щёлкните начало и конец оси поперёк улицы.",
                AttachKind.Arrows => $"«{tile.Name}»: щёлкните начало и конец линии поперёк полос — на каждой встанет стрелка.",
                _ => $"«{tile.Name}»: щёлкните у кромки проезжей части начало заезда.",
            };
            if (tile.Template.Kind == AttachKind.ExtraLane)
            {
                _host.RequestAddElement(tile.Template, TaperFirst, TaperSecond);
            }
            else
            {
                _host.RequestAddElement(tile.Template);
            }
        }
    }

    private void SetDefault(TemplateTile? tile)
    {
        if (tile is null)
        {
            return;
        }

        try
        {
            _host.SaveDefaultTemplate(tile.Template.Id);
            _defaultId = tile.Template.Id;
            RefreshLibrary();
            Status = $"«{tile.Name}» — шаблон по умолчанию для новых улиц (SR_STREET).";
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            Status = "Не удалось сохранить: " + ex.Message;
        }
    }

    private void EditTile(TemplateTile? tile)
    {
        if (tile is not null)
        {
            _host.ShowEditor(new TemplateEditorViewModel(_host, tile.Template, _library, tile.Section, onSaved: RefreshLibrary));
        }
    }

    /// <summary>
    /// Копия шаблона в том же разделе (сразу сохраняется в пользовательскую библиотеку) и окно её изменения.
    /// </summary>
    private void DuplicateTile(TemplateTile? tile)
    {
        var section = _library.FirstOrDefault(s => s.Name == tile?.Section && s.Folder.Length > 0);
        if (tile is null || section is null)
        {
            return;
        }

        var all = _library.SelectMany(s => s.Templates).ToList();
        var copy = Copy(tile.Template, all);
        try
        {
            _host.SaveToLibrary(copy, section.Folder);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            Status = "Не удалось сохранить копию: " + ex.Message;
            return;
        }

        RefreshLibrary();
        Status = $"Создан «{copy.Name}» в разделе «{section.Name}».";
        _host.ShowEditor(new TemplateEditorViewModel(_host, copy, _library, section.Name, onSaved: RefreshLibrary));
    }

    /// <summary>Копия шаблона с незанятыми именем («… (копия)», «… (копия 2)») и id.</summary>
    public static RoadTemplate Copy(RoadTemplate template, IReadOnlyCollection<RoadTemplate> existing)
    {
        var names = new HashSet<string>(existing.Select(t => t.Name), StringComparer.CurrentCultureIgnoreCase);
        var ids = new HashSet<string>(existing.Select(t => t.Id), StringComparer.Ordinal);
        for (var n = 1; ; n++)
        {
            var name = n == 1 ? $"{template.Name} (копия)" : $"{template.Name} (копия {n})";
            var id = TemplateLibrary.IdFromName(name);
            if (!names.Contains(name) && !ids.Contains(id))
            {
                return template with { Id = id, Name = name };
            }
        }
    }

    private void EditStreet()
    {
        if (_street is not null)
        {
            _host.ShowEditor(new TemplateEditorViewModel(_host, _street.Template, _library, _street.CategoryId, _street.Name, RefreshLibrary));
        }
    }
}
