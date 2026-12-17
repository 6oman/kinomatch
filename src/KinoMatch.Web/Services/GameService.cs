using System.Security.Cryptography;
using KinoMatch.Web.Data;
using KinoMatch.Web.Data.Repositories;
using KinoMatch.Web.Domain;
using Npgsql;

namespace KinoMatch.Web.Services;

public record DeckRequest(string Source, int? CollectionId, DeckFilters? Filters, int[] Picked, string FillMode, int Size,
    int[]? Exclude = null);

public record CreateResult(string? Code, Guid HostToken, string? Error);

public record JoinResult(Participant? Participant, string? Error, string? ErrorKind, bool AlreadyIn,
    (int ParticipantId, int AvatarId)? Bumped);

/// <summary>Правила игры (ARCHITECTURE.md §6). SQL здесь нет — только репозитории.</summary>
public sealed class GameService(Db db, RoomRepo rooms, MovieRepo movies)
{
    public const int MaxPlayers = 16;
    public const int SecondsPerCard = 6, MinSeconds = 60, MaxSeconds = 180;
    public static readonly int[] DeckSizes = [10, 15, 20, 25, 30, 40];
    public static readonly string[] Colors = ["soda", "corn", "coral", "sky", "pink", "paper"];
    private const string CodeLetters = "ABCDEFGHJKLMNPQRSTUVWXYZ"; // без I и O

    private List<Avatar>? _avatars;
    public async Task<List<Avatar>> AvatarsAsync() => _avatars ??= await rooms.GetAvatarsAsync();

    /// <summary>T = clamp(N × 6 с, 60, 180).</summary>
    public static int RoundSeconds(int cards) => Math.Clamp(cards * SecondsPerCard, MinSeconds, MaxSeconds);

    public static string NewCode() =>
        string.Concat(Enumerable.Range(0, 4).Select(_ => CodeLetters[RandomNumberGenerator.GetInt32(CodeLetters.Length)]));

    public static bool IsValidCode(string? code) =>
        code is { Length: 4 } && code.All(ch => CodeLetters.Contains(char.ToUpperInvariant(ch)));

    /// <summary>Собирает колоду на сервере и создаёт комнату с уникальным кодом.</summary>
    public async Task<CreateResult> CreateRoomAsync(DeckRequest req, int? hostUserId)
    {
        var size = DeckSizes.Contains(req.Size) ? req.Size : 20;
        var picked = new List<int>();
        List<int> deck;
        switch (req.Source)
        {
            case "preset":
                deck = await movies.PickAsync("preset", size, req.CollectionId, null, req.Exclude ?? []);
                break;
            case "filters":
                deck = await movies.PickAsync("filters", size, null, req.Filters, req.Exclude ?? []);
                break;
            case "personal" when hostUserId is int me:
                deck = await movies.PersonalAsync(me, size);
                break;
            case "picked":
                picked = (await movies.ExistingAsync(req.Picked)).Take(40).ToList();
                // выбрано больше размера — колода растёт до числа выбранных (максимум 40)
                var need = Math.Max(0, size - picked.Count);
                var fill = req.FillMode switch
                {
                    "rand" => await movies.PickAsync("any", need, null, null, picked.ToArray()),
                    "filters" => await movies.PickAsync("filters", need, null, req.Filters, picked.ToArray()),
                    _ => []
                };
                deck = picked.Concat(fill).ToList();
                break;
            default:
                deck = await movies.PickAsync("random", size, null, null, req.Exclude ?? []);
                break;
        }

        // без уже показанных фильмов колода меньше половины — повторяем их, а не отказываем
        if (deck.Count < Math.Max(5, size / 2) && req.Exclude is { Length: > 0 })
            return await CreateRoomAsync(req with { Exclude = null }, hostUserId);
        if (deck.Count < 5)
            return new CreateResult(null, Guid.Empty, req.Source == "personal"
                ? "Новых для тебя фильмов меньше 5 — выбери другую колоду"
                : "Под эти условия подходит меньше 5 фильмов — ослабь фильтры");

        // перемешиваем, чтобы выбранные вручную не шли первыми
        deck = deck.OrderBy(_ => RandomNumberGenerator.GetInt32(int.MaxValue)).ToList();
        var seconds = RoundSeconds(deck.Count);
        var token = Guid.NewGuid();
        var source = req.Source is "preset" or "filters" or "picked" or "personal" ? req.Source : "random";

        await rooms.ExpireOldAsync();
        for (var attempt = 0; attempt < 30; attempt++)
        {
            var code = NewCode();
            var id = await rooms.CreateAsync(code, token, hostUserId, source, source == "preset" ? req.CollectionId : null,
                source is "filters" || (source == "picked" && req.FillMode == "filters") ? req.Filters : null,
                seconds, deck);
            if (id != null) return new CreateResult(code, token, null);
        }
        return new CreateResult(null, Guid.Empty, "Не удалось подобрать свободный код, попробуй ещё раз");
    }

    /// <summary>
    /// Вход в комнату в одной транзакции с блокировкой комнаты (FOR UPDATE): лимит 16, уникальный ник и зверёк,
    /// закреплённый аватар зарегистрированного (гость пересаживается — AvatarBumped).
    /// </summary>
    public async Task<JoinResult> JoinAsync(string code, Guid? guestToken, User? user, string? nick, int avatarId,
        string? color, bool useOwnAvatar)
    {
        nick = (nick ?? "").Trim();
        if (nick.Length == 0) return Fail("Введи ник, чтобы войти", "nick");
        if (nick.Length > 16) return Fail("Ник — до 16 символов", "nick");
        var avatars = await AvatarsAsync();
        var avatarColor = color is not null && Colors.Contains(color) ? color : "soda";

        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var room = await rooms.GetByCodeAsync(conn, tx, code, forUpdate: true);
        if (room == null) return Fail("Комната не найдена — проверь код", "room");

        var parts = await rooms.GetParticipantsAsync(conn, tx, room.Id);
        var mine = parts.FirstOrDefault(p => (guestToken != null && p.GuestToken == guestToken) || (user != null && p.UserId == user.Id));
        if (mine != null) return new JoinResult(mine, null, null, true, null);

        if (room.Status != "Lobby") return Fail("Игра уже началась — дождись следующей", "started");
        if (parts.Count >= MaxPlayers) return Fail("Комната заполнена", "full");
        if (parts.Any(p => string.Equals(p.Nickname, nick, StringComparison.OrdinalIgnoreCase)))
            return Fail($"{nick} уже в комнате — добавь букву или эмодзи", "nick");

        (int, int)? bumped = null;
        var target = avatarId;
        if (user?.AvatarId is int own && useOwnAvatar)
        {
            var holder = parts.FirstOrDefault(p => p.AvatarId == own);
            if (holder == null) { target = own; avatarColor = user.AvatarColor; }
            else if (holder.UserId == null)
            {
                // гость занял зверька зарегистрированного — пересаживаем гостя на свободного
                var free = avatars.Select(a => a.Id).Where(id => id != own && parts.All(p => p.AvatarId != id)).ToList();
                var newId = free[RandomNumberGenerator.GetInt32(free.Count)]; // мест 16, участников < 16 → свободный есть
                await rooms.SetAvatarAsync(conn, tx, holder.Id, newId);
                bumped = (holder.Id, newId);
                target = own; avatarColor = user.AvatarColor;
            }
            // иначе зверёк у другого зарегистрированного — на эту игру берём выбранного вручную
        }

        if (avatars.All(a => a.Id != target)) return Fail("Выбери зверька", "avatar");
        if (bumped == null && parts.Any(p => p.AvatarId == target))
            return Fail("Этого зверька уже заняли — выбери другого", "avatar");

        int id;
        try
        {
            id = await rooms.InsertParticipantAsync(conn, tx, room.Id, user?.Id, guestToken, nick, target, avatarColor);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return Fail("Зверёк или ник только что заняли — выбери другой", "avatar");
        }
        await tx.CommitAsync();

        var code2 = avatars.First(a => a.Id == target).Code;
        return new JoinResult(new Participant(id, room.Id, user?.Id, guestToken, nick, target, code2, avatarColor, DateTime.UtcNow),
            null, null, false, bumped);

        static JoinResult Fail(string msg, string kind) => new(null, msg, kind, false, null);
    }

    /// <summary>Старт раунда: только из лобби и минимум с двумя игроками. Возвращает endsAt (UTC) или ошибку.</summary>
    public async Task<(DateTime? EndsAt, string? Error)> StartAsync(Room room)
    {
        var parts = await rooms.GetParticipantsAsync(room.Id);
        if (parts.Count < 2) return (null, "Нужно хотя бы 2 игрока");
        var endsAt = DateTime.UtcNow.AddSeconds(room.SecondsTotal);
        return await rooms.StartAsync(room.Id, endsAt) ? (endsAt, null) : (null, "Игра уже идёт");
    }
}
