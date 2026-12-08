using System.Linq;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Model;
using SimpleRoad.UI.Palette;
using Xunit;

namespace SimpleRoad.UI.Tests;

public class PaletteViewModelTests
{
    [Fact]
    public void LibraryBySectionsWithDefaultMarked()
    {
        var host = new FakeHost { DefaultId = "two" };
        var vm = new PaletteViewModel(host);
        Assert.Equal(new[] { "Магистральные", "Местные", "Проезды" }, vm.Sections.Select(s => s.Name));
        Assert.True(vm.Sections[2].IsEmpty);
        Assert.False(vm.Sections[0].Tiles[0].IsDefault);
        Assert.True(vm.Sections[1].Tiles[0].IsDefault);
        Assert.Equal(TemplateTile.PreviewWidth, vm.Sections[0].Tiles[0].Preview.Sum(p => p.Width), 6);
        Assert.False(vm.HasStreet);
    }

    [Fact]
    public void DefaultIsFirstTemplateWhenNotSet()
    {
        var vm = new PaletteViewModel(new FakeHost());
        Assert.True(vm.Sections[0].Tiles[0].IsDefault);
    }

    [Fact]
    public void TileAppliesToLinesWithItsSection()
    {
        var host = new FakeHost();
        var vm = new PaletteViewModel(host);
        vm.ApplyTileCommand.Execute(vm.Sections[1].Tiles[0]);
        Assert.Equal("two", host.AppliedToLines!.Value.Template.Id);
        Assert.Equal("Местные", host.AppliedToLines.Value.Section);
        Assert.Contains("выберите линии", vm.Status);
    }

    [Fact]
    public void StarSetsDefault()
    {
        var host = new FakeHost();
        var vm = new PaletteViewModel(host);
        var tile = vm.Sections[1].Tiles[0];
        Assert.True(vm.SetDefaultCommand.CanExecute(tile));
        vm.SetDefaultCommand.Execute(tile);
        Assert.Equal("two", host.DefaultId);
        Assert.True(vm.Sections[1].Tiles[0].IsDefault);
        Assert.False(vm.Sections[0].Tiles[0].IsDefault);
        Assert.False(vm.SetDefaultCommand.CanExecute(vm.Sections[1].Tiles[0]));
        Assert.Contains("по умолчанию", vm.Status);
    }

    [Fact]
    public void StreetIsShownRenamedAndEdited()
    {
        var host = new FakeHost();
        var vm = new PaletteViewModel(host);
        var street = StreetTemplates.NewStreet("s", "ул. Новая", host.Templates[1]) with { CategoryId = "Магистральные" };
        vm.LoadRoad("Ось 2A3F · 142.8 м", street);
        Assert.True(vm.HasStreet);
        Assert.Equal("ул. Новая", vm.RoadName);
        Assert.Contains("Четыре полосы", vm.StreetTemplateInfo);
        var section = vm.CrossSection!;
        Assert.True(section.IsStreet);
        Assert.NotEmpty(section.Bands);

        vm.RoadName = "ул. Старая";
        Assert.Equal("ул. Старая", host.Applied!.Value.Name);
        Assert.True(host.Templates[1].SameAs(host.Applied.Value.Template));
        Assert.Equal("ул. Старая", section.StreetName);

        // Правка в разрезе — сразу на улицу, под новым названием.
        section.Left[1].Lanes[0].Width = 3.25;
        Assert.Equal(("ул. Старая", 3.25), (host.Applied.Value.Name, host.Applied.Value.Template.Left[1].Lanes[0].Width));

        // Улица перечитана после применения — тот же разрез (выбор на месте); другая улица — свой разрез.
        section.SelectBand(section.Bands.First(b => b.Side == Side.Right && b.Index == 3));
        vm.LoadRoad("Ось 2A3F", street with { Name = "ул. Старая", Template = host.Applied.Value.Template });
        Assert.Same(section, vm.CrossSection);
        Assert.Same(section.Left[3], section.Selected);
        vm.LoadRoad("Ось 77", StreetTemplates.NewStreet("s2", "пр. Мира", host.Templates[0]));
        Assert.NotSame(section, vm.CrossSection);
        Assert.Equal("пр. Мира", vm.CrossSection!.StreetName);
    }

    [Fact]
    public void UndoInTheDrawingReloadsTheSectionKeepingTheSelection()
    {
        var host = new FakeHost();
        var vm = new PaletteViewModel(host);
        var street = StreetTemplates.NewStreet("s", "ул. Новая", host.Templates[1]);
        vm.LoadRoad("Ось", street);
        var section = vm.CrossSection!;
        section.Selected = section.Left[2];
        section.Left[2].Width = 4;
        Assert.Equal(1, host.ApplyCount);

        // Undo в чертеже: улица снова со старым поперечником — разрез тоже, выбран тот же газон.
        vm.LoadRoad("Ось", street);
        Assert.Equal(3, section.Left[2].Width);
        Assert.Same(section.Left[2], section.Selected);
        Assert.Equal(1, host.ApplyCount);
    }

    [Fact]
    public void StreetCrossSectionGoesToTheLibraryAsANewTemplate()
    {
        var host = new FakeHost();
        var vm = new PaletteViewModel(host);
        vm.LoadRoad("Ось", StreetTemplates.NewStreet("s", "ул. Новая", host.Templates[1]) with { CategoryId = "Магистральные" });
        vm.CrossSection!.Left[0].Width = 3;
        vm.SaveStreetAsTemplateCommand.Execute(null);

        // Режим шаблона: копия ещё не сохранена, улица больше не меняется.
        Assert.Equal(PaletteMode.Template, vm.Mode);
        var template = vm.CrossSection!;
        Assert.False(template.IsStreet);
        Assert.Equal("Четыре полосы (копия)", template.TemplateName);
        Assert.Equal("Магистральные", template.Section!.Name);
        Assert.True(template.IsDirty);
        Assert.Contains("«Сохранить»", vm.Hint);
        var applied = host.ApplyCount;
        template.Left[0].Width = 2.5;
        Assert.Equal(applied, host.ApplyCount);

        template.SaveTemplateCommand.Execute(null);
        var (saved, folder) = Assert.Single(host.Saved);
        Assert.Equal(("Четыре полосы (копия)", 2.5, "1 Магистральные"), (saved.Name, saved.Left[0].Width, folder));
        Assert.False(template.IsDirty);
        Assert.Contains("сохранён", vm.Hint);

        // «‹ Шаблоны» — снова улица.
        vm.CloseTemplateCommand.Execute(null);
        Assert.Equal(PaletteMode.Street, vm.Mode);
        Assert.True(vm.CrossSection!.IsStreet);
    }

    [Fact]
    public void UnsavedTemplateStaysOpenWhenSelectionChanges()
    {
        var host = new FakeHost();
        var vm = new PaletteViewModel(host);
        vm.EditTileCommand.Execute(vm.Sections[1].Tiles[0]);
        Assert.Equal(PaletteMode.Template, vm.Mode);

        // Не изменён — выбор улицы в чертеже закрывает шаблон.
        var street = StreetTemplates.NewStreet("s", "ул. Новая", host.Templates[1]);
        vm.LoadRoad("Ось", street);
        Assert.Equal(PaletteMode.Street, vm.Mode);

        // Изменён — остаётся открытым, пока не сохранят или не закроют.
        vm.EditTileCommand.Execute(vm.Sections[1].Tiles[0]);
        vm.CrossSection!.Left[1].Width = 2.5;
        vm.ClearSelection();
        Assert.Equal(PaletteMode.Template, vm.Mode);
        vm.CloseTemplateCommand.Execute(null);
        Assert.Equal(PaletteMode.Library, vm.Mode);
    }

    [Fact]
    public void PaletteShowsWhatIsSelected()
    {
        // Ничего не выбрано — библиотека раскрыта, подсказка — что делать.
        var host = new FakeHost();
        var vm = new PaletteViewModel(host);
        Assert.Equal(PaletteMode.Library, vm.Mode);
        Assert.True(vm.LibraryExpanded);
        Assert.Contains("Выберите ось улицы", vm.Hint);

        // Улица — библиотека свёрнута вниз.
        var street = StreetTemplates.NewStreet("s", "ул. Новая", host.Templates[1]);
        var lane = host.Elements[0].Create(street, Side.Right, 200, 50, 150);
        street = street with { Elements = street.Elements.Append(lane).ToList() };
        vm.LoadRoad("Ось 2A3F", street);
        Assert.Equal(PaletteMode.Street, vm.Mode);
        Assert.False(vm.LibraryExpanded);
        Assert.Contains("Добавить", vm.Hint);

        // Сообщение о действии — вместо подсказки, пока не сброшено.
        vm.Status = "Щёлкните у кромки";
        Assert.Equal("Щёлкните у кромки", vm.Hint);
        vm.Status = string.Empty;
        Assert.Contains("Добавить", vm.Hint);

        // Ось элемента — путь «улица › элемент», назад — к улице (host помнит, что элемент больше не выбран).
        vm.LoadRoad("Ось 2A3F", street, lane.Id);
        Assert.Equal(PaletteMode.Element, vm.Mode);
        Assert.Contains("ручками", vm.Hint);
        vm.BackToStreetCommand.Execute(null);
        Assert.Equal(PaletteMode.Street, vm.Mode);
        Assert.Equal(1, host.StreetRequests);
        Assert.False(vm.BackToStreetCommand.CanExecute(null));

        // Выбор снят — снова библиотека, раскрытая.
        vm.ClearSelection();
        Assert.Equal(PaletteMode.Library, vm.Mode);
        Assert.False(vm.HasStreet);
        Assert.True(vm.LibraryExpanded);
    }

    [Fact]
    public void LibraryOpensTheDefaultSectionAndSearches()
    {
        var vm = new PaletteViewModel(new FakeHost { DefaultId = "two" });
        Assert.Equal(new[] { false, true, false }, vm.Sections.Select(s => s.IsExpanded));

        // Поиск — только разделы с найденным, раскрытые; без учёта регистра.
        vm.LibraryFilter = "четыре";
        var found = Assert.Single(vm.Sections);
        Assert.Equal("Магистральные", found.Name);
        Assert.True(found.IsExpanded);
        vm.LibraryFilter = "нет такого";
        Assert.Empty(vm.Sections);
        vm.LibraryFilter = string.Empty;
        Assert.Equal(3, vm.Sections.Count);
    }

    [Fact]
    public void LineWithoutStreet()
    {
        var host = new FakeHost();
        var vm = new PaletteViewModel(host);
        vm.LoadRoad("Ось 1F", null);
        Assert.False(vm.HasStreet);
        Assert.False(vm.SaveStreetAsTemplateCommand.CanExecute(null));
        Assert.Null(vm.CrossSection);
        Assert.Contains("не улица", vm.AxisInfo);
        Assert.Equal(PaletteMode.Library, vm.Mode);
        Assert.Contains("не улица", vm.Hint);
        vm.PickRoadCommand.Execute(null);
        Assert.Equal(1, host.PickRequests);
    }

    [Fact]
    public void EditTileOpensLibraryEditorAndRefreshesAfterSave()
    {
        var host = new FakeHost();
        var vm = new PaletteViewModel(host);
        vm.EditTileCommand.Execute(vm.Sections[1].Tiles[0]);
        Assert.Equal(PaletteMode.Template, vm.Mode);
        var editor = vm.CrossSection!;
        Assert.False(editor.IsStreet);
        Assert.Equal("Две полосы", editor.Title);
        editor.TemplateName = "Мой";
        editor.SaveTemplateCommand.Execute(null);
        Assert.Equal(new[] { "Две полосы", "Мой" }, vm.Sections[1].Tiles.Select(t => t.Name));
    }

    [Fact]
    public void DuplicateGoesToSameSectionAndOpensEditor()
    {
        var host = new FakeHost();
        var vm = new PaletteViewModel(host);
        vm.DuplicateTileCommand.Execute(vm.Sections[1].Tiles[0]);
        var (copy, folder) = Assert.Single(host.Saved);
        Assert.Equal("Две полосы (копия)", copy.Name);
        Assert.NotEqual("two", copy.Id);
        Assert.Equal("2 Местные", folder);
        Assert.True(copy.SameAs(host.Templates[0] with { Id = copy.Id, Name = copy.Name }));
        Assert.Equal(new[] { "Две полосы", "Две полосы (копия)" }, vm.Sections[1].Tiles.Select(t => t.Name));

        // Разрез копии: сохранение перезаписывает копию, а не оригинал.
        Assert.Equal(PaletteMode.Template, vm.Mode);
        Assert.Contains("Создан", vm.Hint);
        var editor = vm.CrossSection!;
        Assert.Equal(copy.Id, editor.TemplateId);
        Assert.Equal("Местные", editor.Section!.Name);

        // Вторая копия — со своим именем.
        vm.DuplicateTileCommand.Execute(vm.Sections[1].Tiles[0]);
        Assert.Equal("Две полосы (копия 2)", host.Saved[1].Template.Name);
    }

    [Fact]
    public void TilesAreGroupedAndUnfitOnesExplainWhy()
    {
        var host = new FakeHost();
        host.Elements.Add(new ElementTemplate("tram_platform", "Платформа трамвая", AttachKind.TramPlatform, 4, 0, 0, 20, NeighborMode.Displace, Justification.Center));
        var vm = new PaletteViewModel(host);
        Assert.Equal(new[] { "Полосы", "Остановки", "Переходы", "Въезд" }, vm.ElementGroups.Select(g => g.Name));
        Assert.Equal(new[] { "Площадка", "Платформа трамвая" }, vm.ElementGroups[1].Tiles.Select(t => t.Name));

        // Улица без трамвая: платформа приглушена, щелчок — причина в подсказке, вставки нет.
        vm.LoadRoad("Ось", StreetTemplates.NewStreet("s", "", host.Templates[1]));
        var platform = vm.ElementGroups[1].Tiles.Single(t => t.Name == "Платформа трамвая");
        Assert.False(platform.IsAvailable);
        Assert.Contains("трамвайного полотна", platform.ToolTipText);
        Assert.True(vm.ElementGroups[0].Tiles.All(t => t.IsAvailable));
        vm.AddElementCommand.Execute(platform);
        Assert.Null(host.Adding);
        Assert.Contains("трамвайного полотна", vm.Hint);
    }

    [Fact]
    public void ElementTileStartsAdding()
    {
        var host = new FakeHost();
        var vm = new PaletteViewModel(host);
        Assert.Equal(new[] { "Доп. полоса", "Карман", "Площадка", "Боковой проезд", "Въезд", "Поперечный тротуар" }, vm.ElementTiles.Select(t => t.Name));
        Assert.Contains("фаски 1 м", vm.ElementTiles[5].Tip);
        Assert.Contains("R 6 м", vm.ElementTiles[4].Tip);
        Assert.Contains("огибают", vm.ElementTiles[2].Tip);
        Assert.Contains("островок 3 м, отворот 35°", vm.ElementTiles[3].Tip);
        vm.AddElementCommand.Execute(vm.ElementTiles[3]);
        Assert.Contains("начало съезда, затем конец въезда", vm.Status);
        vm.AddElementCommand.Execute(vm.ElementTiles[1]);
        Assert.Equal("pocket", host.Adding!.Id);
        Assert.Contains("начало заезда", vm.Status);

        Assert.False(vm.HasAddOptions);

        // Доп. полоса: отгоны — в строке подсказки, пока идёт вставка; AutoCAD читает тот же объект при создании.
        vm.AddElementCommand.Execute(vm.ElementTiles[0]);
        Assert.True(vm.HasAddOptions);
        Assert.Same(vm.AddOptions, host.AddingOptions);
        vm.AddOptions!.TaperSecond = false;
        Assert.False(host.AddingOptions!.TaperSecond);
        Assert.Contains("без отгона", vm.Hint);

        // Вставка закончилась — параметры и сообщение убраны, подсказка — по режиму.
        vm.EndAction();
        Assert.False(vm.HasAddOptions);
        Assert.Equal(string.Empty, vm.Status);

        var street = StreetTemplates.NewStreet("s", "", new RoadTemplate("t", "t", new[] { TemplateElement.Carriageway(new Lane(3.5)) }));
        var road = host.Elements[3].Create(street, Side.Left, 200, 20, 180);
        vm.LoadRoad("Ось", street with { Elements = street.Elements.Append(road).ToList() }, road.Id);
        Assert.StartsWith("Боковой проезд", vm.Element!.Title);
        Assert.Equal("7", vm.Element.Width);

        // Въезд: углы и граница вместо оси и соседей.
        var dw = host.Elements[4].CreateCross(street, Side.Right, 50, 20, "B1");
        var withDw = street with { Elements = street.Elements.Append(dw).ToList() };
        vm.LoadRoad("Ось", withDw, dw.Id);
        Assert.True(vm.Element!.IsCross);
        Assert.False(vm.Element.IsLongitudinal);
        Assert.StartsWith("Въезд", vm.Element.Title);
        vm.Element.CornerIndex = 1;
        Assert.Equal(CornerKind.Cut, host.Edits[^1].Change(withDw).Elements.Single(e => e.Id == dw.Id).Cross!.Corners);
        Assert.True(vm.Element.HasBoundary);
        vm.Element.HasBoundary = false;
        Assert.Null(host.Edits[^1].Change(withDw).Elements.Single(e => e.Id == dw.Id).Cross!.Boundary);
        Assert.False(vm.Element.HasBoundary);

        // Поперечный тротуар: ни оси продольного элемента, ни углов; своя ось — край к началу / центр / край к концу.
        var path = new SimpleRoad.Core.Geometry.Path2(new SimpleRoad.Core.Geometry.Segment[] { new SimpleRoad.Core.Geometry.LineSeg(new(0, 0), new(200, 0)) });
        var cross = host.Elements[5].CreateCrossSidewalk(street, path, new(100, -15), new(100, 15));
        var withCross = street with { Elements = street.Elements.Append(cross).ToList() };
        vm.LoadRoad("Ось", withCross, cross.Id);
        Assert.StartsWith("Поперечный тротуар", vm.Element!.Title);
        Assert.False(vm.Element.IsDriveway);
        Assert.False(vm.Element.IsLongitudinal);
        Assert.True(vm.Element.IsCrossStrip);
        Assert.Equal(1, vm.Element.CrossAxisPosition);
        vm.Element.CrossAxisSegments[0].IsSelected = true;
        var edited = host.Edits[^1].Change(withCross).Elements.Single(e => e.Id == cross.Id);
        Assert.Equal((Justification.Left, cross.Cross), (edited.Justification, edited.Cross));
        Assert.Equal(0, vm.Element.CrossAxisPosition);
        Assert.Contains("по краю к началу улицы", vm.Status);
    }

    [Fact]
    public void PickedElementAxisShowsItsProperties()
    {
        var host = new FakeHost();
        var vm = new PaletteViewModel(host);
        var street = StreetTemplates.NewStreet("id", "ул. Новая", host.Templates[1]);
        var lane = host.Elements[0].Create(street, Side.Right, 200, 50, 150);
        street = street with { Elements = street.Elements.Append(lane).ToList() };

        vm.LoadRoad("Ось", street);
        Assert.False(vm.HasElement);

        vm.LoadRoad("Ось", street, lane.Id);
        var e = vm.Element!;
        Assert.Equal("Доп. полоса R3 · справа", e.Title);
        Assert.True(e.IsAttached);
        Assert.Equal((1, 0, "3.5"), (e.AxisPosition, e.NeighborIndex, e.Width));

        // Внешняя кромка справа — правая по ходу оси.
        e.AxisPosition = 2;
        var (id, change) = Assert.Single(host.Edits);
        Assert.Equal(lane.Id, id);
        Assert.Equal(Justification.Right, change(street).Elements.Single(x => x.Id == lane.Id).Justification);

        e.NeighborIndex = 1;
        Assert.Equal(NeighborMode.FillGreen, host.Edits[1].Change(street).Elements.Single(x => x.Id == lane.Id).Neighbors);

        e.Width = "3,25";
        Assert.Equal(3.25, ElementEdits.WidthOf(host.Edits[2].Change(street).Elements.Single(x => x.Id == lane.Id)));
        e.Width = "abc";
        Assert.Equal(3, host.Edits.Count);
        Assert.Equal("3.25", e.Width);

        // Площадка: соседи «огибать», заголовок.
        var platform = host.Elements[2].Create(street, Side.Right, 200, 60);
        var withPlatform = street with { Elements = street.Elements.Append(platform).ToList() };
        vm.LoadRoad("Ось", withPlatform, platform.Id);
        Assert.Equal((2, "Площадка R4 · справа"), (vm.Element!.NeighborIndex, vm.Element.Title));
        vm.Element.NeighborIndex = 0;
        Assert.Equal(NeighborMode.Displace, host.Edits[^1].Change(withPlatform).Elements.Single(x => x.Id == platform.Id).Neighbors);

        // Обычный элемент: соседей нет.
        vm.LoadRoad("Ось", street, "L2");
        Assert.False(vm.Element!.IsAttached);
        Assert.Equal("Тротуар L2 · слева", vm.Element.Title);
    }

    [Fact]
    public void PropertiesAreSwitchesAndElementCanBeDeleted()
    {
        var host = new FakeHost();
        var vm = new PaletteViewModel(host);
        var street = StreetTemplates.NewStreet("id", "ул. Новая", host.Templates[1]);
        var lane = host.Elements[0].Create(street, Side.Right, 200, 50, 150);
        street = street with { Elements = street.Elements.Append(lane).ToList() };
        vm.LoadRoad("Ось", street, lane.Id);
        var e = vm.Element!;

        // Все варианты видны, выбран текущий; щелчок по другому — правка в чертёж, отметка переезжает.
        Assert.Equal(new[] { "Внутр. кромка", "Центр", "Внешн. кромка" }, e.AxisSegments.Select(x => x.Label));
        Assert.Equal(new[] { false, true, false }, e.AxisSegments.Select(x => x.IsSelected));
        e.NeighborSegments[1].IsSelected = true;
        Assert.Equal(NeighborMode.FillGreen, Assert.Single(host.Edits).Change(street).Elements.Single(x => x.Id == lane.Id).Neighbors);
        Assert.Equal(new[] { false, true, false }, e.NeighborSegments.Select(x => x.IsSelected));

        // Щелчок по выбранному (снять отметку) ничего не меняет.
        e.NeighborSegments[1].IsSelected = false;
        Assert.Single(host.Edits);
        Assert.True(e.NeighborSegments[1].IsSelected);

        // «Удалить» — запрос в чертёж, палитра — к улице, в подсказке — как вернуть.
        Assert.True(vm.DeleteElementCommand.CanExecute(null));
        vm.DeleteElementCommand.Execute(null);
        Assert.Equal(lane.Id, Assert.Single(host.Deleted));
        Assert.Equal(PaletteMode.Street, vm.Mode);
        Assert.Contains("Undo", vm.Hint);
        Assert.False(vm.DeleteElementCommand.CanExecute(null));
    }

    /// <summary>Линия стрелок: две полосы справа (вторая — вручную «налево и разворот»).</summary>
    internal static (Street Street, StreetElement Arrows, LaneArrow[] Lanes) ArrowsSample(FakeHost host)
    {
        var street = StreetTemplates.NewStreet("id", "ул. Новая", host.Templates[1]);
        var template = new ElementTemplate("lane_arrows", "Стрелки манёвров", AttachKind.Arrows, 1, 0, 0, null, NeighborMode.Displace, Justification.Center);
        var path = new SimpleRoad.Core.Geometry.Path2(new SimpleRoad.Core.Geometry.Segment[] { new SimpleRoad.Core.Geometry.LineSeg(new(0, 0), new(200, 0)) });
        var arrows = template.CreateCrossSidewalk(street, path, new(100, -2.5), new(100, -9));
        street = street with { Elements = street.Elements.Append(arrows).ToList() };
        var lanes = new[]
        {
            new LaneArrow(Side.Right, 0, 3.5, Maneuver.Straight | Maneuver.Left, null, new(100, -4.75), new(1, 0)),
            new LaneArrow(Side.Right, 1, 3.5, Maneuver.Straight | Maneuver.Right, Maneuver.Left | Maneuver.UTurn, new(100, -8.25), new(1, 0)),
        };
        return (street, arrows, lanes);
    }

    [Fact]
    public void ArrowsLanesAreTickedAndEditedPerLane()
    {
        var host = new FakeHost();
        var vm = new PaletteViewModel(host);
        var (street, arrows, lanes) = ArrowsSample(host);
        vm.LoadRoad("Ось", street, arrows.Id, lanes);
        var e = vm.Element!;
        Assert.StartsWith("Стрелки манёвров", e.Title);
        Assert.True(e.IsArrows);
        Assert.False(e.HasWidth);
        Assert.Equal(new[] { "Полоса 1", "Полоса 2" }, e.Lanes.Select(l => l.Name).ToArray());

        var first = e.Lanes[0];
        Assert.Equal((true, true, false, false, "авто"), (first.Straight, first.Left, first.Right, first.IsManual, first.State));
        var second = e.Lanes[1];
        Assert.Equal((false, true, true, true), (second.Straight, second.Left, second.UTurn, second.IsManual));

        // Галочка «разворот» на первой полосе — вручную: прямо, налево и разворот.
        first.UTurn = true;
        Assert.True(first.IsManual);
        var changed = host.Edits[^1].Change(street).Elements.Single(x => x.Id == arrows.Id).Cross!.Maneuvers;
        Assert.Equal(new LaneManeuver(Side.Right, 0, Maneuver.Straight | Maneuver.Left | Maneuver.UTurn), changed.Single(m => m.Index == 0));

        // «Авто» на второй — запись о ней снимается.
        second.AutoCommand.Execute(null);
        Assert.False(second.IsManual);
        Assert.Equal((true, false, true), (second.Straight, second.Left, second.Right));
        Assert.DoesNotContain(host.Edits[^1].Change(street).Elements.Single(x => x.Id == arrows.Id).Cross!.Maneuvers, m => m.Index == 1);
    }

    [Fact]
    public void PassageShowsWhereItJoinsAndEditsTheRadius()
    {
        var host = new FakeHost();
        var vm = new PaletteViewModel(host);
        var street = StreetTemplates.NewStreet("p", "Проезд", host.Templates[0]);
        vm.LoadRoad("Ось 1", street);
        Assert.False(vm.IsPassage);

        vm.LoadRoad("Ось 1", street with { IsPassage = true }, joinedNames: new[] { "ул. Ленина" });
        Assert.True(vm.IsPassage);
        Assert.Equal("Проезд — примыкает к «ул. Ленина»", vm.PassageInfo);
        Assert.Equal("6", vm.JoinRadius);

        vm.JoinRadius = "-1";
        Assert.Empty(host.Edits);
        Assert.Contains("Радиус", vm.Status);

        vm.JoinRadius = "10,5";
        Assert.Equal(10.5, Assert.Single(host.Edits).Change(street).JoinRadius);
        Assert.Equal("10.5", vm.JoinRadius);

        vm.LoadRoad("Ось 1", street with { IsPassage = true });
        Assert.Contains("ни к чему не примыкает", vm.PassageInfo);
    }
}
