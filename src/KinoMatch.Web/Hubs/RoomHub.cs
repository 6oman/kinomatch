using System.Collections.Concurrent;
using KinoMatch.Web.Data.Repositories;
using KinoMatch.Web.Domain;
using KinoMatch.Web.Services;
using Microsoft.AspNetCore.SignalR;

namespace KinoMatch.Web.Hubs;

/// <summary>
/// Хаб комнаты. Группа SignalR на комнату: room:{CODE}, отдельная группа экрана организатора: host:{CODE}.
/// Клиент → сервер: WatchRoom, JoinRoom, TapHamster, StartGame.
/// Сервер → клиенты: ParticipantJoined, ParticipantLeft, AvatarBumped, HamsterTapped, SwipingStarted.
/// </summary>
public sealed class RoomHub(RoomRepo rooms, UserRepo users, GameService game) : Hub
{
    public static string Group(string code) => "room:" + code.ToUpperInvariant();
    public static string HostGroup(string code) => "host:" + code.ToUpperInvariant();

    // shortcut: присутствие и лимит тапов в памяти процесса — достаточно для одного сервера; при нескольких — Redis backplane
    private static readonly ConcurrentDictionary<int, int> Online = new();
    private static readonly ConcurrentDictionary<int, TapBucket> Buckets = new();
    public static bool IsOnline(int participantId) => Online.TryGetValue(participantId, out var n) && n > 0;

    public const int TapsPerSecond = 15;

    private string? Code => Context.Items["code"] as string;
    private int? RoomId => Context.Items["roomId"] as int?;
    private int? Pid => Context.Items["pid"] as int?;

    public static object Dto(Participant p, bool? online = null) => new
    {
        id = p.Id, nick = p.Nickname, avatarId = p.AvatarId, avatar = p.AvatarCode, color = p.Color,
        registered = p.UserId != null, online = online ?? IsOnline(p.Id)
    };

    /// <summary>Подписка на события комнаты. Вызывают страницы входа, лобби и проектора.</summary>
    public async Task<object> WatchRoom(string code)
    {
        var http = Context.GetHttpContext()!;
        var room = GameService.IsValidCode(code) ? await rooms.GetByCodeAsync(code) : null;
        if (room == null) return new { ok = false, error = "Комната не найдена" };

        Context.Items["code"] = room.Code;
        Context.Items["roomId"] = room.Id;
        await Groups.AddToGroupAsync(Context.ConnectionId, Group(room.Code));
        var isHost = Who.IsHost(http, room);
        if (isHost) await Groups.AddToGroupAsync(Context.ConnectionId, HostGroup(room.Code));

        var me = await rooms.FindParticipantAsync(room.Id, Who.GuestToken(http), Who.UserId(Context.User));
        if (me != null && Pid == null)
        {
            Context.Items["pid"] = me.Id;
            if (Online.AddOrUpdate(me.Id, 1, (_, n) => n + 1) == 1)
                await Clients.OthersInGroup(Group(room.Code)).SendAsync("ParticipantJoined", Dto(me, true));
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

        var group = Group(code);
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

    /// <summary>Тапы хомяка пачкой (клиент шлёт раз в 250 мс). Лимит — 15 тапов в секунду на игрока.</summary>
    public async Task TapHamster(int count)
    {
        if (Pid is not int pid || RoomId is not int roomId || Code is not string code || count <= 0) return;
        var allowed = Buckets.GetOrAdd(pid, _ => new TapBucket()).Take(Math.Min(count, 100));
        if (allowed == 0) return;
        var (mine, total) = await rooms.AddTapsAsync(roomId, pid, allowed);
        await Clients.Group(Group(code)).SendAsync("HamsterTapped", new { id = pid, count = allowed, mine, total });
    }

    /// <summary>Старт игры — только организатор (cookie km_host_{CODE}).</summary>
    public async Task<object> StartGame()
    {
        if (Code is not string code) return new { ok = false, error = "Нет комнаты" };
        var room = await rooms.GetByCodeAsync(code);
        if (room == null || !Who.IsHost(Context.GetHttpContext()!, room))
            return new { ok = false, error = "Старт может нажать только организатор" };
        var (endsAt, error) = await game.StartAsync(room);
        if (error != null) return new { ok = false, error };
        await Clients.Group(Group(code)).SendAsync("SwipingStarted", endsAt);
        return new { ok = true, endsAt };
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        if (Pid is int pid && Code is string code &&
            Online.AddOrUpdate(pid, 0, (_, n) => Math.Max(0, n - 1)) == 0)
            await Clients.Group(Group(code)).SendAsync("ParticipantLeft", pid);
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
