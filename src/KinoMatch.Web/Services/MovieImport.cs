using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using KinoMatch.Web.Data.Repositories;
using KinoMatch.Web.Domain;

namespace KinoMatch.Web.Services;

public sealed class MovieImport(MovieImportRepo repo, ILogger<MovieImport> logger)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly string[] Colors = ["sky", "soda", "pink", "corn", "coral"];
    private static readonly string[] ImageExtensions = [".jpg", ".jpeg", ".png", ".webp"];
    private const string HashKey = "movies_json_hash";
    public const int MaxStills = 3;

    public static string? Locate(string contentRoot, string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured)) return Path.GetFullPath(configured, contentRoot);
        string[] candidates =
        [
            Path.Combine(contentRoot, "data", "movies.json"),
            Path.Combine(contentRoot, "../../data/movies.json"),
            Path.Combine(contentRoot, "../../../data/movies.json"),
            Path.Combine(contentRoot, "../../../tools/Import/data/movies.json"),
            Path.Combine(contentRoot, "../../tools/Import/data/movies.json"),
            Path.Combine(AppContext.BaseDirectory, "data", "movies.json")
        ];
        return candidates.Select(Path.GetFullPath).FirstOrDefault(File.Exists);
    }

    // Меняется при правке логики синхронизации, чтобы тот же movies.json применился заново.
    private const string SyncVersion = "sync-v1:";

    /// <summary>
    /// Пустой каталог (меньше порога) — полный импорт. Иначе — добавочная синхронизация по TMDB ID:
    /// новые фильмы добавляются, у существующих обновляются метаданные и картинки; ничего не удаляется.
    /// Повторный старт с тем же файлом пропускается по хешу.
    /// </summary>
    public async Task RunAsync(string? path)
    {
        if (path == null || !File.Exists(path))
        {
            logger.LogInformation("Файл data/movies.json отсутствует. Используется текущий каталог.");
            return;
        }

        var started = DateTime.UtcNow;
        try
        {
            var bytes = await File.ReadAllBytesAsync(path);
            var hash = SyncVersion + Convert.ToHexString(SHA256.HashData(bytes));
            var sync = await repo.CountAsync() >= MovieImportRepo.Threshold;
            if (sync && await repo.GetStateAsync(HashKey) == hash) return;

            var records = JsonSerializer.Deserialize<MovieExport?[]>(bytes, Json) ??
                throw new JsonException("Ожидался массив фильмов.");
            var directory = Path.GetDirectoryName(path)!;
            var valid = records.Select(record => Normalize(record, directory)).OfType<ImportedMovie>()
                .DistinctBy(movie => movie.TmdbId).ToArray();
            var inserted = await repo.ImportAsync(valid, records.Length - valid.Length, started, sync);
            if (inserted.HasValue)
            {
                await repo.SetStateAsync(HashKey, hash);
                logger.LogInformation("{Mode} movies.json добавил {Inserted} фильмов; проверено {Valid} из {Total}.",
                    sync ? "Синхронизация" : "Импорт", inserted.Value, valid.Length, records.Length);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or Npgsql.PostgresException)
        {
            var reason = ex is Npgsql.PostgresException db ? $"Ошибка PostgreSQL ({db.SqlState})." :
                ex is JsonException ? "Файл не соответствует формату экспорта." : "Файл импорта не удалось прочитать.";
            logger.LogWarning("Импорт movies.json: {Reason} Используется текущий каталог.", reason);
            await repo.LogFailureAsync(started, reason);
        }
    }

    private static ImportedMovie? Normalize(MovieExport? input, string directory)
    {
        if (input is not { TmdbId: > 0, Year: >= 1888 and <= 2100 } || Clean(input.Title, 200) is not { } title)
            return null;

        var cast = (input.Cast ?? []).Where(actor => Clean(actor?.Name, 120) != null)
            .Select(actor => new ExportActor(Clean(actor.Name, 120), Clean(actor.Character, 120))).DistinctBy(actor => actor.Name).Take(5).ToArray();
        var reviews = (input.Reviews ?? []).Where(review => Clean(review?.Excerpt, 200) != null).Select(review =>
            new Review(Clean(review.Source, 80) ?? "TMDB", Clean(review.Excerpt, 200)!, HttpUrl(review.Url))).ToArray();
        var provided = input.Stills ?? [];
        // Одинаковые кадры под разными именами отсекаются по SHA-1 файла.
        var stills = Enumerable.Range(1, input.Stills is null ? 4 : Math.Min(provided.Length, 4))
            .Select(i => Image(directory, input.TmdbId, provided.ElementAtOrDefault(i - 1), $"still{i}.jpg"))
            .OfType<string>().Distinct()
            .DistinctBy(url => FileHash(directory, url))
            .Take(MaxStills).ToArray();
        var synopsis = Clean(input.Synopsis, 60000);
        var words = (Clean(input.Logline, 300) ?? synopsis?.Split('.', '!', '?')[0] ?? "")
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Take(10);
        // TMDB отдаёт «фантастика», а в seed.sql «Фантастика»: без заглавной буквы жанр задваивался
        var genres = (input.Genres ?? []).Select(genre => Clean(genre, 40)).OfType<string>()
            .Select(genre => char.ToUpperInvariant(genre[0]) + genre[1..]).Distinct().ToArray();
        var countries = (input.Countries ?? []).Select(country => Clean(country, 80)).OfType<string>().Distinct();
        var ratings = input.Ratings;
        return new(input.TmdbId, Clean(input.ImdbId, 24), title, Clean(input.OriginalTitle, 200), input.Year,
            input.DurationMin is > 0 and <= short.MaxValue ? input.DurationMin : null,
            input.AgeRating is 0 or 6 or 12 or 16 or 18 ? input.AgeRating.Value : 0,
            genres, Clean(string.Join(", ", countries), 80), Clean(string.Join(" ", words), 300), synopsis,
            Clean(input.Director, 120), cast, new(Rating(ratings?.Tmdb), Rating(ratings?.Imdb), Rating(ratings?.Kp),
                Percent(ratings?.Rt), Percent(ratings?.Metacritic)),
            Math.Clamp(input.Popularity, 0, 999999.99m), Colors[input.TmdbId % Colors.Length],
            Image(directory, input.TmdbId, input.Poster, "poster.jpg"), stills, reviews,
            Clean(input.OriginalLanguage, 8)?.ToLowerInvariant(), input.VoteCount is >= 0 ? input.VoteCount : null);
    }

    // url вида /imported-movies/{tmdb}/{file}; файл гарантированно существует (проверено в Image)
    private static string FileHash(string directory, string url) =>
        Convert.ToHexString(SHA1.HashData(File.ReadAllBytes(Path.Combine(directory, "movies", url["/imported-movies/".Length..]))));

    private static decimal? Rating(decimal? value) => value is >= 0 and <= 10 ? Math.Round(value.Value, 1) : null;
    private static int? Percent(int? value) => value is >= 0 and <= 100 ? value : null;

    private static string? Clean(string? value, int max)
    {
        var trimmed = value?.Replace("\0", "").Trim();
        if (string.IsNullOrEmpty(trimmed)) return null;
        if (trimmed.Length <= max) return trimmed;
        return trimmed[..(char.IsHighSurrogate(trimmed[max - 1]) ? max - 1 : max)].TrimEnd();
    }

    private static string? HttpUrl(string? value) =>
        value?.Length <= 400 && Uri.TryCreate(value, UriKind.Absolute, out var url) && url.Scheme is "http" or "https" ? value : null;

    private static string? Image(string directory, int tmdb, string? declared, string fallback)
    {
        var filename = Path.GetFileName(declared?.Replace('\\', '/'));
        var folder = Path.Combine(directory, "movies", tmdb.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (filename != null && Regex.IsMatch(filename, @"^[A-Za-z0-9_-]+\.[A-Za-z]+$") &&
            ImageExtensions.Contains(Path.GetExtension(filename), StringComparer.OrdinalIgnoreCase) && File.Exists(Path.Combine(folder, filename)))
            return $"/imported-movies/{tmdb}/{filename}";
        return File.Exists(Path.Combine(folder, fallback)) ? $"/imported-movies/{tmdb}/{fallback}" : null;
    }
}
