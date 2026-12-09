namespace KinoMatch.Web.Domain;

public record Review(string Source, string Excerpt, string? Url);
public record MovieCard(int Id, string Title, string? OriginalTitle, int Year, int? DurationMin, int AgeRating,
    string? Logline, string? Synopsis, decimal? Imdb, decimal? Kp, int? Rt, int? Metacritic, string? Country,
    decimal Popularity, string Color, string? Poster, string[] Stills, string[] Genres, string[] Directors,
    string[] Cast, Review[] Reviews);

public record MovieScore(int Id, string Color, string? Poster, int Likes, int Supers)
{
    public int Points => Likes + Supers;
}

public record Decision(int PlayerId, int MovieId, string Kind, int? Milliseconds, DateTime At)
{
    public bool Positive => Kind is "Like" or "Super";
}

public record CardState(MovieCard? Movie, int Rated, int SupersLeft, int DeckSize, DateTime? EndsAt);
public record SwipeResponse(bool Ok, CardState? State, string? Error = null, bool Kindred = false, string[]? Achievements = null);
