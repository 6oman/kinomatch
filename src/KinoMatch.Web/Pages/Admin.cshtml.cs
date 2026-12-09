using KinoMatch.Web.Data.Repositories;
using KinoMatch.Web.Domain;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace KinoMatch.Web.Pages;

public class AdminModel(MovieRepo movies, AdminMovieRepo admin, CatalogStatsRepo stats) : PageModel
{
    public List<MovieCard> Films { get; private set; } = [];
    public List<Genre> Genres { get; private set; } = [];
    public AdminSnapshot Snapshot { get; private set; } = null!;

    public async Task OnGetAsync()
    {
        Films = await movies.GetCardsAsync(admin: true);
        Genres = await movies.GetGenresAsync();
        Snapshot = await stats.AdminAsync();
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
