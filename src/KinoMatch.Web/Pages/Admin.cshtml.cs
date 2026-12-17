using KinoMatch.Web.Data.Repositories;
using KinoMatch.Web.Domain;
using KinoMatch.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace KinoMatch.Web.Pages;

public class AdminModel(MovieRepo movies, AdminMovieRepo admin, CatalogStatsRepo stats, AdminRepo site) : PageModel
{
    public List<MovieCard> Films { get; private set; } = [];
    public List<Genre> Genres { get; private set; } = [];
    public AdminSnapshot Snapshot { get; private set; } = null!;
    public List<AdminRepo.UserRow> Users { get; private set; } = [];
    public List<AdminRepo.DeckRow> Decks { get; private set; } = [];
    public List<AdminRepo.RoomRow> Rooms { get; private set; } = [];
    public List<AdminRepo.ImportRow> Imports { get; private set; } = [];
    public Dictionary<int, List<AdminRepo.DeckMovie>> DeckMovies { get; private set; } = [];
    public int? Me => Who.UserId(User);

    public async Task OnGetAsync()
    {
        Films = await movies.GetCardsAsync(admin: true);
        Genres = await movies.GetGenresAsync();
        Snapshot = await stats.AdminAsync();
        Users = await site.UsersAsync();
        Decks = await site.DecksAsync();
        DeckMovies = await site.DeckMoviesAsync(Decks.Select(d => d.Id).ToArray());
        Rooms = await site.RoomsAsync();
        Imports = await site.ImportLogAsync();
    }

    // Формы разделов «Пользователи», «Колоды», «Комнаты»: после действия возвращаемся к тому же разделу
    public async Task<IActionResult> OnPostRoleAsync(int id, bool admin)
    {
        await site.SetAdminAsync(id, admin, Me ?? 0);
        return Redirect("/admin#users");
    }

    public async Task<IActionResult> OnPostHideDeckAsync(int id)
    {
        await site.HideDeckAsync(id);
        return Redirect("/admin#decks");
    }

    public async Task<IActionResult> OnPostFeatureAsync(int id, bool on)
    {
        await site.SetFeaturedAsync(id, on ? DateOnly.FromDateTime(DateTime.UtcNow).AddDays(28) : null);
        return Redirect("/admin#decks");
    }

    public async Task<IActionResult> OnPostDeleteRoomAsync(int id)
    {
        await site.DeleteRoomAsync(id);
        return Redirect("/admin#rooms");
    }

    public async Task<IActionResult> OnPostSaveAsync([FromBody] AdminEdit? request)
    {
        if (!ModelState.IsValid || request?.Movie is not { } movie || request.Id < 0 ||
            string.IsNullOrWhiteSpace(movie.Title) || movie.AgeRating is not (0 or 6 or 12 or 16 or 18))
            return new JsonResult(new { ok = false, error = "Проверь название, год, возраст и оценки" }) { StatusCode = 400 };
        var id = await admin.SaveAsync(request.Id, movie);
        return id.HasValue ? new JsonResult(new { ok = true, id }) : new JsonResult(new { ok = false, error = "Фильм уже удалён" }) { StatusCode = 404 };
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id) => await admin.DeleteAsync(id)
        ? new JsonResult(new { ok = true })
        : new JsonResult(new { ok = false, error = "Фильм уже удалён" }) { StatusCode = 404 };

    public record AdminEdit(int Id, MovieEdit Movie);
}
