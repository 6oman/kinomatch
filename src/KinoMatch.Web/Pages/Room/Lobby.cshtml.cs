using KinoMatch.Web.Data.Repositories;
using KinoMatch.Web.Hubs;
using KinoMatch.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace KinoMatch.Web.Pages.Room;

/// <summary>Телефон игрока: лобби с хомяком (design/lobby.html). Свайпы — этап 4.</summary>
public class LobbyModel(RoomRepo rooms, GameService game) : PageModel
{
    public string Code { get; private set; } = "";
    public object ClientData { get; private set; } = new { };

    public async Task<IActionResult> OnGetAsync(string code, int? night)
    {
        var room = GameService.IsValidCode(code) ? await rooms.GetScreenRoomAsync(code, night, Who.UserId(User) != null) : null;
        if (room == null) return Redirect("/404?room=1");
        var me = await rooms.FindParticipantAsync(room.Id, Who.GuestToken(HttpContext), Who.UserId(User));
        if (me == null) return Redirect(night.HasValue ? "/404?room=1" : $"/j/{room.Code}");
        Code = room.Code;
        var parts = await rooms.GetParticipantsAsync(room.Id);
        var taps = await rooms.GetTapsAsync(room.Id);
        ClientData = new
        {
            code = room.Code, night = room.Id, status = room.Status, endsAt = room.EndsAt, seconds = room.SecondsTotal, me = me.Id,
            participants = parts.Select(p => RoomHub.Dto(p, p.Id == me.Id ? true : null)),
            avatars = (await game.AvatarsAsync()).Select(a => new { a.Id, a.Code, a.Name }),
            tapsTotal = taps.Values.Sum(), tapsMine = taps.GetValueOrDefault(me.Id)
        };
        return Page();
    }
}
