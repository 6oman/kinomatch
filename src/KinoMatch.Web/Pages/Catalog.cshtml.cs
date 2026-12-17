using KinoMatch.Web.Data.Repositories;
using KinoMatch.Web.Domain;
using KinoMatch.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace KinoMatch.Web.Pages;

public class CatalogModel(MovieRepo movies, WatchlistRepo lists, SearchRepo search) : PageModel
{
    public object ClientData { get; private set; } = new { };
    public bool Edit { get; private set; }

    public async Task OnGetAsync(int? edit)
    {
        Edit = edit == 1;
        var films = await movies.GetCardsAsync(admin: false);
        var user = Who.UserId(User);
        var saved = user is int id ? (await lists.GetShelfAsync(id, WatchlistRepo.Want)).Select(m => m.Id).ToArray() : [];
        ClientData = new
        {
            movies = films.Select(m => new
            {
                m.Id, m.Title, m.OriginalTitle, m.Year, m.DurationMin, m.Genres, m.AgeRating, m.Poster, m.Color,
                m.Directors, m.Cast, rating = Math.Max(m.Tmdb ?? 0, Math.Max(m.Imdb ?? 0, m.Kp ?? 0))
            }),
            genres = await movies.GetGenresAsync(visibleOnly: true), saved, signedIn = user != null
        };
    }

    /// <summary>Умный поиск: id фильмов по релевантности (GET /catalog?handler=Search&amp;q=…).</summary>
    public async Task<IActionResult> OnGetSearchAsync(string? q)
    {
        q = q?.Trim() ?? "";
        if (q.Length is 0 or > 100) return new JsonResult(Array.Empty<int>());
        return new JsonResult(await search.SearchAsync(q));
    }

    /// <summary>
    /// Фильтры каталога и /create — одна логика на сервере (MovieRepo.AddFilters):
    /// GET /catalog?handler=Filter&amp;g=id,id&amp;y=0,3&amp;l=2&amp;r=0&amp;a=4 → { ids, deck }.
    /// g — id жанров, y/l/r/a — индексы кнопок (как в DeckFilters).
    /// </summary>
    public async Task<IActionResult> OnGetFilterAsync(string? g, string? y, int l = 2, int r = 0, int a = 4)
    {
        static int[] List(string? v) => (v ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(x => int.TryParse(x, out var n) ? n : -1).Where(n => n >= 0).Distinct().Take(50).ToArray();
        var (ids, deck) = await movies.FilterAsync(new DeckFilters(List(g), List(y), l, r, a));
        return new JsonResult(new { ids, deck });
    }

    public async Task<IActionResult> OnPostSaveAsync(int movieId, bool? want, bool? watched, int? score)
    {
        if (Who.UserId(User) is not int user) return new JsonResult(new { ok = false, reason = "sign-in" }) { StatusCode = 401 };
        if (!ModelState.IsValid || movieId <= 0 || score is < 1 or > 10 || (want == null && watched == null && score == null))
            return new JsonResult(new { ok = false }) { StatusCode = 400 };
        var result = await lists.SaveAsync(user, movieId, want, watched, score);
        return result == null ? new JsonResult(new { ok = false }) { StatusCode = 404 }
            : new JsonResult(new { ok = true, status = result });
    }
}
