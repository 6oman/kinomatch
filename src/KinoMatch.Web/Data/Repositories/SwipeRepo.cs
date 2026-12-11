using KinoMatch.Web.Domain;
using Npgsql;

namespace KinoMatch.Web.Data.Repositories;

public sealed class SwipeRepo(Db db)
{
    public async Task<int?> CurrentAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int player)
    {
        await using var cmd = conn.Cmd("SELECT current_movie_id FROM participant WHERE id = @p", tx).P("p", player);
        return await cmd.ExecuteScalarAsync() as int?;
    }

    public async Task<int?> IssueAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int room, int player)
    {
        await using var cmd = conn.Cmd("""
            UPDATE participant SET current_movie_id = (
                SELECT rm.movie_id FROM room_movie rm
                LEFT JOIN swipe own ON own.participant_id = @p AND own.movie_id = rm.movie_id
                WHERE rm.room_id = @r AND (own.id IS NULL OR own.decision = 'Skip')
                ORDER BY (own.id IS NOT NULL),
                    (SELECT count(*) FROM swipe s WHERE s.room_id = @r AND s.movie_id = rm.movie_id AND s.decision <> 'Skip'),
                    random()
                LIMIT 1
            ) WHERE id = @p AND room_id = @r
            RETURNING current_movie_id
            """, tx).P("r", room).P("p", player);
        return await cmd.ExecuteScalarAsync() as int?;
    }

    /// <summary>
    /// Если все игроки комнаты оценили всю колоду (пропуск не считается — пропущенные возвращаются),
    /// раунд заканчивается досрочно: ends_at = сейчас, дальше RoundClock подводит итог как по таймеру.
    /// Считаются все участники: кто ещё не начал, тот не «вышел» — его ждём до таймера.
    /// </summary>
    public async Task<bool> EndIfAllDoneAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int room)
    {
        await using var cmd = conn.Cmd("""
            UPDATE room SET ends_at = clock_timestamp()
            WHERE id = @r AND status = 'Swiping' AND ends_at > clock_timestamp()
              AND NOT EXISTS (
                  SELECT 1 FROM participant p JOIN room_movie rm ON rm.room_id = p.room_id
                  WHERE p.room_id = @r
                    AND NOT EXISTS (SELECT 1 FROM swipe s WHERE s.participant_id = p.id AND s.movie_id = rm.movie_id
                                    AND s.decision <> 'Skip'))
            """, tx).P("r", room);
        return await cmd.ExecuteNonQueryAsync() == 1;
    }

    /// <summary>Постеры двух вероятных следующих карточек — для предзагрузки (порядок как в IssueAsync, без random).</summary>
    public async Task<string[]> NextPostersAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int room, int player, int current)
    {
        await using var cmd = conn.Cmd("""
            SELECT (SELECT path FROM movie_image i WHERE i.movie_id = rm.movie_id AND i.kind = 'poster' ORDER BY sort, id LIMIT 1)
            FROM room_movie rm
            WHERE rm.room_id = @r AND rm.movie_id <> @cur
              AND NOT EXISTS (SELECT 1 FROM swipe own WHERE own.participant_id = @p AND own.movie_id = rm.movie_id)
            ORDER BY (SELECT count(*) FROM swipe s WHERE s.room_id = @r AND s.movie_id = rm.movie_id AND s.decision <> 'Skip'), rm.position
            LIMIT 2
            """, tx).P("r", room).P("p", player).P("cur", current);
        var list = new List<string>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync()) if (!reader.IsDBNull(0)) list.Add(reader.GetString(0));
        return list.ToArray();
    }

    public async Task<(int Rated, int Supers)> CountAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int player)
    {
        await using var cmd = conn.Cmd("""
            SELECT count(*) FILTER (WHERE decision <> 'Skip')::int, count(*) FILTER (WHERE decision = 'Super')::int
            FROM swipe WHERE participant_id = @p
            """, tx).P("p", player);
        await using var reader = await cmd.ExecuteReaderAsync();
        await reader.ReadAsync();
        return (reader.GetInt32(0), reader.GetInt32(1));
    }

    public async Task<bool> SaveAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int room, int player, int movie,
        string decision, int ms)
    {
        await using var cmd = conn.Cmd("""
            INSERT INTO swipe (participant_id, movie_id, room_id, decision, decision_time_ms)
            VALUES (@p, @m, @r, @decision, @ms)
            ON CONFLICT (participant_id, movie_id) DO UPDATE SET
                decision = EXCLUDED.decision, decision_time_ms = EXCLUDED.decision_time_ms, swiped_at = clock_timestamp()
            WHERE swipe.decision = 'Skip' AND EXCLUDED.decision <> 'Skip'
            """, tx).P("p", player).P("m", movie).P("r", room).P("decision", decision).P("ms", ms);
        return await cmd.ExecuteNonQueryAsync() > 0;
    }

    public async Task RecordFrameAsync(int room, int player, int movie)
    {
        await using var conn = await db.OpenAsync();
        await using var cmd = conn.Cmd("""
            UPDATE participant p SET frames_seen = frames_seen + 1
            FROM room r WHERE r.id = p.room_id AND r.id = @r AND p.id = @p AND p.current_movie_id = @m
                AND r.status = 'Swiping' AND r.ends_at > clock_timestamp()
            """).P("r", room).P("p", player).P("m", movie);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task<List<Decision>> GetAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int room)
    {
        await using var cmd = conn.Cmd("""
            SELECT participant_id, movie_id, decision, decision_time_ms, swiped_at FROM swipe
            WHERE room_id = @r ORDER BY swiped_at, id
            """, tx).P("r", room);
        await using var reader = await cmd.ExecuteReaderAsync();
        var result = new List<Decision>();
        while (await reader.ReadAsync())
            result.Add(new(reader.GetInt32(0), reader.GetInt32(1), reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetInt32(3), reader.GetDateTime(4)));
        return result;
    }

    public async Task<string[]> AwardAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int player, IEnumerable<string> codes)
    {
        await using var cmd = conn.Cmd("""
            WITH added AS (
                INSERT INTO participant_achievement (participant_id, achievement_id)
                SELECT @p, id FROM achievement WHERE code = ANY(@codes) ON CONFLICT DO NOTHING
                RETURNING achievement_id
            ) SELECT code FROM added JOIN achievement ON achievement.id = added.achievement_id
            """, tx).P("p", player).P("codes", codes.ToArray());
        await using var reader = await cmd.ExecuteReaderAsync();
        var added = new List<string>();
        while (await reader.ReadAsync()) added.Add(reader.GetString(0));
        return added.ToArray();
    }
}
