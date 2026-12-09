using KinoMatch.Web.Domain;

namespace KinoMatch.Web.Data.Repositories;

public sealed class AdminMovieRepo(Db db)
{
    public async Task<int?> SaveAsync(int id, MovieEdit form)
    {
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var sql = id == 0 ? """
            INSERT INTO movie (title, original_title, year, duration_min, age_rating, logline, synopsis, imdb_rating, kp_rating, rt_rating, hidden)
            VALUES (@title, @orig, @year, @duration, @age, @logline, @synopsis, @imdb, @kp, @rt, @hidden) RETURNING id
            """ : """
            UPDATE movie SET title = @title, original_title = @orig, year = @year, duration_min = @duration, age_rating = @age,
                logline = @logline, synopsis = @synopsis, imdb_rating = @imdb, kp_rating = @kp, rt_rating = @rt, hidden = @hidden
            WHERE id = @id AND deleted_at IS NULL RETURNING id
            """;
        await using var cmd = conn.Cmd(sql, tx).P("title", form.Title!.Trim()).P("orig", form.OriginalTitle?.Trim())
            .P("year", form.Year).P("duration", form.DurationMin).P("age", form.AgeRating).P("logline", form.Logline?.Trim())
            .P("synopsis", form.Synopsis?.Trim()).P("imdb", form.Imdb).P("kp", form.Kp).P("rt", form.Rt).P("hidden", form.Hidden);
        if (id > 0) cmd.P("id", id);
        if (await cmd.ExecuteScalarAsync() is not int saved) return null;

        var genres = form.Genres.Where(s => s.Length is > 0 and <= 40).Distinct().ToArray();
        await using (var remove = conn.Cmd("DELETE FROM movie_genre WHERE movie_id = @m", tx).P("m", saved))
            await remove.ExecuteNonQueryAsync();
        await using (var replace = conn.Cmd("""
            INSERT INTO movie_genre (movie_id, genre_id) SELECT @m, id FROM genre WHERE name = ANY(@g)
            """, tx).P("m", saved).P("g", genres))
            await replace.ExecuteNonQueryAsync();
        await tx.CommitAsync();
        return saved;
    }

    public async Task<bool> DeleteAsync(int id)
    {
        await using var conn = await db.OpenAsync();
        // Архивная строка нужна колодам начатых комнат, сохранённым итогам и статистике.
        await using var cmd = conn.Cmd("""
            UPDATE movie SET deleted_at = now(), hidden = true WHERE id = @m AND deleted_at IS NULL
            """).P("m", id);
        return await cmd.ExecuteNonQueryAsync() == 1;
    }
}
