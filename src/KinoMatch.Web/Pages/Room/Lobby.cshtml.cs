using KinoMatch.Web.Data.Repositories;
using KinoMatch.Web.Hubs;
using KinoMatch.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using QRCoder;

namespace KinoMatch.Web.Pages.Room;

/// <summary>Телефон игрока: лобби с Хрумки (design/lobby.html). Свайпы — этап 4.</summary>
public class LobbyModel(RoomRepo rooms, GameService game, IConfiguration cfg) : PageModel
{
    public string Code { get; private set; } = "";
    public bool Organizer { get; private set; }
    public string JoinUrl { get; private set; } = "";
    public object ClientData { get; private set; } = new { };

    public async Task<IActionResult> OnGetAsync(string code, int? night)
    {
        var room = GameService.IsValidCode(code) ? await rooms.GetScreenRoomAsync(code, night, Who.UserId(User) != null) : null;
        if (room == null) return Redirect("/404?room=1");
        var me = await rooms.FindParticipantAsync(room.Id, Who.GuestToken(HttpContext), Who.UserId(User));
        if (me == null) return Redirect(night.HasValue ? "/404?room=1" : $"/j/{room.Code}");
        Code = room.Code;
        Organizer = Who.IsHost(HttpContext, room);   // «Организую и играю»: у этого телефона есть cookie организатора
        JoinUrl = $"{BaseUrl()}/j/{room.Code}";
        var parts = await rooms.GetParticipantsAsync(room.Id);
        var taps = await rooms.GetTapsAsync(room.Id);
        ClientData = new
        {
            code = room.Code, night = room.Id, organizer = Organizer, joinUrl = JoinUrl, status = room.Status, endsAt = room.EndsAt, seconds = room.SecondsTotal, me = me.Id,
            participants = parts.Select(p => RoomHub.Dto(p, p.Id == me.Id ? true : null)),
            avatars = (await game.AvatarsAsync()).Select(a => new { a.Id, a.Code, a.Name }),
            tapsTotal = taps.Values.Sum(), tapsMine = taps.GetValueOrDefault(me.Id)
        };
        return Page();
    }

    /// <summary>QR-код входа в комнату — картинка грузится, только когда игрок открыл окно «Позвать друзей».</summary>
    public IActionResult OnGetQr(string code)
    {
        if (!GameService.IsValidCode(code)) return NotFound();
        using var qr = new QRCodeGenerator().CreateQrCode($"{BaseUrl()}/j/{code.ToUpperInvariant()}", QRCodeGenerator.ECCLevel.M);
        Response.Headers.CacheControl = "public, max-age=86400";
        return File(new PngByteQRCode(qr).GetGraphic(10), "image/png");
    }

    private string BaseUrl() => cfg["PublicBaseUrl"] is { Length: > 0 } b ? b.TrimEnd('/') : $"{Request.Scheme}://{Request.Host}";
}
