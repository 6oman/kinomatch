using System.Collections.Concurrent;
using KinoMatch.Web.Data.Repositories;
using KinoMatch.Web.Domain;
using KinoMatch.Web.Services;
using Microsoft.AspNetCore.SignalR;

namespace KinoMatch.Web.Hubs;

/// <summary>
/// Хаб комнаты. Группы привязаны к ID вечера, потому что коды комнат используются повторно.
/// </summary>
public sealed class RoomHub(RoomRepo rooms, UserRepo users, GameService game, SwipeService play, SwipeRepo swipes, FinalService final) : Hub
{
    public static string Group(int roomId) => $"room:{roomId}";
    public static string HostGroup(int roomId) => $"host:{roomId}";
    /// <summary>Личный канал игрока: событие, которое касается его, хотя действие сделал другой (например, «единомышленник»).</summary>
    public static string PlayerGroup(int participantId) => $"player:{participantId}";

    // shortcut: присутствие и лимит тапов в памяти процесса — достаточно для одного сервера; при нескольких — Redis backplane
    private static readonly ConcurrentDictionary<int, int> Online = new();
    private static readonly ConcurrentDictionary<int, TapBucket> Buckets = new();
    public static bool IsOnline(int participantId) => Online.TryGetValue(participantId, out var n) && n > 0;

    public const int TapsPerSecond = 15;

    private string? Code => Item("code") as string;
    private int? RoomId => Item("roomId") as int?;
    private int? Pid => Item("pid") as int?;

    private object? Item(string key) => Context.Items.TryGetValue(key, out var item) ? item : null;

    public static object Dto(Participant p, bool? online = null) => new
    {
        id = p.Id, nick = p.Nickname, avatarId = p.AvatarId, avatar = p.AvatarCode, color = p.Color,
        registered = p.UserId != null, online = online ?? IsOnline(p.Id)
    };

    /// <summary>Подписка на события комнаты. Вызывают страницы входа, лобби и проектора.</summary>
    public Task<object> WatchRoom(string code) => WatchNight(code, null);

    public async Task<object> WatchNight(string code, int? night)
    {
        var http = Context.GetHttpContext()!;
        var user = Who.UserId(Context.User);
        var room = GameService.IsValidCode(code) ? await rooms.GetScreenRoomAsync(code, night, user != null) : null;
        if (room == null) return new { ok = false, error = "Комната не найдена" };

        var isHost = Who.IsHost(http, room);
        var me = await rooms.FindParticipantAsync(room.Id, Who.GuestToken(http), user);
        if (!isHost && me == null && (night != null || room.Status != "Lobby"))
            return new { ok = false, error = "Комната не найдена" };

        // Один транспорт привязан к одному вечеру, даже если его код выдан новой комнате.
        if (RoomId is int bound && bound != room.Id) return new { ok = false, error = "Комната уже выбрана" };
        Context.Items["code"] = room.Code;
        Context.Items["roomId"] = room.Id;
        Context.Items["isHost"] = isHost;
        await Groups.AddToGroupAsync(Context.ConnectionId, Group(room.Id));
        // события проектора — только экрану организатора; организатор, который сам играет с телефона, их не получает
        if (isHost && me == null) await Groups.AddToGroupAsync(Context.ConnectionId, HostGroup(room.Id));

        if (me != null && Pid == null)
        {
            Context.Items["pid"] = me.Id;
            await Groups.AddToGroupAsync(Context.ConnectionId, PlayerGroup(me.Id));
            if (Online.AddOrUpdate(me.Id, 1, (_, n) => n + 1) == 1)
                await Clients.OthersInGroup(Group(room.Id)).SendAsync("ParticipantJoined", Dto(me, true));
        }

        var parts = await rooms.GetParticipantsAsync(room.Id);
        var taps = await rooms.GetTapsAsync(room.Id);
        return new
        {
            ok = true, status = room.Status, endsAt = room.EndsAt, isHost, me = me?.Id,
            participants = parts.Select(p => Dto(p)),
            tapsTotal = taps.Values.Sum(), tapsMine = me != null && taps.TryGetValue(me.Id, out var t) ? t : 0
        };
    }

    /// <summary>Вход в комнату со страницы /j/{code}. own = взять закреплённый аватар зарегистрированного.</summary>
    public async Task<object> JoinRoom(string code, string nick, int avatarId, string color, bool own)
    {
        var http = Context.GetHttpContext()!;
        if (!GameService.IsValidCode(code)) return new { ok = false, error = "Комната не найдена", kind = "room" };
        var uid = Who.UserId(Context.User);
        var user = uid is int id ? await users.GetAsync(id) : null;

        var res = await game.JoinAsync(code, Who.GuestToken(http), user, nick, avatarId, color, own);
        if (res.Error != null) return new { ok = false, error = res.Error, kind = res.ErrorKind };

        var group = Group(res.Participant!.RoomId);
        if (res.Bumped is { } b)
        {
            var avatars = await game.AvatarsAsync();
            await Clients.Group(group).SendAsync("AvatarBumped", new
            {
                id = b.ParticipantId, avatarId = b.AvatarId, avatar = avatars.First(a => a.Id == b.AvatarId).Code,
                by = res.Participant!.Nickname
            });
        }
        if (!res.AlreadyIn)
            await Clients.Group(group).SendAsync("ParticipantJoined", Dto(res.Participant!, true)); // сейчас откроет лобби
        return new { ok = true, participant = Dto(res.Participant!) };
    }

    /// <summary>Тапы Хрумки пачкой (клиент шлёт раз в 250 мс). Лимит — 15 тапов в секунду на игрока.</summary>
    public async Task TapHamster(int count)
    {
        if (Pid is not int pid || RoomId is not int roomId || count <= 0) return;
        var allowed = Buckets.GetOrAdd(pid, _ => new TapBucket()).Take(Math.Min(count, 100));
        if (allowed == 0) return;
        var (mine, total) = await rooms.AddTapsAsync(roomId, pid, allowed);
        if (mine == 0) return;
        await Clients.Group(Group(roomId)).SendAsync("HamsterTapped", new { id = pid, count = allowed, mine, total });
    }

    /// <summary>Старт игры — только организатор (cookie km_host_{CODE}).</summary>
    public async Task<object> StartGame()
    {
        if (Code is not string code) return new { ok = false, error = "Нет комнаты" };
        var room = await rooms.GetByCodeAsync(code);
        if (room == null || room.Id != RoomId || !Who.IsHost(Context.GetHttpContext()!, room))
            return new { ok = false, error = "Старт может нажать только организатор" };
        var (endsAt, error) = await game.StartAsync(room);
        if (error != null) return new { ok = false, error };
        await Clients.Group(Group(room.Id)).SendAsync("SwipingStarted", endsAt);
        return new { ok = true, endsAt };
    }

    public async Task<SwipeResponse> NextCard() =>
        Code is string code && RoomId is int room && Pid is int player
            ? await play.GetCardAsync(code, room, player) : new(false, null, "Войди в комнату");

    public async Task<SwipeResponse> Swipe(int movieId, string decision, int ms)
    {
        if (Code is not string code || RoomId is not int room || Pid is not int player)
            return new(false, null, "Войди в комнату");
        var res = await play.SwipeAsync(code, room, player, movieId, decision, ms);
        if (res.Ok && res.State is not null)
        {
            await Clients.Caller.SendAsync("NextCard", res.State.Movie);
            await Clients.Group(HostGroup(room)).SendAsync("ProgressUpdated", new { id = player, res.State.Rated });
            if (res.Kindred) await Clients.Caller.SendAsync("KindredSpirit", movieId);
            foreach (var partner in res.Partners ?? [])
                await Clients.Group(PlayerGroup(partner)).SendAsync("KindredSpirit", movieId);
            foreach (var partner in res.NewPartners ?? [])
                await Clients.Group(PlayerGroup(partner)).SendAsync("Achievement", "kindred");
            foreach (var achievement in res.Achievements ?? [])
                await Clients.Caller.SendAsync("Achievement", achievement);
        }
        return res;
    }

    public Task FrameSeen(int movieId) => RoomId is int room && Pid is int player
        ? swipes.RecordFrameAsync(room, player, movieId) : Task.CompletedTask;

    public async Task Consensus()
    {
        if (Item("isHost") is not true || Code is not string code || RoomId is not int room) return;
        var now = Environment.TickCount64;
        if (Item("lastConsensus") is long previous && now - previous < 500) return;
        Context.Items["lastConsensus"] = now;
        await Clients.Caller.SendAsync("ConsensusUpdated", await play.ConsensusAsync(code, room));
    }

    public Task<FinalState?> FinalState() => RoomId is int room
        ? final.StateAsync(room, Item("isHost") is true, Pid) : Task.FromResult<FinalState?>(null);

    public Task<object> PlaceBet(int movieId) => Cast(movieId, true);

    public Task<object> Vote(int movieId) => Cast(movieId, false);

    private Task<object> Cast(int movieId, bool bet) => RoomId is int room && Pid is int player
        ? final.CastAsync(room, player, movieId, bet)
        : Task.FromResult<object>(new { ok = false, error = "Войди в комнату" });

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        if (Pid is int pid && RoomId is int room &&
            Online.AddOrUpdate(pid, 0, (_, n) => Math.Max(0, n - 1)) == 0)
            await Clients.Group(Group(room)).SendAsync("ParticipantLeft", pid);
        await base.OnDisconnectedAsync(exception);
    }

    /// <summary>Токен-бакет: ёмкость 15, пополнение 15 тапов в секунду.</summary>
    private sealed class TapBucket
    {
        private double _tokens = TapsPerSecond;
        private long _last = Environment.TickCount64;

        public int Take(int want)
        {
            lock (this)
            {
                var now = Environment.TickCount64;
                _tokens = Math.Min(TapsPerSecond, _tokens + (now - _last) / 1000.0 * TapsPerSecond);
                _last = now;
                var got = Math.Min(want, (int)_tokens);
                _tokens -= got;
                return got;
            }
        }
    }
}
