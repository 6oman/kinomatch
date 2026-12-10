using KinoMatch.Web.Domain;

namespace KinoMatch.Web.Services;

public static class NightRoles
{
    private static readonly NightRole[] Roles =
    [
        new("prophet", "Пророк", "🔮", "sky", "Я же говорил", "Первым лайкнул победителя"),
        new("storyboard", "Раскадровщик", "🎞️", "sky", "Я пришёл ради кадров", "Больше всех листал кадры"),
        new("hamster", "Хрумковод", "🍿", "pink", "Главное было в лобби", "Больше всех тапал Хрумки"),
        new("tourist", "Турист", "🧳", "soda", "Посмотрю потом. Наверное", "Больше всех пропусков"),
        new("picky", "Привереда", "🧐", "pink", "Мне не угодишь", "Больше всех «нет»"),
        new("voice", "Голос народа", "📣", "corn", "Мой вкус — это ваш вкус", "Чаще всех соглашался с большинством"),
        new("rebel", "Бунтарь", "🤘", "coral", "Всем нравится? Значит, мне нет", "Чаще всех голосовал против большинства"),
        new("soul", "Душа компании", "🫶", "soda", "Совпадаю со всеми", "Самая высокая средняя совместимость"),
        new("dark", "Тёмная лошадка", "🐴", "#C9B6F2", "Никто не знает, что я посмотрю", "Самая низкая средняя совместимость"),
        new("flash", "Флэш", "⚡", "corn", "Пока вы читали синопсис, я уже всё", "Быстрые решения")
    ];
    // Не участвует в розыгрыше: достаётся тем, кому не хватило ни одной роли.
    private static readonly NightRole Observer = new("observer", "Наблюдатель", "👀", "paper", "Я просто посмотреть", "В этот раз без особых примет");
    public static NightRole Get(string? code) => Roles.FirstOrDefault(role => role.Code == code) ?? Observer;

    public static Dictionary<int, NightRole> Assign(IReadOnlyList<Participant> people, IReadOnlyList<MovieCard> deck,
        IReadOnlyList<Decision> decisions, int? winner, Dictionary<int, int> taps,
        Dictionary<int, (int Frames, string? Role)> info)
    {
        var scored = decisions.Where(d => d.Kind != "Skip").ToArray();
        var byPlayer = scored.ToLookup(d => d.PlayerId);
        var majority = scored.GroupBy(d => d.MovieId).ToDictionary(group => group.Key, group =>
        {
            var yes = group.Count(d => d.Positive);
            return Math.Sign(yes - (group.Count() - yes));
        });
        var pairs = StatsService.Pairs(people, decisions);
        var mean = people.ToDictionary(p => p.Id, p => pairs.Where(pair => pair.A == p.Id || pair.B == p.Id)
            .Select(pair => (double)pair.Percent).DefaultIfEmpty(-1).Average());
        var first = decisions.FirstOrDefault(d => d.MovieId == winner && d.Positive)?.PlayerId;
        Func<Participant, double>[] scores =
        [
            p => p.Id == first ? 1 : 0,
            p => info.GetValueOrDefault(p.Id).Frames,
            p => taps.GetValueOrDefault(p.Id),
            p => deck.Count - byPlayer[p.Id].Count(),
            p => byPlayer[p.Id].Count(d => !d.Positive),
            p => byPlayer[p.Id].Count(d => majority[d.MovieId] == (d.Positive ? 1 : -1)),
            p => byPlayer[p.Id].Count(d => majority[d.MovieId] == (d.Positive ? -1 : 1)),
            p => mean[p.Id] + 1,
            p => mean[p.Id] < 0 ? 0 : 101 - mean[p.Id],
            p => deck.Count > 0 && byPlayer[p.Id].Count() == deck.Count
                ? 1d / (1 + byPlayer[p.Id].Sum(d => (long)(d.Milliseconds ?? 0))) : 0
        ];
        var eligible = Roles.Select((role, i) =>
        {
            var ranked = people.Select(p => (p.Id, Score: scores[i](p))).ToArray();
            var high = ranked.Select(p => p.Score).DefaultIfEmpty(0).Max();
            return (Role: role, People: ranked.Where(p => high > 0 && p.Score == high).Select(p => p.Id).ToArray());
        }).Where(role => role.People.Length > 0).OrderBy(role => role.People.Length);
        var assigned = new Dictionary<int, NightRole>();
        foreach (var role in eligible)
        {
            var available = role.People.FirstOrDefault(id => !assigned.ContainsKey(id));
            if (available != 0) assigned.Add(available, role.Role);
        }
        foreach (var player in people) assigned.TryAdd(player.Id, Observer);
        return assigned;
    }
}
