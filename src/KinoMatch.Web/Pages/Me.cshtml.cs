using KinoMatch.Web.Data.Repositories;
using KinoMatch.Web.Domain;
using KinoMatch.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace KinoMatch.Web.Pages;

public class MeModel(UserRepo users, RoomRepo rooms, GameService game, WatchlistRepo lists, CatalogStatsRepo stats) : PageModel
{
    public User Me { get; private set; } = null!;
    public Avatar Avatar { get; private set; } = null!;
    public List<NightSummary> Nights { get; private set; } = [];
    public List<ShelfMovie> Want { get; private set; } = [];
    public List<ShelfMovie> Seen { get; private set; } = [];
    public int[] Missed { get; private set; } = [];
    public PersonalTaste Taste { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync()
    {
        if (Who.UserId(User) is not int id || await users.GetAsync(id) is not { } account) return Challenge();
        Me = account;
        var avatars = await game.AvatarsAsync();
        Avatar = avatars.FirstOrDefault(a => a.Id == Me.AvatarId) ?? avatars.First(a => a.Code == "fox");
        Nights = await rooms.GetUserNightsAsync(id);
        Want = await lists.GetShelfAsync(id, WatchlistRepo.Want);
        Seen = await lists.GetShelfAsync(id, WatchlistRepo.Seen);
        Missed = await lists.GetMissedAsync(id);
        Taste = await stats.TasteAsync(id);
        return Page();
    }
}
