using KinoMatch.Web.Data.Repositories;
using KinoMatch.Web.Domain;
using KinoMatch.Web.Services;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace KinoMatch.Web.Pages;

// Временный кабинет (этап 2). Полный /me по design/me.html — этап 6.
public class MeModel(UserRepo users, RoomRepo rooms, GameService game) : PageModel
{
    public User? Me { get; private set; }
    public string AvatarCode { get; private set; } = "fox";
    public List<(string Code, DateTime JoinedAt, string Nick, string AvatarCode, string Color)> Nights { get; private set; } = [];

    public async Task OnGetAsync()
    {
        var id = Who.UserId(User)!.Value;
        Me = await users.GetAsync(id);
        AvatarCode = (await game.AvatarsAsync()).FirstOrDefault(a => a.Id == Me?.AvatarId)?.Code ?? "fox";
        Nights = await rooms.GetUserNightsAsync(id);
    }
}
