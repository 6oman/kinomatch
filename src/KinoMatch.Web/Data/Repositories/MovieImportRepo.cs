using KinoMatch.Web.Domain;
using Npgsql;

namespace KinoMatch.Web.Data.Repositories;

public sealed class MovieImportRepo(Db db)
{
    public const int Threshold = 50;

    public async Task<int> CountAsync()
    {
        await using var conn = await db.OpenAsync();
        return await CountAsync(conn, null);
    }

    private static async Task<int> CountAsync(NpgsqlConnection conn, NpgsqlTransaction? tx)
    {
        await using var cmd = conn.Cmd("SELECT count(*)::int FROM movie WHERE deleted_at IS NULL", tx);
        return (int)(await cmd.ExecuteScalarAsync())!;
    }

    public async Task<string?> GetStateAsync(string key)
    {
        await using var conn = await db.OpenAsync();
        await using var cmd = conn.Cmd("SELECT value FROM app_state WHERE key = @k").P("k", key);
        return await cmd.ExecuteScalarAsync() as string;
    }

    public async Task SetStateAsync(string key, string value)
    {
        await using var conn = await db.OpenAsync();
        await using var cmd = conn.Cmd("""
            INSERT INTO app_state (key, value) VALUES (@k, @v) ON CONFLICT (key) DO UPDATE SET value = EXCLUDED.value
            """).P("k", key).P("v", value);
        await cmd.ExecuteNonQueryAsync();
    }

    /// <summary>sync = false: первичная загрузка, только пока фильмов меньше порога. sync = true: добавочная синхронизация.</summary>
    public async Task<int?> ImportAsync(IReadOnlyCollection<ImportedMovie> films, int skipped, DateTime startedAt, bool sync = false)
    {
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await using (var guard = conn.Cmd("LOCK TABLE movie IN SHARE ROW EXCLUSIVE MODE", tx))
            await guard.ExecuteNonQueryAsync();
        if (!sync && await CountAsync(conn, tx) >= Threshold) return null;

        var added = 0;
        foreach (var film in films)
        {
            var saved = await SaveMovieAsync(conn, tx, film);
            if (saved == null) continue;
            var (id, created) = saved.Value;
            if (created) added++;
            await SaveGenresAsync(conn, tx, id, film.Genres);
            await SaveImagesAsync(conn, tx, id, film, replaceStills: !created);
            await SavePeopleAsync(conn, tx, id, film);
            foreach (var review in film.Reviews)
                await SaveReviewAsync(conn, tx, id, review);
        }
        await AddLogAsync(conn, tx, startedAt, added, skipped == 0 ? null : $"Пропущено записей: {skipped}.");
        await tx.CommitAsync();
        return added;
    }

    /// <summary>
    /// Ссылки демо-каталога (seed.sql) на /movies/... без файла на диске убираются: такие фильмы считаются «без постера»
    /// и не попадают в колоды, пока импорт не подставит настоящие картинки. Сами фильмы и данные игр не трогаются.
    /// </summary>
    public async Task<int> DropMissingDemoImagesAsync(Func<string, bool> exists)
    {
        await using var conn = await db.OpenAsync();
        var missing = new List<int>();
        await using (var cmd = conn.Cmd("SELECT id, path FROM movie_image WHERE path LIKE '/movies/%'"))
        await using (var reader = await cmd.ExecuteReaderAsync())
            while (await reader.ReadAsync())
                if (!exists(reader.GetString(1))) missing.Add(reader.GetInt32(0));
        if (missing.Count == 0) return 0;
        await using var delete = conn.Cmd("DELETE FROM movie_image WHERE id = ANY(@ids)").P("ids", missing.ToArray());
        return await delete.ExecuteNonQueryAsync();
    }

    public async Task LogFailureAsync(DateTime startedAt, string message)
    {
        await using var conn = await db.OpenAsync();
        await AddLogAsync(conn, null, startedAt, 0, message);
    }

    private static async Task AddLogAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, DateTime startedAt, int total, string? errors)
    {
        await using var cmd = conn.Cmd("""
            INSERT INTO import_log (source, started_at, finished_at, movies_added, errors)
            VALUES ('movies.json', @start, clock_timestamp(), @n, @errors)
            """, tx).P("start", startedAt).P("n", total).P("errors", errors);
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task<(int Id, bool Created)?> SaveMovieAsync(NpgsqlConnection conn, NpgsqlTransaction tx, ImportedMovie film)
    {
        int? existing;
        await using (var find = conn.Cmd("""
            SELECT id, deleted_at IS NOT NULL FROM movie
            WHERE tmdb_id = @tmdb OR (tmdb_id IS NULL AND (imdb_id = @imdb OR
                (abs(year - @year) <= 1 AND (lower(title) = lower(@title) OR lower(original_title) = lower(@original)))))
            ORDER BY (tmdb_id = @tmdb) DESC NULLS LAST, (imdb_id = @imdb) DESC NULLS LAST, id LIMIT 1
            """, tx).P("tmdb", film.TmdbId).P("imdb", film.ImdbId).P("year", film.Year)
                .P("title", film.Title).P("original", film.OriginalTitle))
        await using (var reader = await find.ExecuteReaderAsync())
        {
            var found = await reader.ReadAsync();
            if (found && reader.GetBoolean(1)) return null;
            existing = found ? reader.GetInt32(0) : null;
        }

        // Для существующих фильмов заполняем пробелы. Ручная правка заголовка, описания и видимости остаётся.
        var sql = existing.HasValue ? """
            UPDATE movie SET tmdb_id = @tmdb, imdb_id = COALESCE(imdb_id, @external),
                original_title = COALESCE(original_title, @original), duration_min = COALESCE(duration_min, @duration),
                logline = COALESCE(logline, @logline), synopsis = COALESCE(synopsis, @synopsis),
                imdb_rating = COALESCE(imdb_rating, @imdb), kp_rating = COALESCE(kp_rating, @kp),
                rt_rating = COALESCE(rt_rating, @rt), metacritic_rating = COALESCE(metacritic_rating, @meta),
                tmdb_rating = COALESCE(tmdb_rating, @rating), country = COALESCE(country, @country),
                original_language = COALESCE(@lang, original_language), vote_count = COALESCE(@votes, vote_count),
                popularity = CASE WHEN @pop > 0 THEN @pop ELSE popularity END
            WHERE id = @id RETURNING id
            """ : """
            INSERT INTO movie (tmdb_id, imdb_id, title, original_title, year, duration_min, age_rating, logline, synopsis,
                imdb_rating, kp_rating, rt_rating, metacritic_rating, tmdb_rating, country, popularity, color, original_language, vote_count)
            VALUES (@tmdb, @external, @title, @original, @year, @duration, @age, @logline, @synopsis,
                @imdb, @kp, @rt, @meta, @rating, @country, @pop, @color, @lang, @votes) RETURNING id
            """;
        await using var cmd = conn.Cmd(sql, tx).P("tmdb", film.TmdbId).P("external", film.ImdbId)
            .P("original", film.OriginalTitle).P("duration", film.DurationMin).P("logline", film.Logline).P("synopsis", film.Synopsis)
            .P("imdb", film.Ratings.Imdb).P("kp", film.Ratings.Kp).P("rt", film.Ratings.Rt)
            .P("meta", film.Ratings.Metacritic).P("rating", film.Ratings.Tmdb).P("country", film.Country)
            .P("lang", film.OriginalLanguage).P("votes", film.VoteCount).P("pop", film.Popularity);
        if (existing.HasValue) cmd.P("id", existing.Value);
        else cmd.P("title", film.Title).P("year", film.Year).P("age", film.AgeRating).P("color", film.Color);
        return ((int)(await cmd.ExecuteScalarAsync())!, !existing.HasValue);
    }

    private static async Task SaveGenresAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int id, string[] genres)
    {
        if (genres.Length == 0) return;
        await using (var upsert = conn.Cmd("""
            INSERT INTO genre (name) SELECT DISTINCT unnest(@genres) ON CONFLICT DO NOTHING
            """, tx).P("genres", genres))
            await upsert.ExecuteNonQueryAsync();
        await using var link = conn.Cmd("""
            INSERT INTO movie_genre (movie_id, genre_id)
            SELECT @m, id FROM genre WHERE name = ANY(@genres) ON CONFLICT DO NOTHING
            """, tx).P("m", id).P("genres", genres);
        await link.ExecuteNonQueryAsync();
    }

    private static async Task SaveImagesAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int id, ImportedMovie film, bool replaceStills)
    {
        if (film.Poster is { } poster) await SaveImageAsync(conn, tx, id, poster, "poster", 0);
        // Синхронизация заменяет только кадры из импорта (дубли, лишний still4); кадры из админки и демо остаются.
        if (replaceStills && film.Stills.Length > 0)
        {
            await using var clear = conn.Cmd("""
                DELETE FROM movie_image WHERE movie_id = @m AND kind = 'still' AND path LIKE '/imported-movies/%'
                """, tx).P("m", id);
            await clear.ExecuteNonQueryAsync();
        }
        for (var i = 0; i < film.Stills.Length; i++)
            await SaveImageAsync(conn, tx, id, film.Stills[i], "still", i);
    }

    private static async Task SaveImageAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int id, string path, string kind, int sort)
    {
        await using var cmd = conn.Cmd("""
            INSERT INTO movie_image (movie_id, path, kind, sort)
            SELECT @m, @path, @kind, @sort WHERE NOT EXISTS (
                SELECT 1 FROM movie_image WHERE movie_id = @m AND kind = @kind AND (path = @path OR sort = @sort)
            )
            """, tx).P("m", id).P("path", path).P("kind", kind).P("sort", sort);
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task SavePeopleAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int id, ImportedMovie film)
    {
        if (film.Director is { } director) await SavePersonAsync(conn, tx, id, director, "director", null, 0);
        for (var i = 0; i < film.Cast.Length; i++)
            await SavePersonAsync(conn, tx, id, film.Cast[i].Name!, "actor", film.Cast[i].Character, i);
    }

    private static async Task SavePersonAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int id, string name, string role,
        string? character, int sort)
    {
        await using var find = conn.Cmd("SELECT id FROM person WHERE name = @name ORDER BY id LIMIT 1", tx).P("name", name);
        var existing = await find.ExecuteScalarAsync();
        if (existing == null)
        {
            await using var create = conn.Cmd("INSERT INTO person (name) VALUES (@name) RETURNING id", tx).P("name", name);
            existing = await create.ExecuteScalarAsync();
        }
        await using var link = conn.Cmd("""
            INSERT INTO movie_cast (movie_id, person_id, role, sort, character_name) VALUES (@m, @p, @role, @sort, @character)
            ON CONFLICT (movie_id, person_id, role) DO UPDATE SET
                character_name = COALESCE(movie_cast.character_name, EXCLUDED.character_name)
            """, tx).P("m", id).P("p", existing).P("role", role).P("sort", sort).P("character", character);
        await link.ExecuteNonQueryAsync();
    }

    private static async Task SaveReviewAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int id, Review review)
    {
        await using var cmd = conn.Cmd("""
            INSERT INTO movie_review (movie_id, source, excerpt, url)
            SELECT @m, @source, @excerpt, @url::varchar
            WHERE NOT EXISTS (SELECT 1 FROM movie_review WHERE movie_id = @m AND source = @source AND excerpt = @excerpt)
            """, tx).P("m", id).P("source", review.Source).P("excerpt", review.Excerpt).P("url", review.Url);
        await cmd.ExecuteNonQueryAsync();
    }
}
