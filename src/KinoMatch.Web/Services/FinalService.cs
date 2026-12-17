using System.Security.Cryptography;
using KinoMatch.Web.Data;
using KinoMatch.Web.Data.Repositories;
using KinoMatch.Web.Domain;
using KinoMatch.Web.Hubs;
using Microsoft.AspNetCore.SignalR;
using Npgsql;

namespace KinoMatch.Web.Services;

public sealed class FinalService(Db db, RoomRepo rooms, SwipeRepo swipes, MovieRepo movies, FinalRepo final,
    IHubContext<RoomHub> hub)
{
    public const int BetSeconds = 10, VoteSeconds = 15;

    public async Task AdvanceAsync(int id)
    {
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var room = await rooms.GetByIdAsync(conn, tx, id, true);
        if (room?.EndsAt is not DateTime end || end > DateTime.UtcNow) return;
        var phase = room.Status switch
        {
            "Swiping" => await EndSwipingAsync(conn, tx, room),
            "Betting" => await StartVotingAsync(conn, tx, room),
            "Voting" => await EndVotingAsync(conn, tx, room, await final.GetChoicesAsync(conn, tx, id, false)),
            _ => null
        };
        if (phase == null) return;
        await tx.CommitAsync();
        await AnnounceAsync(room, phase);
    }

    public async Task<object> CastAsync(int id, int player, int movie, bool bet)
    {
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var room = await rooms.GetByIdAsync(conn, tx, id, true);
        if (room == null || room.Status != (bet ? "Betting" : "Voting") || room.EndsAt <= DateTime.UtcNow)
            return new { ok = false, error = "Время вышло" };

        var saved = await final.CastAsync(conn, tx, id, player, movie, bet);
        var choices = await final.GetChoicesAsync(conn, tx, id, bet);
        var known = choices.TryGetValue(player, out var selection);
        string? next = null;
        if (saved && !bet && choices.Count >= Active(await rooms.GetParticipantsAsync(conn, tx, id), await swipes.GetAsync(conn, tx, id)))
            next = await EndVotingAsync(conn, tx, room, choices);
        await tx.CommitAsync();

        if (next != null) await AnnounceAsync(room, next);
        else if (saved) await hub.Clients.Group(RoomHub.Group(id)).SendAsync("BallotsUpdated");
        return known ? new { ok = true, pick = selection } : new { ok = false, error = "Выбери фильм из финала" };
    }

    /// <summary>Сколько игроков реально играли — оценили хотя бы один фильм (не пропуск).</summary>
    private static int Active(List<Participant> people, List<Decision> log) =>
        Math.Max(1, people.Count(p => log.Any(d => d.PlayerId == p.Id && d.Kind != "Skip")));

    private async Task<string> StartVotingAsync(NpgsqlConnection conn, NpgsqlTransaction tx, Room room)
    {
        await final.SetPhaseAsync(conn, tx, room.Id, "Voting", DateTime.UtcNow.AddSeconds(VoteSeconds));
        return "Voting";
    }

    private async Task<string> EndSwipingAsync(NpgsqlConnection conn, NpgsqlTransaction tx, Room room)
    {
        await final.MarkSkipsAsync(conn, tx, room.Id);
        var people = await rooms.GetParticipantsAsync(conn, tx, room.Id);
        var deck = await movies.GetRoomCardsAsync(conn, tx, room.Id);
        var log = await swipes.GetAsync(conn, tx, room.Id);
        var positive = StatsService.Rank(deck, log).Where(m => m.Likes > 0).ToArray();
        // «все» — только те, кто реально играл: зашёл и закрыл вкладку — не мешает полному мэтчу
        var full = positive.Where(m => m.Likes == Active(people, log)).ToArray();

        if (full.Length == 1 || positive.Length == 0)
        {
            await FinishAsync(conn, tx, room, full.SingleOrDefault()?.Id, full.Length == 1 ? "full" : "none", people, deck, log);
            return "Finished";
        }

        var candidates = (full.Length > 1 ? full : positive).Take(3).Select(m => m.Id).ToArray();
        // Лайкнутый фильм всего один (но не всеми) — голосовать не из чего, он и побеждает
        if (candidates.Length == 1)
        {
            await FinishAsync(conn, tx, room, candidates[0], "majority", people, deck, log);
            return "Finished";
        }
        await final.SaveCandidatesAsync(conn, tx, room.Id, candidates);
        await final.SetPhaseAsync(conn, tx, room.Id, "Betting", DateTime.UtcNow.AddSeconds(BetSeconds));
        return "Betting";
    }

    private async Task<string> EndVotingAsync(NpgsqlConnection conn, NpgsqlTransaction tx, Room room, Dictionary<int, int> votes)
    {
        var candidates = await final.GetCandidatesAsync(conn, tx, room.Id);
        var tied = Leaders(candidates, votes);
        int? winner = tied.Length == 0 ? null : tied[RandomNumberGenerator.GetInt32(tied.Length)];
        var outcome = tied.Length switch { 0 => "none", 1 => "revote", _ => "roulette" };
        if (winner is int film)
        {
            var bets = await final.GetChoicesAsync(conn, tx, room.Id, true);
            foreach (var bet in bets.Where(b => b.Value == film))
                await swipes.AwardAsync(conn, tx, bet.Key, ["bullseye"]);
        }
        await FinishAsync(conn, tx, room, winner, outcome, await rooms.GetParticipantsAsync(conn, tx, room.Id),
            await movies.GetRoomCardsAsync(conn, tx, room.Id), await swipes.GetAsync(conn, tx, room.Id));
        return "Finished";
    }

    private async Task FinishAsync(NpgsqlConnection conn, NpgsqlTransaction tx, Room room, int? winner, string outcome,
        List<Participant> people, List<MovieCard> deck, List<Decision> log)
    {
        var taps = await rooms.GetTapsAsync(conn, tx, room.Id);
        var players = await final.PlayerStatsAsync(conn, tx, room.Id);
        await final.FinishAsync(conn, tx, room.Id, winner, outcome, NightRoles.Assign(people, deck, log, winner, taps, players));
    }

    private Task AnnounceAsync(Room room, string phase)
    {
        var name = phase switch { "Betting" => "RoundEnded", "Voting" => "VoteStarted", _ => "RoomFinished" };
        return hub.Clients.Group(RoomHub.Group(room.Id)).SendAsync(name, $"/room/{room.Code}?night={room.Id}");
    }

    private static int[] Leaders(int[] candidates, Dictionary<int, int> votes)
    {
        if (candidates.Length == 0) return [];
        var count = votes.Values.ToLookup(id => id);
        var max = candidates.Max(id => count[id].Count());
        return candidates.Where(id => count[id].Count() == max).ToArray();
    }

    public async Task<FinalState?> StateAsync(int id, bool host, int? player)
    {
        if (!host && player == null) return null;
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead);
        var room = await rooms.GetByIdAsync(conn, tx, id);
        if (room == null || room.Status is "Lobby" or "Swiping") return null;
        var (winner, outcome, at) = room.Status == "Finished" ? await final.ResultAsync(conn, tx, id) : (null, null, null);
        if (room.Status == "Finished" && outcome == null) return null;

        var people = await rooms.GetParticipantsAsync(conn, tx, id);
        var deck = await movies.GetRoomCardsAsync(conn, tx, id);
        var log = await swipes.GetAsync(conn, tx, id);
        var taps = await rooms.GetTapsAsync(conn, tx, id);
        var candidates = await final.GetCandidatesAsync(conn, tx, id);
        var ballots = await final.GetChoicesAsync(conn, tx, id, room.Status == "Betting");
        var byMovie = ballots.ToLookup(v => v.Value, v => v.Key);
        var showVotes = (host && room.Status == "Voting") || room.Status == "Finished";
        var lookup = deck.ToDictionary(m => m.Id);
        var finalists = candidates.Where(lookup.ContainsKey).Select(id =>
            new Finalist(lookup[id], log.Count(d => d.MovieId == id && d.Positive),
                showVotes ? byMovie[id].Count() : 0, showVotes ? byMovie[id].ToArray() : [])).ToArray();
        var winnerMovie = winner is int film ? lookup.GetValueOrDefault(film) : null;
        var supporters = winner is not int win ? [] : outcome is "full" or "majority"
            ? log.Where(d => d.MovieId == win && d.Positive).Select(d => d.PlayerId).ToArray() : byMovie[win].ToArray();
        object? details = null;
        // Хосту (проектор) — общие итоги вечера без личных экранов.
        if (room.Status == "Finished" && (player != null || host))
        {
            var roles = await final.PlayerStatsAsync(conn, tx, id);
            var awards = player is int pid ? await final.AchievementsAsync(conn, tx, pid) : [];
            details = Details(room, people, deck, log, winner, player, roles, awards);
        }
        await tx.CommitAsync();

        return new(room.Code, room.Status, room.EndsAt, room.SecondsTotal, finalists, people.Select(p => RoomHub.Dto(p)).ToArray(),
            ballots.Keys.ToArray(), player is int mine && ballots.TryGetValue(mine, out var pick) ? pick : null,
            winnerMovie, outcome, outcome == "roulette" ? Leaders(candidates, ballots) : [], at, supporters, taps.Values.Sum(), details);
    }

    /// <summary>
    /// Аналитика компании для трёх слайдов итогов: карта «игрок × жанр», спектр фильмов от «все за» до «все против»
    /// и что объединяет компанию. Считается один раз в конце вечера из тех же свайпов.
    /// </summary>
    private static object Company(List<Participant> people, List<MovieCard> deck, Decision[] scored)
    {
        var lookup = deck.ToDictionary(m => m.Id);
        var active = people.Where(p => scored.Any(d => d.PlayerId == p.Id)).ToArray();
        var genres = scored.SelectMany(d => lookup.TryGetValue(d.MovieId, out var f) ? f.Genres : [])
            .GroupBy(g => g).OrderByDescending(g => g.Count()).Take(8).Select(g => g.Key).ToArray();
        int? Share(int player, string genre)
        {
            var votes = scored.Where(d => d.PlayerId == player && lookup.TryGetValue(d.MovieId, out var f) && f.Genres.Contains(genre)).ToArray();
            return votes.Length == 0 ? null : 100 * votes.Count(d => d.Positive) / votes.Length;
        }
        var map = active.Select(p => new { p.Id, shares = genres.Select(g => Share(p.Id, g)).ToArray() }).ToArray();

        // Спектр: до 12 фильмов — самые единодушные «за», самые спорные и самые единодушные «против»
        var films = deck.Select(m =>
        {
            var votes = scored.Where(d => d.MovieId == m.Id).ToArray();
            return new { m.Id, m.Title, m.Poster, m.Color, yes = votes.Count(d => d.Positive), total = votes.Length,
                seconds = votes.Select(d => (d.Milliseconds ?? 0) / 1000d).DefaultIfEmpty().Average() };
        }).Where(f => f.total > 0).OrderByDescending(f => (double)f.yes / f.total).ThenBy(f => f.seconds).ToList();
        var spectrum = films.Count <= 12 ? films
            : films.Take(4).Concat(films.OrderBy(f => Math.Abs((double)f.yes / f.total - .5)).Take(4)).Concat(films.TakeLast(4))
                .Distinct().OrderByDescending(f => (double)f.yes / f.total).ThenBy(f => f.seconds).ToList();

        // Что объединяет: жанры и десятилетия, в которых что-то лайкнул каждый
        var liked = scored.Where(d => d.Positive && lookup.ContainsKey(d.MovieId)).Select(d => (d.PlayerId, Film: lookup[d.MovieId])).ToArray();
        bool Everyone(Func<MovieCard, bool> test) => active.Length > 1 && active.All(p => liked.Any(l => l.PlayerId == p.Id && test(l.Film)));
        var common = genres.Where(g => Everyone(f => f.Genres.Contains(g)))
            .Concat(liked.Select(l => l.Film.Year / 10 * 10).Distinct().Order().Where(dec => Everyone(f => f.Year / 10 * 10 == dec)).Select(dec => $"{dec}-е"))
            .Take(6).ToArray();
        var films2 = liked.Select(l => l.Film).ToArray();
        decimal? score(MovieCard f) => f.Imdb ?? f.Kp ?? f.Tmdb;
        return new
        {
            genres, map, spectrum, common,
            year = films2.Length == 0 ? (int?)null : (int)Math.Round(films2.Average(f => f.Year)),
            minutes = films2.Any(f => f.DurationMin != null) ? (int?)Math.Round(films2.Where(f => f.DurationMin != null).Average(f => (double)f.DurationMin!)) : null,
            rating = films2.Any(f => score(f) != null) ? (double?)Math.Round((double)films2.Where(f => score(f) != null).Average(f => score(f)!.Value), 1) : null
        };
    }

    private static object Details(Room room, List<Participant> people, List<MovieCard> deck, List<Decision> log,
        int? winner, int? player, Dictionary<int, (int Frames, string? Role)> roles, Review[] awards)
    {
        var scored = log.Where(d => d.Scored).ToArray();
        var mine = scored.Where(d => d.PlayerId == player).ToArray();
        var positive = scored.Where(d => d.Positive).ToArray();
        // Итоги не пустеют на малых данных: пары от одного общего фильма, подпись «мало данных» — на клиенте.
        var pairs = StatsService.Pairs(people, scored, 1);
        var personal = pairs.Where(pair => pair.A == player || pair.B == player).ToArray();
        var byMovie = scored.ToLookup(d => d.MovieId);
        var lookup = deck.ToDictionary(m => m.Id);

        object? Match(PairScore? pair, bool twin)
        {
            if (pair == null) return null;
            var other = pair.A == player ? pair.B : pair.A;
            var votes = scored.Where(d => d.PlayerId == other).ToDictionary(d => d.MovieId);
            var genres = mine.Where(d => votes.TryGetValue(d.MovieId, out var rival) &&
                    (twin ? d.Positive && rival.Positive : d.Positive != rival.Positive))
                .SelectMany(d => lookup.TryGetValue(d.MovieId, out var film) ? film.Genres : [])
                .GroupBy(g => g).OrderByDescending(g => g.Count()).Take(3).Select(g => g.Key);
            return new { player = other, pair.Percent, pair.Common, genres };
        }

        // Радар: до 6 жанров с наибольшим числом оценок в этой игре; «компания» — все игроки, кроме тебя.
        var genres = scored.SelectMany(d => lookup.TryGetValue(d.MovieId, out var film) ? film.Genres : [])
            .GroupBy(g => g).OrderByDescending(g => g.Count()).Take(6).Select(g => g.Key);
        var radar = genres.Select(genre =>
        {
            var ids = deck.Where(m => m.Genres.Contains(genre)).Select(m => m.Id).ToHashSet();
            var own = mine.Where(d => ids.Contains(d.MovieId)).ToArray();
            var company = scored.Where(d => d.PlayerId != player && ids.Contains(d.MovieId)).ToArray();
            return new
            {
                name = genre, own = (double)own.Count(d => d.Positive) / Math.Max(1, own.Length),
                company = (double)company.Count(d => d.Positive) / Math.Max(1, company.Length),
                ownCount = own.Length, companyCount = company.Length
            };
        }).ToArray();
        var lone = positive.FirstOrDefault(d => d.PlayerId == player && byMovie[d.MovieId].Count(v => v.Positive) == 1);
        var almost = deck.FirstOrDefault(m => m.Id != winner && byMovie[m.Id].Count(d => d.Positive) == people.Count - 1);
        var debate = deck.Select(m =>
            {
                var votes = byMovie[m.Id].ToArray();
                return new { movie = m, yes = votes.Count(d => d.Positive), no = votes.Count(d => !d.Positive),
                    seconds = votes.Select(d => (d.Milliseconds ?? 0) / 1000d).DefaultIfEmpty().Average() };
            }).Where(x => x.yes > 0 && x.yes == x.no).OrderByDescending(m => m.seconds).FirstOrDefault();

        return new
        {
            nightId = room.Id, me = player, registered = people.FirstOrDefault(p => p.Id == player)?.UserId != null,
            liked = positive.Count(d => d.MovieId == winner),
            role = player is int own ? NightRoles.Get(roles.GetValueOrDefault(own).Role) : null,
            roles = people.Select(p => NightRoles.Get(roles.GetValueOrDefault(p.Id).Role) is var r ? new { p.Id, role = r.Name, r.Emoji, r.Color } : null),
            achievements = awards.Select(a => new { emoji = a.Source, title = a.Excerpt }),
            twin = Match(personal.FirstOrDefault(), true),
            opposite = people.Count > 2 && personal.Count(p => p.Common >= 3) > 1 ? Match(personal.Last(p => p.Common >= 3), false) : null,
            pairs, radar, hasLikes = positive.Length > 0, rated = mine.Length,
            secondsPerCard = mine.Select(d => (d.Milliseconds ?? 0) / 1000d).DefaultIfEmpty().Average(),
            companySecondsPerCard = scored.Where(d => d.PlayerId != player).Select(d => (d.Milliseconds ?? 0) / 1000d).DefaultIfEmpty().Average(),
            lone = lone is null ? null : lookup.GetValueOrDefault(lone.MovieId), almost, debate,
            company = Company(people, deck, scored),
            // сколько реально шёл раунд (он мог закончиться раньше таймера): от первого показа карточки до конца раунда
            played = log.Count == 0 ? room.SecondsTotal : Math.Clamp((int)Math.Round((log.Max(d => d.At) -
                log.Min(d => d.At.AddMilliseconds(-(d.Milliseconds ?? 0)))).TotalSeconds), 1, room.SecondsTotal),
            // Те же данные, что у живого проектора (projector.js): итоги на ноутбуке и вкладки «Связи / Компас / Куб» на телефоне.
            live = new
            {
                participants = people.Select(p => RoomHub.Dto(p)), graph = StatsService.Pairs(people, log),
                thermometer = 100 * (StatsService.Rank(deck, log).FirstOrDefault()?.Likes ?? 0) / Math.Max(1, people.Count),
                taste = StatsService.Taste(people, deck, log), top = Array.Empty<object>(),
                deckName = room.CollectionName ?? (room.DeckSource switch { "random" => "Наугад", "personal" => "Новое для тебя", _ => "Своя колода" })
            }
        };
    }
}

public sealed class RoundClock(FinalRepo final, FinalService service, ILogger<RoundClock> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(450));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                foreach (var id in await final.DueAsync())
                {
                    if (stoppingToken.IsCancellationRequested) return;
                    try { await service.AdvanceAsync(id); }
                    catch (Exception ex) { logger.LogError(ex, "Ошибка смены фазы комнаты {Room}", id); }
                }
            }
            catch (Exception ex) { logger.LogError(ex, "Ошибка проверки таймера игры"); }
        }
    }
}
