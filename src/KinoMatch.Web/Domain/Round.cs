namespace KinoMatch.Web.Domain;

public record Review(string Source, string Excerpt, string? Url);
public record MovieCard(int Id, string Title, string? OriginalTitle, int Year, int? DurationMin, int AgeRating,
    string? Logline, string? Synopsis, decimal? Imdb, decimal? Kp, int? Rt, int? Metacritic, string? Country,
    decimal Popularity, string Color, string? Poster, string[] Stills, string[] Genres, string[] Directors,
    string[] Cast, Review[] Reviews, decimal? Tmdb = null, bool Hidden = false, string[]? Characters = null);

public record MovieScore(int Id, string Color, string? Poster, int Likes, int Supers)
{
    public int Points => Likes + Supers;
}

public record Decision(int PlayerId, int MovieId, string Kind, int? Milliseconds, DateTime At)
{
    public bool Positive => Kind is "Like" or "Super";
    /// <summary>Мнение о фильме: пропуск и «Уже смотрел» в совместимость, роли и итоги не идут.</summary>
    public bool Scored => Kind is not ("Skip" or "Seen");
}

public record CardState(MovieCard? Movie, int Rated, int SupersLeft, int DeckSize, DateTime? EndsAt, string[]? Next = null);
/// <summary>Partners — игроки, которые лайкнули этот фильм раньше (им тоже уходит «единомышленник»); NewPartners — кому ачивка выдана впервые.</summary>
public record SwipeResponse(bool Ok, CardState? State, string? Error = null, bool Kindred = false, string[]? Achievements = null,
    int[]? Partners = null, int[]? NewPartners = null);

public record NightSummary(int Id, string Code, DateTime JoinedAt, string Nick, string AvatarCode, string Color,
    int Rated, int? MovieId, string? Title, string? Poster, string? Role, string Status);
public record Finalist(MovieCard Movie, int Likes, int Votes, int[] Voters);
public record FinalState(string Code, string Phase, DateTime? EndsAt, int Seconds, Finalist[] Candidates,
    IReadOnlyList<object> Participants, int[] Ready, int? Pick, MovieCard? Winner, string? Outcome,
    int[] Roulette, DateTime? FinishedAt, int[] WinnerSupporters, int TapsTotal, object? Results);
public record NightRole(string Code, string Name, string Emoji, string Color, string Quote, string Reason);
