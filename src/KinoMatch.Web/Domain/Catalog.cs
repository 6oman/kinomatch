using System.ComponentModel.DataAnnotations;

namespace KinoMatch.Web.Domain;

public record MovieGameStats(int Rated, int Likes, int Supers, int Wins, int Finals, double Seconds);
public record ShelfMovie(int Id, string Title, int Year, string Color, string? Poster, decimal Rating, int? Score,
    DateTime AddedAt, bool Star);
public record ShelfStatus(bool Saved, bool Watched, int? Score);
public record TasteEntry(string Genre, int Rated, int Liked);
public record PersonalTaste(int Rated, int Likes, int? Decade, double? Rating, TasteEntry[] Genres);
public record AdminSnapshot(Dictionary<string, int> Counts, DateTime? LastImport, int[] GamesByDay,
    AdminRoom[] Rooms, Dictionary<int, int> Supers);
public record AdminRoom(string Code, string Phase, int Players);

public sealed class MovieEdit
{
    [Required, StringLength(200)]
    public string? Title { get; set; }
    [StringLength(200)]
    public string? OriginalTitle { get; set; }
    [Range(1888, 2100)]
    public int Year { get; set; }
    [Range(1, 32767)]
    public int? DurationMin { get; set; }
    public int AgeRating { get; set; }
    [StringLength(300)]
    public string? Logline { get; set; }
    [StringLength(20000)]
    public string? Synopsis { get; set; }
    [Range(0, 10)]
    public decimal? Imdb { get; set; }
    [Range(0, 10)]
    public decimal? Kp { get; set; }
    [Range(0, 100)]
    public int? Rt { get; set; }
    public bool Hidden { get; set; }
    public string[] Genres { get; set; } = [];
}
