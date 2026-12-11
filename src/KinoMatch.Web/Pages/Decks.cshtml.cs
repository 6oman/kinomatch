using KinoMatch.Web.Data.Repositories;
using KinoMatch.Web.Domain;
using KinoMatch.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace KinoMatch.Web.Pages;

/// <summary>/decks — «Свои колоды»: мои колоды и публичные колоды других игроков. Играть — POST на /create с collection=id.</summary>
public class DecksModel(DeckRepo decks) : PageModel
{
    public List<UserDeck> Mine { get; private set; } = [];
    public List<UserDeck> Public { get; private set; } = [];
    public bool SignedIn { get; private set; }

    public async Task OnGetAsync()
    {
        var user = Who.UserId(User);
        SignedIn = user != null;
        var all = await decks.ListAsync(user);
        Mine = all.Where(d => d.Mine).ToList();
        Public = all.Where(d => !d.Mine).ToList();
    }

    /// <summary>Сохранение колоды из каталога (fetch из catalog.js). ids — id фильмов через запятую.</summary>
    public async Task<IActionResult> OnPostSaveAsync(string? name, bool isPublic, string? ids)
    {
        if (Who.UserId(User) is not int user) return new JsonResult(new { ok = false, reason = "sign-in" }) { StatusCode = 401 };
        name = name?.Trim() ?? "";
        var movieIds = (ids ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(x => int.TryParse(x, out var id) ? id : 0).Where(id => id > 0).Distinct().Take(DeckRepo.MaxMovies).ToArray();
        string? error = name.Length == 0 ? "Придумай название колоды"
            : name.Length > DeckRepo.MaxName ? $"Название — не длиннее {DeckRepo.MaxName} символов"
            : movieIds.Length < DeckRepo.MinMovies ? $"Отметь хотя бы {DeckRepo.MinMovies} фильмов" : null;
        if (error == null)
        {
            var (id, saveError) = await decks.SaveAsync(user, name, isPublic, movieIds);
            if (id != null) return new JsonResult(new { ok = true, id });
            error = saveError;
        }
        return new JsonResult(new { ok = false, error }) { StatusCode = 400 };
    }

    public async Task<IActionResult> OnPostPublicAsync(int id, bool isPublic)
    {
        if (Who.UserId(User) is not int user) return Challenge();
        await decks.SetPublicAsync(user, id, isPublic);
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        if (Who.UserId(User) is not int user) return Challenge();
        await decks.DeleteAsync(user, id);
        return RedirectToPage();
    }
}
