using KinoMatch.Web.Data.Repositories;
using KinoMatch.Web.Domain;
using KinoMatch.Web.Hubs;
using KinoMatch.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.SignalR;
using QRCoder;

namespace KinoMatch.Web.Pages.Room;

/// <summary>Экран организатора на проекторе: лобби с QR (design/host-lobby.html).</summary>
/// <remarks>Без antiforgery: POST «Сыграть ещё раз» идёт из статичного экрана итогов, а права хоста
/// проверяет cookie с SameSite=Lax, который не уходит с чужих сайтов.</remarks>
[IgnoreAntiforgeryToken]
public class HostModel(RoomRepo rooms, IConfiguration cfg, GameService game, IHubContext<RoomHub> hub) : PageModel
{
    public Domain.Room Room { get; private set; } = null!;
    public string JoinUrl { get; private set; } = "";
    public string SiteHost { get; private set; } = "";
    public string QrDataUri { get; private set; } = "";
    public string DeckName { get; private set; } = "";
    public object ClientData { get; private set; } = new { };

    public async Task<IActionResult> OnGetAsync(string code, int? night)
    {
        var room = GameService.IsValidCode(code) ? await rooms.GetScreenRoomAsync(code, night, Who.UserId(User) != null) : null;
        if (room == null) return Redirect("/404?room=1");
        if (!Who.IsHost(HttpContext, room)) return Redirect($"/j/{room.Code}");
        Room = room;

        var baseUrl = cfg["PublicBaseUrl"] is { Length: > 0 } b ? b.TrimEnd('/') : $"{Request.Scheme}://{Request.Host}";
        JoinUrl = $"{baseUrl}/j/{room.Code}";
        SiteHost = new Uri(baseUrl).Authority;
        using var qr = new QRCodeGenerator().CreateQrCode(JoinUrl, QRCodeGenerator.ECCLevel.M);
        QrDataUri = "data:image/png;base64," + Convert.ToBase64String(new PngByteQRCode(qr).GetGraphic(12));

        DeckName = room.DeckSource switch
        {
            "preset" => room.CollectionName ?? "Подборка",
            "filters" => "Своя колода",
            "picked" => "Своя подборка",
            "personal" => "Новое для тебя",
            _ => "Наугад"
        };
        var parts = await rooms.GetParticipantsAsync(room.Id);
        var taps = await rooms.GetTapsAsync(room.Id);
        ClientData = new
        {
            code = room.Code, night = room.Id, status = room.Status, endsAt = room.EndsAt, seconds = room.SecondsTotal,
            participants = parts.Select(p => RoomHub.Dto(p)), tapsTotal = taps.Values.Sum()
        };
        return Page();
    }

    /// <summary>«Сыграть ещё раз»: новая комната с тем же типом колоды без уже показанных фильмов.
    /// Игроки заходят в неё сами — телефоны получают код событием NextRoom.</summary>
    public async Task<IActionResult> OnPostReplayAsync(string code, int? night)
    {
        var room = GameService.IsValidCode(code) ? await rooms.GetScreenRoomAsync(code, night, true) : null;
        if (room == null) return Redirect("/404?room=1");
        if (!Who.IsHost(HttpContext, room)) return Redirect($"/j/{room.Code}");
        var (filters, lastNight) = await rooms.GetReplayDeckAsync(room.Id);
        var tokens = Request.Cookies.Where(c => c.Key.StartsWith("km_host_"))
            .Select(c => Guid.TryParse(c.Value, out var t) ? t : Guid.Empty).Where(t => t != Guid.Empty).ToArray();
        var shown = lastNight.Union(await rooms.ShownToHostAsync(tokens)).ToArray();
        var req = room.DeckSource switch
        {
            "preset" => new DeckRequest("preset", room.CollectionId, null, [], "none", room.DeckSize, shown),
            "filters" when filters != null => new DeckRequest("filters", null, filters, [], "none", room.DeckSize, shown),
            _ => new DeckRequest("random", null, null, [], "none", room.DeckSize, shown) // своя подборка повторяется — берём «Наугад»
        };
        var res = await game.CreateRoomAsync(req, Who.UserId(User));
        if (res.Code == null) return Redirect("/create");
        Response.Cookies.Append(Who.HostCookie(res.Code), res.HostToken.ToString(), new CookieOptions
        {
            HttpOnly = true, SameSite = SameSiteMode.Lax, Secure = Request.IsHttps, IsEssential = true,
            Expires = DateTimeOffset.UtcNow.AddDays(1)
        });
        await hub.Clients.Group(RoomHub.Group(room.Id)).SendAsync("NextRoom", res.Code);
        // организатор сам играл с телефона — ведём его в новую комнату игроком, а не на проектор
        var played = await rooms.FindParticipantAsync(room.Id, Who.GuestToken(HttpContext), Who.UserId(User)) != null;
        return Redirect(played ? $"/j/{res.Code}" : $"/room/{res.Code}/host");
    }

    public static string Clock(int seconds) => $"{seconds / 60}:{seconds % 60:00}";
}
