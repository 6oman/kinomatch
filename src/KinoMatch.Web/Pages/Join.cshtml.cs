using KinoMatch.Web.Data.Repositories;
using KinoMatch.Web.Domain;
using KinoMatch.Web.Hubs;
using KinoMatch.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace KinoMatch.Web.Pages;

/// <summary>Вход в комнату с телефона (design/join.html): /j/{code} из QR и /join с вводом кода.</summary>
public class JoinModel(RoomRepo rooms, UserRepo users, GameService game) : PageModel
{
    public Domain.Room? Room { get; private set; }
    public string? CodeError { get; private set; }
    public string EnteredCode { get; private set; } = "";
    public List<Participant> Participants { get; private set; } = [];
    public List<Avatar> Avatars { get; private set; } = [];
    public User? Me { get; private set; }
    public bool IsFull => Participants.Count >= GameService.MaxPlayers;
    public object ClientData { get; private set; } = new { };

    public async Task<IActionResult> OnGetAsync(string? code)
    {
        code = (code ?? Request.Query["code"].ToString()).Trim().ToUpperInvariant();
        if (code.Length == 0) return Page();
        EnteredCode = code;
        Room = GameService.IsValidCode(code) ? await rooms.GetByCodeAsync(code) : null;
        if (Room == null)
        {
            CodeError = code.Length == 4 ? "Комнаты с таким кодом нет — проверь буквы" : "Код — это 4 латинские буквы, например KINO";
            return Page();
        }
        if (!string.Equals(Request.Path.Value, $"/j/{Room.Code}", StringComparison.Ordinal))
            return Redirect($"/j/{Room.Code}");

        var uid = Who.UserId(User);
        if (await rooms.FindParticipantAsync(Room.Id, Who.GuestToken(HttpContext), uid) != null)
            return Redirect($"/room/{Room.Code}");

        Participants = await rooms.GetParticipantsAsync(Room.Id);
        Avatars = await game.AvatarsAsync();
        Me = uid is int id ? await users.GetAsync(id) : null;
        // свой зверёк занят другим зарегистрированным — на эту игру выбирает другого
        var ownHolder = Me?.AvatarId is int own ? Participants.FirstOrDefault(p => p.AvatarId == own) : null;
        ClientData = new
        {
            code = Room.Code, status = Room.Status, max = GameService.MaxPlayers,
            avatars = Avatars.Select(a => new { a.Id, a.Code, a.Name }),
            colors = GameService.Colors,
            participants = Participants.Select(p => RoomHub.Dto(p)),
            me = Me == null ? null : new
            {
                nick = Me.Nickname, avatarId = Me.AvatarId, color = Me.AvatarColor,
                ownBlocked = ownHolder is { UserId: not null }
            }
        };
        return Page();
    }
}
