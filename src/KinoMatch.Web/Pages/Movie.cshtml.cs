using KinoMatch.Web.Data.Repositories;
using KinoMatch.Web.Domain;
using KinoMatch.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace KinoMatch.Web.Pages;

public class MovieModel(MovieRepo movies, CatalogStatsRepo stats, WatchlistRepo lists) : PageModel
{
    public MovieCard Film { get; private set; } = null!;
    public List<MovieLite> Similar { get; private set; } = [];
    public MovieGameStats Stats { get; private set; } = null!;
    public ShelfStatus Status { get; private set; } = new(false, false, null);
    public bool SignedIn { get; private set; }
    public async Task<IActionResult> OnGetAsync(int id)
    {
        if (await movies.GetCardAsync(id) is not { } movie) return NotFound();
        Film = movie;
        Similar = await movies.SimilarAsync(id);
        Stats = await stats.MovieAsync(id);
        if (Who.UserId(User) is int user)
        {
            SignedIn = true;
            Status = await lists.GetStatusAsync(user, id);
        }
        return Page();
    }
}
