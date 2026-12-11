using KinoMatch.Web.Data.Repositories;
using KinoMatch.Web.Domain;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace KinoMatch.Web.Pages;

/// <summary>/top — «Топ КиноМэтча»: статистика по всем играм (TopRepo → VIEW v_movie_stats).</summary>
public class TopModel(TopRepo top, MovieRepo movies) : PageModel
{
    public TopBoard Board { get; private set; } = null!;
    public Dictionary<int, MovieLite> Movies { get; private set; } = [];

    public async Task OnGetAsync()
    {
        Board = await top.BoardAsync();
        Movies = (await movies.GetCatalogLiteAsync()).ToDictionary(m => m.Id);
    }
}
