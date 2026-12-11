using KinoMatch.Web.Domain;
using Npgsql;

namespace KinoMatch.Web.Data.Repositories;

public sealed class WatchlistRepo(Db db)
{
    public const string Want = "Хочу посмотреть", Seen = "Смотрел";

    public async Task<ShelfStatus> GetStatusAsync(int user, int movie)
    {
        await using var conn = await db.OpenAsync();
        return await ReadStatusAsync(conn, null, user, movie);
    }

    private static async Task<ShelfStatus> ReadStatusAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int user, int movie)
    {
        await using var cmd = conn.Cmd("""
            SELECT l.name, i.watched, i.score_1to10
            FROM user_list l JOIN user_list_item i ON i.list_id = l.id
            WHERE l.user_id = @u AND i.movie_id = @m AND l.name IN (@want, @seen)
            """, tx).P("u", user).P("m", movie).P("want", Want).P("seen", Seen);
        await using var reader = await cmd.ExecuteReaderAsync();
        var status = new ShelfStatus(false, false, null);
        while (await reader.ReadAsync())
            status = reader.GetString(0) == Want ? status with { Saved = true } :
                status with { Watched = reader.GetBoolean(1), Score = reader.IsDBNull(2) ? null : reader.GetInt16(2) };
        return status;
    }

    public async Task<ShelfStatus?> SaveAsync(int user, int movie, bool? want, bool? watched, int? score)
    {
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await using (var check = conn.Cmd("""
            SELECT id FROM movie WHERE id = @m AND NOT hidden AND deleted_at IS NULL FOR SHARE
            """, tx).P("m", movie))
            if (await check.ExecuteScalarAsync() == null) return null;

        if (want.HasValue) await SetItemAsync(conn, tx, user, movie, Want, want.Value, false, null);
        if (watched.HasValue || score.HasValue)
            await SetItemAsync(conn, tx, user, movie, Seen, watched == true || score.HasValue, true, score);

        var result = await ReadStatusAsync(conn, tx, user, movie);
        await tx.CommitAsync();
        return result;
    }

    private static async Task SetItemAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int user, int movie, string list,
        bool add, bool watched, int? score)
    {
        if (add)
        {
            await using (var create = conn.Cmd("""
                INSERT INTO user_list (user_id, name, is_system) VALUES (@u, @list, true) ON CONFLICT DO NOTHING
                """, tx).P("u", user).P("list", list))
                await create.ExecuteNonQueryAsync();
            await using var save = conn.Cmd("""
                INSERT INTO user_list_item (list_id, movie_id, watched, score_1to10)
                SELECT id, @m, @watched, @score::smallint FROM user_list WHERE user_id = @u AND name = @list
                ON CONFLICT (list_id, movie_id) DO UPDATE SET
                    watched = EXCLUDED.watched, score_1to10 = COALESCE(EXCLUDED.score_1to10, user_list_item.score_1to10)
                """, tx).P("u", user).P("m", movie).P("list", list).P("watched", watched).P("score", score);
            await save.ExecuteNonQueryAsync();
        }
        else
        {
            await using var remove = conn.Cmd("""
                DELETE FROM user_list_item i USING user_list l
                WHERE i.list_id = l.id AND l.user_id = @u AND l.name = @list AND i.movie_id = @m
                """, tx).P("u", user).P("list", list).P("m", movie);
            await remove.ExecuteNonQueryAsync();
        }
    }

    /// <summary>Из игры в кабинет: суперлайк → «Хочу посмотреть», «Уже смотрел» → «Смотрел». Только для зарегистрированных.</summary>
    public static async Task AddToShelfAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int participant, int movie, string list)
    {
        await using var cmd = conn.Cmd("""
            WITH shelf AS (
                INSERT INTO user_list (user_id, name, is_system)
                SELECT user_id, @list, true FROM participant WHERE id = @p AND user_id IS NOT NULL
                ON CONFLICT (user_id, name) DO UPDATE SET name = EXCLUDED.name
                RETURNING id)
            INSERT INTO user_list_item (list_id, movie_id, watched)
            SELECT id, @m, @list = @seen FROM shelf ON CONFLICT DO NOTHING
            """, tx).P("m", movie).P("p", participant).P("list", list).P("seen", Seen);
        await cmd.ExecuteNonQueryAsync();
    }

    public static async Task TransferSupersAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int user)
    {
        await using var cmd = conn.Cmd("""
            INSERT INTO user_list_item (list_id, movie_id)
            SELECT DISTINCT l.id, s.movie_id FROM participant p JOIN swipe s ON p.id = s.participant_id
            JOIN user_list l ON l.user_id = p.user_id AND l.name = @want
            WHERE p.user_id = @u AND s.decision = 'Super' ON CONFLICT DO NOTHING
            """, tx).P("u", user).P("want", Want);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task<List<ShelfMovie>> GetShelfAsync(int user, string list)
    {
        await using var conn = await db.OpenAsync();
        await using var cmd = conn.Cmd("""
            SELECT m.id, m.title, m.year, m.color,
                   (SELECT path FROM movie_image i WHERE i.movie_id = m.id AND kind = 'poster' ORDER BY sort, id LIMIT 1),
                   GREATEST(COALESCE(m.imdb_rating,0), COALESCE(m.kp_rating,0), COALESCE(m.tmdb_rating,0)), i.score_1to10, i.added_at,
                   EXISTS (SELECT 1 FROM swipe s JOIN participant p ON p.id = s.participant_id
                           WHERE p.user_id = @u AND s.movie_id = m.id AND s.decision = 'Super') AS star
            FROM user_list l JOIN user_list_item i ON l.id = i.list_id JOIN movie m ON m.id = i.movie_id
            WHERE l.user_id = @u AND l.name = @list AND NOT m.hidden AND m.deleted_at IS NULL
            ORDER BY i.added_at DESC, m.id
            """).P("u", user).P("list", list);
        await using var reader = await cmd.ExecuteReaderAsync();
        var films = new List<ShelfMovie>();
        while (await reader.ReadAsync())
            films.Add(new(reader.GetInt32(0), reader.GetString(1), reader.GetInt16(2), reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4), reader.GetDecimal(5),
                reader.IsDBNull(6) ? null : reader.GetInt16(6), reader.GetDateTime(7), reader.GetBoolean(8)));
        return films;
    }

    public async Task<int[]> GetMissedAsync(int user)
    {
        await using var conn = await db.OpenAsync();
        await using var cmd = conn.Cmd("""
            SELECT s.movie_id FROM swipe s JOIN participant p ON p.id = s.participant_id
            JOIN movie m ON m.id = s.movie_id WHERE p.user_id = @u AND s.decision IN ('Like','Super')
            AND NOT m.hidden AND m.deleted_at IS NULL
            AND NOT EXISTS (SELECT 1 FROM match_result mr JOIN participant pp ON pp.room_id = mr.room_id
                            WHERE mr.movie_id = s.movie_id AND pp.user_id = @u)
            AND NOT EXISTS (SELECT 1 FROM user_list l JOIN user_list_item i ON i.list_id = l.id
                            WHERE l.user_id = @u AND i.movie_id = s.movie_id AND i.watched)
            GROUP BY s.movie_id ORDER BY max(s.swiped_at) DESC LIMIT 40
            """).P("u", user);
        await using var reader = await cmd.ExecuteReaderAsync();
        var ids = new List<int>();
        while (await reader.ReadAsync()) ids.Add(reader.GetInt32(0));
        return ids.ToArray();
    }
}
