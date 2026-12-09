using KinoMatch.Web.Data.Repositories;
using KinoMatch.Web.Domain;
using KinoMatch.Web.Hubs;
using KinoMatch.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using QRCoder;

namespace KinoMatch.Web.Pages.Room;

/// <summary>Экран организатора на проекторе: лобби с QR (design/host-lobby.html).</summary>
public class HostModel(RoomRepo rooms, IConfiguration cfg) : PageModel
{
    public Domain.Room Room { get; private set; } = null!;
    public string JoinUrl { get; private set; } = "";
    public string SiteHost { get; private set; } = "";
    public string QrDataUri { get; private set; } = "";
    public string DeckName { get; private set; } = "";
    public object ClientData { get; private set; } = new { };

    public async Task<IActionResult> OnGetAsync(string code, int? night)
    {
        var room = GameService.IsValidCode(code) ? await rooms.GetScreenRoomAsync(code, night, Who.UserId(User) != null) : null;
        if (room == null) return Redirect("/404?room=1");
        if (!Who.IsHost(HttpContext, room)) return Redirect($"/j/{room.Code}");
        Room = room;

        var baseUrl = cfg["PublicBaseUrl"] is { Length: > 0 } b ? b.TrimEnd('/') : $"{Request.Scheme}://{Request.Host}";
        JoinUrl = $"{baseUrl}/j/{room.Code}";
        SiteHost = new Uri(baseUrl).Authority;
        using var qr = new QRCodeGenerator().CreateQrCode(JoinUrl, QRCodeGenerator.ECCLevel.M);
        QrDataUri = "data:image/png;base64," + Convert.ToBase64String(new PngByteQRCode(qr).GetGraphic(12));

        DeckName = room.DeckSource switch
        {
            "preset" => room.CollectionName ?? "Подборка",
            "filters" => "Своя колода",
            "picked" => "Своя подборка",
            _ => "Наугад"
        };
        var parts = await rooms.GetParticipantsAsync(room.Id);
        var taps = await rooms.GetTapsAsync(room.Id);
        ClientData = new
        {
            code = room.Code, night = room.Id, status = room.Status, endsAt = room.EndsAt, seconds = room.SecondsTotal,
            participants = parts.Select(p => RoomHub.Dto(p)), tapsTotal = taps.Values.Sum()
        };
        return Page();
    }

    public static string Clock(int seconds) => $"{seconds / 60}:{seconds % 60:00}";
}
