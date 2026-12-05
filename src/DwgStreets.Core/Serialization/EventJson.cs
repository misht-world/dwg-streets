using System.Linq;
using DwgStreets.Core.Model;

namespace DwgStreets.Core.Serialization;

/// <summary>JSON участков и событий (схема модели дороги v2). Событие различается полем "kind".</summary>
public static class EventJson
{
    public static JsonObject Write(Region r) => new()
    {
        ["from"] = new JsonNumber(r.From),
        ["to"] = new JsonNumber(r.To),
        ["transitionIn"] = new JsonNumber(r.TransitionIn),
        ["transitionOut"] = new JsonNumber(r.TransitionOut),
        ["template"] = ModelJson.Write(r.Template),
    };

    public static Region ReadRegion(JsonObject o) => new(
        o.Number("from"),
        o.Number("to"),
        ModelJson.ReadTemplate(o.Object("template")),
        o.OptNumber("transitionIn", 0),
        o.OptNumber("transitionOut", 0));

    public static JsonObject Write(RoadEvent e)
    {
        var o = new JsonObject();
        void N(string key, double value) => o[key] = new JsonNumber(value);
        switch (e)
        {
            case Widening w:
                o["kind"] = new JsonString("widening");
                N("from", w.From);
                N("to", w.To);
                N("elementIndex", w.ElementIndex);
                N("width", w.Width);
                N("transitionIn", w.TransitionIn);
                N("transitionOut", w.TransitionOut);
                o["mode"] = new JsonString(w.Mode.ToString());
                N("radius", w.Radius);
                break;
            case BusPocket p:
                o["kind"] = new JsonString("busPocket");
                N("station", p.Station);
                N("approach", p.Approach);
                N("platform", p.Platform);
                N("exit", p.Exit);
                N("width", p.Width);
                N("platformWidth", p.PlatformWidth);
                break;
            case BusStopOnLane s:
                o["kind"] = new JsonString("busStopOnLane");
                N("station", s.Station);
                N("length", s.Length);
                N("platformWidth", s.PlatformWidth);
                break;
            case SideRoad r:
                o["kind"] = new JsonString("sideRoad");
                N("from", r.From);
                N("to", r.To);
                N("separatorWidth", r.SeparatorWidth);
                o["lanes"] = ModelJson.Write(TemplateElement.Carriageway(r.Lanes.ToArray())).Array("lanes");
                N("transitionIn", r.TransitionIn);
                N("transitionOut", r.TransitionOut);
                o["startEnd"] = new JsonString(r.StartEnd.ToString());
                o["endEnd"] = new JsonString(r.EndEnd.ToString());
                N("laneLength", r.LaneLength);
                N("laneTaper", r.LaneTaper);
                N("entryAngle", r.EntryAngle);
                N("entryRadius", r.EntryRadius);
                N("islandRadius", r.IslandRadius);
                N("bikeGap", r.BikeGap);
                break;
            case Driveway d:
                o["kind"] = new JsonString("driveway");
                N("station", d.Station);
                N("width", d.Width);
                N("radius", d.Radius);
                N("angle", d.Angle);
                o["throughSidewalk"] = new JsonBool(d.ThroughSidewalk);
                N("extension", d.Extension);
                o["curb"] = new JsonBool(d.Curb);
                break;
            default:
                throw new JsonException($"Неизвестный тип события: {e.GetType().Name}.");
        }

        o["side"] = new JsonString(e.Side.ToString());
        return o;
    }

    public static RoadEvent ReadEvent(JsonObject o)
    {
        var kind = o.String("kind");
        RoadEvent e = kind switch
        {
            "widening" => new Widening(
                o.Number("from"), o.Number("to"), (int)o.Number("elementIndex"), o.Number("width"),
                o.OptNumber("transitionIn", 0), o.OptNumber("transitionOut", 0),
                ModelJson.ParseEnum<WideningMode>(o.OptString("mode") ?? nameof(WideningMode.LaneOuter), "mode"))
            {
                Radius = o.OptNumber("radius", 0),
            },
            "busPocket" => new BusPocket(
                o.Number("station"), o.Number("approach"), o.Number("platform"), o.Number("exit"), o.Number("width"), o.OptNumber("platformWidth", 0)),
            "busStopOnLane" => new BusStopOnLane(o.Number("station"), o.Number("length"), o.Number("platformWidth")),
            "sideRoad" => new SideRoad(
                o.Number("from"), o.Number("to"), o.Number("separatorWidth"),
                ModelJson.ReadElement(new JsonObject { ["type"] = new JsonString("Carriageway"), ["lanes"] = o.Array("lanes") }).Lanes,
                o.OptNumber("transitionIn", 0), o.OptNumber("transitionOut", 0))
            {
                StartEnd = ModelJson.ParseEnum<SideRoadEnd>(o.OptString("startEnd") ?? nameof(SideRoadEnd.Taper), "startEnd"),
                EndEnd = ModelJson.ParseEnum<SideRoadEnd>(o.OptString("endEnd") ?? nameof(SideRoadEnd.Taper), "endEnd"),
                LaneLength = o.OptNumber("laneLength", 0),
                LaneTaper = o.OptNumber("laneTaper", 0),
                EntryAngle = o.OptNumber("entryAngle", SideRoad.DefaultEntryAngle),
                EntryRadius = o.OptNumber("entryRadius", 0),
                IslandRadius = o.OptNumber("islandRadius", 0),
                BikeGap = o.OptNumber("bikeGap", 0),
            },
            "driveway" => new Driveway(
                o.Number("station"), o.Number("width"), o.OptNumber("radius", 0), o.OptNumber("angle", 90),
                o.OptBool("throughSidewalk", true), o.OptNumber("extension", 5), o.OptBool("curb", true)),
            _ => throw new JsonException($"Неизвестный тип события \"{kind}\"."),
        };

        return e with { Side = ModelJson.ParseEnum<Side>(o.String("side"), "side") };
    }
}
