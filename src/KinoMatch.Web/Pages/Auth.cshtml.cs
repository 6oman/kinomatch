using System.Security.Claims;
using System.Text.RegularExpressions;
using KinoMatch.Web.Data.Repositories;
using KinoMatch.Web.Domain;
using KinoMatch.Web.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace KinoMatch.Web.Pages;

public class AuthModel(UserRepo users, RoomRepo rooms, GameService game) : PageModel
{
    private static readonly PasswordHasher<User> Hasher = new();
    public const string LoginError = "Неверная почта или пароль";

    public string Mode { get; private set; } = "login";     // login | register
    public bool After { get; private set; }                 // ?m=after — «сохрани этот вечер»
    public NightSummary? Night { get; private set; }
    public List<Avatar> Avatars { get; private set; } = [];
    public Avatar RegAvatar { get; private set; } = null!;
    public string RegColor { get; private set; } = "soda";

    public string? FormError { get; private set; }          // общая ошибка входа
    public Dictionary<string, string> FieldErrors { get; } = [];
    public string Email { get; private set; } = "";
    public string Nick { get; private set; } = "";
    public int? NightId { get; private set; }
    public string? ReturnUrl { get; private set; }

    public async Task OnGetAsync(string? m, string? returnUrl, int? night)
    {
        ReturnUrl = returnUrl;
        NightId = night;
        Mode = m is "register" or "after" ? "register" : "login";
        After = m == "after";
        await LoadAsync();
        if (After && Night is { } n) Nick = n.Nick;
    }

    public async Task<IActionResult> OnPostAsync(string? mode, bool after, string? email, string? password, string? nick,
        int avatarId, string? color, string? returnUrl, int? night)
    {
        Mode = mode == "register" ? "register" : "login";
        After = after;
        NightId = night;
        ReturnUrl = returnUrl;
        Email = (email ?? "").Trim();
        Nick = (nick ?? "").Trim();
        password ??= "";

        if (Email.Length == 0) FieldErrors["email"] = "Введи почту";
        else if (Email.Length > 200 || !Regex.IsMatch(Email, @"^[^@\s]+@[^@\s]+\.[^@\s]+$")) FieldErrors["email"] = "Похоже, в почте опечатка";
        if (password.Length == 0) FieldErrors["pass"] = "Введи пароль";

        if (Mode == "login")
        {
            if (FieldErrors.Count == 0)
            {
                var user = await users.FindByEmailAsync(Email);
                // одна общая ошибка: не подсказываем, существует ли почта
                if (user == null || Hasher.VerifyHashedPassword(user, user.PasswordHash, password) == PasswordVerificationResult.Failed)
                    FormError = LoginError;
                else
                {
                    await SignInAsync(user);
                    return LocalRedirect(Url.IsLocalUrl(returnUrl) ? returnUrl! : "/me");
                }
            }
            await LoadAsync();
            return Page();
        }

        if (password.Length is > 0 and < 8) FieldErrors["pass"] = "Нужно хотя бы 8 символов";
        if (password.Length > 100) FieldErrors["pass"] = "Слишком длинный пароль";
        if (Nick.Length == 0) FieldErrors["nick"] = "Придумай ник";
        else if (Nick.Length > 16) FieldErrors["nick"] = "До 16 символов";
        await LoadAsync();
        var avatar = Avatars.FirstOrDefault(a => a.Id == avatarId) ?? RegAvatar;
        RegAvatar = avatar;
        RegColor = GameService.Colors.Contains(color) ? color! : RegColor;
        if (FieldErrors.Count > 0) return Page();

        var hash = Hasher.HashPassword(null!, password);
        var id = await users.CreateAsync(Email, hash, Nick, avatar.Id, RegColor, Who.GuestToken(HttpContext));
        if (id == null)
        {
            FieldErrors["email"] = "Эта почта уже занята — войди в аккаунт";
            return Page();
        }
        await SignInAsync((await users.GetAsync(id.Value))!);
        return LocalRedirect("/me");
    }

    public async Task<IActionResult> OnPostLogoutAsync()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return LocalRedirect("/");
    }

    private async Task LoadAsync()
    {
        Avatars = await game.AvatarsAsync();
        if (Who.GuestToken(HttpContext) is { } g) Night = await rooms.GetLastGuestNightAsync(g, NightId);
        RegAvatar = Avatars.FirstOrDefault(a => a.Code == Night?.AvatarCode) ?? Avatars.First(a => a.Code == "fox");
        RegColor = Night?.Color ?? "soda";
    }

    private async Task SignInAsync(User user)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTypes.Name, user.Nickname),
            new(ClaimTypes.Email, user.Email)
        };
        claims.AddRange((await users.GetRolesAsync(user.Id)).Select(r => new Claim(ClaimTypes.Role, r)));
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme));
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal,
            new AuthenticationProperties { IsPersistent = true });
    }
}
