using System.Security.Claims;

namespace KinoMatch.Web.Services;

/// <summary>Кто пришёл: гостевой токен (cookie GuestToken), пользователь (cookie-авторизация), хост комнаты (cookie km_host_{CODE}).</summary>
public static class Who
{
    public const string GuestCookie = "GuestToken";
    public static string HostCookie(string code) => "km_host_" + code.ToUpperInvariant();

    public static Guid? GuestToken(HttpContext ctx) =>
        Guid.TryParse(ctx.Request.Cookies[GuestCookie], out var g) ? g : ctx.Items[GuestCookie] as Guid?;

    public static int? UserId(ClaimsPrincipal? user) =>
        int.TryParse(user?.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    public static bool IsHost(HttpContext ctx, Domain.Room room) =>
        Guid.TryParse(ctx.Request.Cookies[HostCookie(room.Code)], out var t) && t == room.HostToken;

    /// <summary>Middleware: у каждого посетителя есть GuestToken (нужен, чтобы гостевые игры перешли в аккаунт).</summary>
    public static IApplicationBuilder UseGuestToken(this IApplicationBuilder app) => app.Use(async (ctx, next) =>
    {
        if (!Guid.TryParse(ctx.Request.Cookies[GuestCookie], out _))
        {
            var g = Guid.NewGuid();
            ctx.Items[GuestCookie] = g; // доступен уже в этом запросе
            ctx.Response.Cookies.Append(GuestCookie, g.ToString(), new CookieOptions
            {
                HttpOnly = true, IsEssential = true, SameSite = SameSiteMode.Lax, Secure = ctx.Request.IsHttps,
                Expires = DateTimeOffset.UtcNow.AddYears(1)
            });
        }
        await next();
    });
}
