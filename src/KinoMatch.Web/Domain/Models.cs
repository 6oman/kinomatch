namespace KinoMatch.Web.Domain;

public record Avatar(int Id, string Code, string Name, string SvgPath);

public record Genre(int Id, string Name);

/// <summary>Короткая карточка фильма для выбора колоды (create) и превью.</summary>
public record MovieLite(int Id, string Title, int Year, int? DurationMin, int AgeRating,
    decimal? Imdb, decimal? Kp, string Color, string? Poster, int[] GenreIds, decimal? Tmdb = null)
{
    public decimal Rating => Math.Max(Tmdb ?? 0, Math.Max(Imdb ?? 0, Kp ?? 0));
}

/// <summary>Fan — 3 фильма на плитке колоды; Extra — ещё 2 других фильма для боковых карт превью.</summary>
public record Collection(int Id, string Name, string Color, int Count, List<MovieLite> Fan, List<MovieLite> Extra);

/// <summary>Фильтры «Своей колоды». Индексы совпадают с кнопками в create.html.</summary>
public record DeckFilters(int[] Genres, int[] Years, int Len, int Rate, int Age)
{
    public static readonly (int Lo, int Hi)[] YearRanges = [(1888, 1989), (1990, 1999), (2000, 2009), (2010, 2019), (2020, 2100)];
    public static readonly int?[] LenMax = [90, 120, null];
    public static readonly decimal[] RateMin = [0, 6, 7, 8];
    public static readonly int[] AgeMax = [0, 6, 12, 16, 18];
    public static DeckFilters Any => new([], [], 2, 0, 4);
}

public record Room(int Id, string Code, Guid HostToken, string Status, string Mode, string DeckSource,
    int? CollectionId, string? CollectionName, int DeckSize, int SecondsTotal,
    DateTime CreatedAt, DateTime? EndsAt);

public record Participant(int Id, int RoomId, int? UserId, Guid? GuestToken, string Nickname,
    int AvatarId, string AvatarCode, string Color, DateTime JoinedAt);

public record User(int Id, string Email, string PasswordHash, string Nickname, int? AvatarId, string AvatarColor, DateTime CreatedAt = default);

/// <summary>Колода пользователя для страницы /decks. Posters — до трёх постеров для «веера».</summary>
public record UserDeck(int Id, string Name, string Color, bool IsPublic, bool Mine, string Author, int Count, string[] Posters);

/// <summary>Строка топа: Score — очки или % побед, Total — из скольких (оценок/игр), Hits — лайков/побед.</summary>
public record TopRow(int MovieId, int Score, int Total, int Hits);
public record TopGenreRow(string Genre, int MovieId, int Score, int Place);
public record TopTotals(int Games, int Ratings, int Matches, int Players);
public record TopBoard(TopTotals Totals, List<TopRow> Liked, List<TopRow> Winners, List<TopGenreRow> Genres);
