using KinoMatch.Web.Domain;

namespace KinoMatch.Web.Data.Repositories;

/// <summary>
/// «Топ КиноМэтча» — статистика по всем играм. Источник — представление v_movie_stats (db/v2.sql):
/// одна строка на фильм с числом оценок, лайков, суперлайков, сыгранных игр и побед.
/// </summary>
public sealed class TopRepo(Db db)
{
    public async Task<TopBoard> BoardAsync()
    {
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead);

        // Самые лайкаемые: суперлайк весит ×2 (он уже посчитан в likes, поэтому + supers)
        var liked = await RowsAsync("""
            SELECT movie_id, likes + supers, rated, likes FROM v_movie_stats
            WHERE likes > 0
            ORDER BY likes + supers DESC, likes::float / rated DESC, movie_id
            LIMIT 10
            """);

        // Процент побед: из скольких завершённых игр с этим фильмом он вышел победителем
        var winners = await RowsAsync("""
            SELECT movie_id, round(100.0 * wins / games)::int, games, wins FROM v_movie_stats
            WHERE games > 0 AND wins > 0
            ORDER BY wins::float / games DESC, wins DESC, movie_id
            LIMIT 10
            """);

        // Лучшие в каждом жанре: оконная функция нумерует фильмы внутри жанра (PARTITION BY), берём первые три
        var genres = new List<TopGenreRow>();
        await using (var cmd = conn.Cmd("""
            SELECT genre, movie_id, score, place FROM (
                SELECT g.name AS genre, v.movie_id, v.likes + v.supers AS score,
                       ROW_NUMBER() OVER (PARTITION BY g.id ORDER BY v.likes + v.supers DESC, v.rated DESC, v.movie_id) AS place,
                       sum(v.likes + v.supers) OVER (PARTITION BY g.id) AS genre_total
                FROM v_movie_stats v
                JOIN movie_genre mg ON mg.movie_id = v.movie_id
                JOIN genre g ON g.id = mg.genre_id
                WHERE v.likes > 0
            ) ranked
            WHERE place <= 3
            ORDER BY genre_total DESC, genre, place
            """, tx))
        await using (var r = await cmd.ExecuteReaderAsync())
            while (await r.ReadAsync())
                genres.Add(new(r.GetString(0), r.GetInt32(1), r.GetInt32(2), (int)r.GetInt64(3)));

        TopTotals totals;
        await using (var cmd = conn.Cmd("""
            SELECT (SELECT count(*) FROM room WHERE status = 'Finished')::int,
                   (SELECT count(*) FROM swipe WHERE decision NOT IN ('Skip', 'Seen'))::int,
                   (SELECT count(*) FROM match_result WHERE movie_id IS NOT NULL)::int,
                   (SELECT count(*) FROM participant)::int
            """, tx))
        await using (var r = await cmd.ExecuteReaderAsync())
        {
            await r.ReadAsync();
            totals = new(r.GetInt32(0), r.GetInt32(1), r.GetInt32(2), r.GetInt32(3));
        }
        await tx.CommitAsync();
        return new(totals, liked, winners, genres);

        async Task<List<TopRow>> RowsAsync(string sql)
        {
            var rows = new List<TopRow>();
            await using var cmd = conn.Cmd(sql, tx);
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync()) rows.Add(new(r.GetInt32(0), r.GetInt32(1), r.GetInt32(2), r.GetInt32(3)));
            return rows;
        }
    }
}
