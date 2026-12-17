using KinoMatch.Web.Data;
using KinoMatch.Web.Data.Repositories;
using KinoMatch.Web.Hubs;
using KinoMatch.Web.Services;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;

var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddJsonFile("secrets.local.json", optional: true);

builder.Services.AddRazorPages(o =>
{
    o.Conventions.AuthorizePage("/Me");
    o.Conventions.AuthorizePage("/Admin", "Admin");
    o.Conventions.AddPageRoute("/Join", "/join");
});
builder.Services.AddSignalR();
// кириллица в HTML без &#x...; (разметка читается и весит меньше)
builder.Services.Configure<Microsoft.Extensions.WebEncoders.WebEncoderOptions>(o =>
    o.TextEncoderSettings = new System.Text.Encodings.Web.TextEncoderSettings(System.Text.Unicode.UnicodeRanges.All));
// ключи шифрования cookie переживают перезапуск сервиса (иначе после деплоя всех разлогинит)
builder.Services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(builder.Environment.ContentRootPath, "keys")));
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.Cookie.Name = "km_auth";
        o.Cookie.HttpOnly = true;
        o.Cookie.SameSite = SameSiteMode.Lax;
        o.LoginPath = "/auth";
        o.AccessDeniedPath = "/denied";
        o.ExpireTimeSpan = TimeSpan.FromDays(30);
        o.SlidingExpiration = true;
    });
builder.Services.AddAuthorization(o => o.AddPolicy("Admin", p => p.RequireRole("Admin")));

builder.Services.AddSingleton<Db>();
builder.Services.AddSingleton<MovieRepo>();
builder.Services.AddSingleton<RoomRepo>();
builder.Services.AddSingleton<UserRepo>();
builder.Services.AddSingleton<GameService>();
builder.Services.AddSingleton<SwipeRepo>();
builder.Services.AddSingleton<SwipeService>();
builder.Services.AddSingleton<FinalRepo>();
builder.Services.AddSingleton<FinalService>();
builder.Services.AddSingleton<WatchlistRepo>();
builder.Services.AddSingleton<CatalogStatsRepo>();
builder.Services.AddSingleton<AdminMovieRepo>();
builder.Services.AddSingleton<AdminRepo>();
builder.Services.AddSingleton<MovieImportRepo>();
builder.Services.AddSingleton<MovieImport>();
builder.Services.AddSingleton<DeckRepo>();
builder.Services.AddSingleton<SearchRepo>();
builder.Services.AddSingleton<TopRepo>();
builder.Services.AddHostedService<RoundClock>();

var app = builder.Build();

await DbInitializer.RunAsync(app.Services, app.Logger);
var movieExport = MovieImport.Locate(app.Environment.ContentRootPath, app.Configuration["Import:Path"]);
var webRoot = app.Environment.WebRootPath;
var dropped = await app.Services.GetRequiredService<MovieImportRepo>().DropMissingDemoImagesAsync(path =>
    webRoot != null && File.Exists(Path.Combine(webRoot, path.TrimStart('/'))));
if (dropped > 0) app.Logger.LogInformation("Убрано ссылок на отсутствующие демо-картинки: {Count}", dropped);
await app.Services.GetRequiredService<MovieImport>().RunAsync(movieExport);

if (!app.Environment.IsDevelopment()) app.UseExceptionHandler("/error");
app.UseStatusCodePagesWithReExecute("/404");
app.UseStaticFiles(new StaticFileOptions { OnPrepareResponse = CacheHeaders });
var movieImages = movieExport == null ? null : Path.Combine(Path.GetDirectoryName(movieExport)!, "movies");
if (movieImages != null && Directory.Exists(movieImages))
{
    var provider = new PhysicalFileProvider(movieImages);
    app.Lifetime.ApplicationStopped.Register(provider.Dispose);
    var types = new FileExtensionContentTypeProvider();
    types.Mappings.Clear();
    types.Mappings[".jpg"] = types.Mappings[".jpeg"] = "image/jpeg";
    types.Mappings[".png"] = "image/png";
    types.Mappings[".webp"] = "image/webp";
    app.UseStaticFiles(new StaticFileOptions { FileProvider = provider, RequestPath = "/imported-movies", ContentTypeProvider = types, OnPrepareResponse = CacheHeaders });
}
app.UseGuestToken();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();

app.MapRazorPages();
app.MapHub<RoomHub>("/hubs/room");

app.Run();

// Картинки фильмов и css/js с ?v= не меняются по одному URL — кэш на год; остальное (html, css/js без версии) — с проверкой.
static void CacheHeaders(StaticFileResponseContext ctx)
{
    var request = ctx.Context.Request;
    var immutable = request.Path.StartsWithSegments("/imported-movies") || request.Path.StartsWithSegments("/movies") ||
        request.Query.ContainsKey("v");
    ctx.Context.Response.Headers.CacheControl = immutable ? "public, max-age=31536000, immutable" : "no-cache";
}
