namespace SimpleRoad.Core.Model;

/// <summary>
/// Путь трамвая у узла: дорога (номер в <see cref="Junction.RoadIds"/>), ветвь (+1 — к концу оси, −1 — к началу) и
/// номер пути на дороге по смещению от оси справа налево (0 — самый правый по ходу оси).
/// </summary>
public sealed record TrackRef(int Road, int Direction, int Track);

/// <summary>
/// Поворот трамвая в узле (пользователь, 2026-12-07): задаётся вручную — путь, откуда, и путь, куда; дуга радиуса
/// <see cref="Radius"/> касается обоих путей. Радиус не меньше <see cref="MinRadius"/>. Повороты между теми же двумя
/// ветвями концентричны: радиус задаёт внутренний (ближе к углу), у остальных он больше на расстояние между путями.
/// </summary>
public sealed record TramTurn(TrackRef From, TrackRef To, double Radius)
{
    /// <summary>Наименьший радиус поворота трамвая (внутреннего пути), м (пользователь, 2026-12-07).</summary>
    public const double MinRadius = 30;

    /// <summary>Радиус нового поворота, м (пользователь, 2026-12-07: по умолчанию — минимальный).</summary>
    public const double DefaultRadius = 30;

    /// <summary>Соединяет ли поворот пути <paramref name="a"/> и <paramref name="b"/> (в любом порядке).</summary>
    public bool Joins(TrackRef a, TrackRef b) => (From == a && To == b) || (From == b && To == a);
}
