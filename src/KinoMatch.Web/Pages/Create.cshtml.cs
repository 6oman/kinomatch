using KinoMatch.Web.Data.Repositories;
using KinoMatch.Web.Domain;
using KinoMatch.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace KinoMatch.Web.Pages;

public class CreateModel(MovieRepo movies, GameService game, DeckRepo decks) : PageModel
{
    public object ClientData { get; private set; } = new { };

    public async Task OnGetAsync() => await LoadAsync(null);

    /// <summary>
    /// Поля формы — индексы кнопок из дизайна: deck (0 — «Наугад», 1..k — подборки, последняя — «Своя колода»),
    /// tab (f — по фильтрам, p — выбрать фильмы), g/y — жанры/годы, l/r/a — длительность/оценка/возраст, s — размер,
    /// fill — чем добрать, picks — id выбранных фильмов через запятую.
    /// collection — id колоды со страницы /decks (своя или публичная колода игрока): играем всю колоду целиком.
    /// </summary>
    public async Task<IActionResult> OnPostAsync(int deck, string? tab, int[] g, int[] y, int l, int r, int a, int s,
        string? fill, string? picks, int? collection, string? mode)
    {
        var collections = await movies.GetCollectionsAsync();
        var genres = await movies.GetGenresAsync(visibleOnly: true);
        var size = s >= 0 && s < GameService.DeckSizes.Length ? GameService.DeckSizes[s] : 20;
        var filters = new DeckFilters(g.Where(i => i >= 0 && i < genres.Count).Select(i => genres[i].Id).ToArray(), y, l, r, a);
        var pickedIds = (picks ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(x => int.TryParse(x, out var id) ? id : 0).Where(id => id > 0).Distinct().Take(40).ToArray();

        DeckRequest req;
        if (collection is int deckId)
        {
            if (await decks.PlayableCountAsync(deckId, Who.UserId(User)) is not int count) return NotFound();
            req = new DeckRequest("preset", deckId, null, [], "none", GameService.DeckSizes.FirstOrDefault(x => x >= count, 40));
        }
        // порядок плиток: 0 «Наугад», подборки сайта, «Новое для тебя» (только со входом), «Своя колода»
        var me = Who.UserId(User);
        var ownDeck = collections.Count + (me == null ? 1 : 2);
        if (deck >= 1 && deck <= collections.Count)
            req = new DeckRequest("preset", collections[deck - 1].Id, null, [], "none", size);
        else if (me != null && deck == collections.Count + 1)
            req = new DeckRequest("personal", null, null, [], "none", size);
        else if (deck == ownDeck)
            req = tab == "p"
                ? new DeckRequest("picked", null, filters, pickedIds, fill is "rand" or "filters" or "none" ? fill : "rand", size)
                : new DeckRequest("filters", null, filters, [], "none", size);
        else
            req = new DeckRequest("random", null, null, [], "none", size);

        var res = await game.CreateRoomAsync(req, Who.UserId(User));
        if (res.Code == null)
        {
            await LoadAsync(res.Error);
            return Page();
        }

        Response.Cookies.Append(Who.HostCookie(res.Code), res.HostToken.ToString(), new CookieOptions
        {
            HttpOnly = true, SameSite = SameSiteMode.Lax, Secure = Request.IsHttps, IsEssential = true,
            Expires = DateTimeOffset.UtcNow.AddDays(1)
        });
        // «Организую и играю»: организатор сам выбирает ник и зверька, как игрок; «Старт» у него в лобби
        return Redirect(mode == "phone" ? $"/j/{res.Code}" : $"/room/{res.Code}/host");
    }

    private async Task LoadAsync(string? error)
    {
        var catalog = await movies.GetCatalogLiteAsync();
        var eligible = await movies.DeckEligibleAsync();
        var byId = catalog.ToDictionary(m => m.Id);
        var personal = Who.UserId(User) is int me ? await movies.PersonalAsync(me, 40) : null;
        ClientData = new
        {
            personal = personal is null ? null : new
            {
                count = personal.Count,
                fan = personal.Take(3).Select(id => Lite(byId[id], true)),
                extra = personal.Skip(3).Take(2).Select(id => Lite(byId[id], true))
            },
            movies = catalog.Select(m => Lite(m, eligible.Contains(m.Id))),
            collections = (await movies.GetCollectionsAsync()).Select(c => new
            {
                c.Id, c.Name, c.Color, c.Count, c.Featured, fan = c.Fan.Select(m => Lite(m, true)), extra = c.Extra.Select(m => Lite(m, true))
            }),
            genres = await movies.GetGenresAsync(visibleOnly: true),
            randomMinRating = MovieRepo.RandomMinRating,
            error
        };
    }

    // ok — фильм годится для «Наугад»/фильтров (постер, язык, число голосов); create.js считает по нему «подходит N»
    private static object Lite(MovieLite m, bool ok) => new
    {
        m.Id, m.Title, m.Year, m.DurationMin, m.AgeRating, m.Rating, m.Color, m.Poster, m.GenreIds, ok
    };
}
