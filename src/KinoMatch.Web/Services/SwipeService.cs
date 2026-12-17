using KinoMatch.Web.Data;
using KinoMatch.Web.Data.Repositories;
using KinoMatch.Web.Domain;
using KinoMatch.Web.Hubs;
using Npgsql;

namespace KinoMatch.Web.Services;

public sealed class SwipeService(Db db, RoomRepo rooms, SwipeRepo swipes, MovieRepo movies)
{
    public async Task<SwipeResponse> GetCardAsync(string code, int roomId, int player)
    {
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var room = await rooms.GetByCodeAsync(conn, tx, code, forUpdate: true);
        if (!IsPlaying(room, roomId)) return new(false, null, "Раунд завершён");
        var state = await StateAsync(conn, tx, room!, player, issue: false);
        await tx.CommitAsync();
        return new(true, state);
    }

    public async Task<SwipeResponse> SwipeAsync(string code, int roomId, int player, int movie, string decision, int ms)
    {
        if (decision is not ("Like" or "Dislike" or "Super" or "Skip" or "Seen"))
            return new(false, null, "Неизвестная оценка");

        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var room = await rooms.GetByCodeAsync(conn, tx, code, forUpdate: true);
        if (!IsPlaying(room, roomId)) return new(false, null, "Раунд завершён");

        var current = await swipes.CurrentAsync(conn, tx, player);
        if (current != movie)
            return new(false, await StateAsync(conn, tx, room!, player, issue: false), "Карточка уже сменилась");

        var (rated, supers) = await swipes.CountAsync(conn, tx, player);
        if (decision == "Super" && supers >= 3)
            return new(false, await StateAsync(conn, tx, room!, player, issue: false), "Суперлайки закончились");

        var saved = await swipes.SaveAsync(conn, tx, roomId, player, movie, decision, Math.Clamp(ms, 0, room!.SecondsTotal * 1000));
        if (saved && decision == "Super") await WatchlistRepo.AddToShelfAsync(conn, tx, player, movie, WatchlistRepo.Want);
        if (saved && decision == "Seen") await WatchlistRepo.AddToShelfAsync(conn, tx, player, movie, WatchlistRepo.Seen);
        var state = await StateAsync(conn, tx, room, player, issue: true);
        var log = saved ? await swipes.GetAsync(conn, tx, roomId) : [];
        // Совпадение — общее событие двух игроков: «единомышленник» получают и тот, кто лайкнул раньше, и тот, кто сейчас
        var partners = saved && (decision is "Like" or "Super")
            ? log.Where(d => d.PlayerId != player && d.MovieId == movie && d.Positive).Select(d => d.PlayerId).Distinct().ToArray() : [];
        var kindred = partners.Length > 0;
        var codes = new List<string>();
        if (saved && state.Rated > rated)
        {
            if (state.Rated == (room.DeckSize + 1) / 2) codes.Add("halfway");
            if (state.Rated == room.DeckSize) codes.Add("finisher");
            if (decision == "Super" && supers == 0) codes.Add("first_star");
            if (decision == "Super" && supers == 2) codes.Add("all_supers");
            if (kindred) codes.Add("kindred");
            var recent = log.Where(d => d.PlayerId == player).TakeLast(5).ToArray();
            if (recent.Length == 5 && recent.All(d => d.Scored && d.Milliseconds is > 0 and < 3000))
                codes.Add("streak5");
        }
        string[] earned = codes.Count == 0 ? [] : await swipes.AwardAsync(conn, tx, player, codes);
        var newPartners = new List<int>();
        foreach (var partner in partners)
            if ((await swipes.AwardAsync(conn, tx, partner, ["kindred"])).Length > 0) newPartners.Add(partner);
        // этот игрок оценил всё — проверяем, не последний ли он; если да, раунд заканчивается раньше таймера
        if (saved && state.Movie == null) await swipes.EndIfAllDoneAsync(conn, tx, roomId);
        await tx.CommitAsync();
        return new(true, state, Kindred: kindred, Achievements: earned, Partners: partners, NewPartners: newPartners.ToArray());
    }

    public async Task<object?> ConsensusAsync(string code, int roomId)
    {
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead);
        var room = await rooms.GetByCodeAsync(conn, tx, code, forUpdate: false);
        if (room?.Id != roomId || room.Status != "Swiping") return null;
        var people = await rooms.GetParticipantsAsync(conn, tx, roomId);
        var deck = await movies.GetRoomCardsAsync(conn, tx, roomId);
        var decisions = await swipes.GetAsync(conn, tx, roomId);
        await tx.CommitAsync();
        var ranked = StatsService.Rank(deck, decisions);
        var top = ranked.Take(3).Select(m => new { m.Color, m.Poster, m.Likes, m.Points }).ToArray();
        return new
        {
            participants = people.Select(p => RoomHub.Dto(p)), graph = StatsService.Pairs(people, decisions),
            top, thermometer = 100 * (ranked.FirstOrDefault()?.Likes ?? 0) / Math.Max(1, people.Count),
            taste = StatsService.Taste(people, deck, decisions), deckName = room.CollectionName ??
                (room.DeckSource switch { "random" => "Наугад", "personal" => "Новое для тебя", _ => "Своя колода" }),
            endsAt = room.EndsAt, seconds = room.SecondsTotal
        };
    }

    private static bool IsPlaying(Room? room, int id) =>
        room?.Id == id && room.Status == "Swiping" && room.EndsAt > DateTime.UtcNow;

    private async Task<CardState> StateAsync(NpgsqlConnection conn, NpgsqlTransaction tx, Room room, int player, bool issue)
    {
        var id = issue ? null : await swipes.CurrentAsync(conn, tx, player);
        id ??= await swipes.IssueAsync(conn, tx, room.Id, player);
        var (rated, supers) = await swipes.CountAsync(conn, tx, player);
        var next = id is int current ? await swipes.NextPostersAsync(conn, tx, room.Id, player, current) : [];
        return new(id is int movie ? await movies.GetCardAsync(conn, tx, movie) : null, rated, 3 - supers, room.DeckSize, room.EndsAt, next);
    }
}
