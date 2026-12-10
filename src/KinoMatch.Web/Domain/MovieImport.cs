namespace KinoMatch.Web.Domain;

public sealed record MovieExport(int TmdbId, string? ImdbId, string? Title, string? OriginalTitle, int Year,
    int? DurationMin, int? AgeRating, string[]? Genres, string[]? Countries, string? Logline, string? Synopsis,
    string? Director, ExportActor[]? Cast, ExportRatings? Ratings, decimal Popularity, string? Poster,
    string[]? Stills, Review[]? Reviews, string? OriginalLanguage = null, int? VoteCount = null);

public sealed record ExportActor(string? Name, string? Character);
public sealed record ExportRatings(decimal? Tmdb, decimal? Imdb, decimal? Kp, int? Rt, int? Metacritic);

public sealed record ImportedMovie(int TmdbId, string? ImdbId, string Title, string? OriginalTitle, int Year,
    int? DurationMin, int AgeRating, string[] Genres, string? Country, string? Logline, string? Synopsis,
    string? Director, ExportActor[] Cast, ExportRatings Ratings, decimal Popularity, string Color,
    string? Poster, string[] Stills, Review[] Reviews, string? OriginalLanguage = null, int? VoteCount = null);
