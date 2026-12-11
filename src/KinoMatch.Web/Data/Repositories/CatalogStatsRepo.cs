using KinoMatch.Web.Domain;

namespace KinoMatch.Web.Data.Repositories;

public sealed class CatalogStatsRepo(Db db)
{
    public async Task<MovieGameStats> MovieAsync(int id)
    {
        await using var conn = await db.OpenAsync();
        await using var cmd = conn.Cmd("""
            SELECT count(*)::int, count(*) FILTER (WHERE decision IN ('Like','Super'))::int,
                count(*) FILTER (WHERE decision = 'Super')::int,
                (SELECT count(*)::int FROM match_result WHERE movie_id = @m),
                (SELECT count(*)::int FROM room_finalist WHERE movie_id = @m),
                COALESCE(avg(decision_time_ms) / 1000, 0)::float8
            FROM swipe WHERE movie_id = @m AND decision NOT IN ('Skip', 'Seen')
            """).P("m", id);
        await using var reader = await cmd.ExecuteReaderAsync();
        await reader.ReadAsync();
        return new(reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2), reader.GetInt32(3), reader.GetInt32(4), reader.GetDouble(5));
    }

    public async Task<PersonalTaste> TasteAsync(int user)
    {
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead);
        const string history = """
            WITH history AS (
                SELECT s.movie_id, s.decision IN ('Like','Super') AS liked
                FROM swipe s JOIN participant p ON p.id = s.participant_id WHERE p.user_id = @u AND s.decision NOT IN ('Skip', 'Seen')
            )
            """;
        int rated, likes;
        int? decade;
        double? score;
        await using (var cmd = conn.Cmd(history + """
            SELECT count(*)::int, count(*) FILTER (WHERE liked)::int,
                   mode() WITHIN GROUP (ORDER BY m.year::int / 10 * 10) FILTER (WHERE liked),
                   avg(NULLIF(GREATEST(COALESCE(m.imdb_rating,0),COALESCE(m.kp_rating,0),COALESCE(m.tmdb_rating,0)),0)) FILTER (WHERE liked)::float8
            FROM history h JOIN movie m ON m.id = h.movie_id
            """, tx).P("u", user))
        await using (var reader = await cmd.ExecuteReaderAsync())
        {
            await reader.ReadAsync();
            rated = reader.GetInt32(0);
            likes = reader.GetInt32(1);
            decade = reader.IsDBNull(2) ? null : reader.GetInt32(2);
            score = reader.IsDBNull(3) ? null : reader.GetDouble(3);
        }
        var entries = new List<TasteEntry>();
        await using (var cmd = conn.Cmd(history + """
            SELECT g.name, count(*)::int, count(*) FILTER (WHERE h.liked)::int
            FROM history h JOIN movie_genre mg ON mg.movie_id = h.movie_id JOIN genre g ON g.id = mg.genre_id
            GROUP BY g.id ORDER BY count(*) DESC, g.id LIMIT 6
            """, tx).P("u", user))
        await using (var reader = await cmd.ExecuteReaderAsync())
            while (await reader.ReadAsync()) entries.Add(new(reader.GetString(0), reader.GetInt32(1), reader.GetInt32(2)));
        await tx.CommitAsync();
        return new(rated, likes, decade, score, entries.ToArray());
    }

    public async Task<AdminSnapshot> AdminAsync()
    {
        await using var conn = await db.OpenAsync();
        DateTime? last;
        var counts = new Dictionary<string, int>();
        await using (var cmd = conn.Cmd("""
            SELECT (SELECT count(*) FROM collection WHERE owner_user_id IS NULL)::int, (SELECT count(*) FROM genre)::int,
                   (SELECT count(*) FROM users)::int, (SELECT count(*) FROM room)::int,
                   (SELECT count(*) FROM import_log)::int, (SELECT max(finished_at) FROM import_log WHERE errors IS NULL)
            """))
        await using (var reader = await cmd.ExecuteReaderAsync())
        {
            await reader.ReadAsync();
            string[] labels = ["Подборки", "Жанры", "Пользователи", "Комнаты", "Журнал импорта"];
            for (var i = 0; i < labels.Length; i++) counts.Add(labels[i], reader.GetInt32(i));
            last = reader.IsDBNull(5) ? null : reader.GetDateTime(5);
        }
        var rooms = new List<AdminRoom>();
        await using (var cmd = conn.Cmd("""
            SELECT r.code, r.status, (SELECT count(*)::int FROM participant p WHERE p.room_id = r.id)
            FROM room r WHERE r.expires_at > now() ORDER BY (r.status = 'Finished'), r.created_at DESC LIMIT 4
            """))
        await using (var reader = await cmd.ExecuteReaderAsync())
            while (await reader.ReadAsync()) rooms.Add(new(reader.GetString(0), reader.GetString(1), reader.GetInt32(2)));
        var days = new List<int>();
        await using (var cmd = conn.Cmd("""
            SELECT count(r.id)::int FROM generate_series(CURRENT_DATE - 6, CURRENT_DATE, '1 day'::interval) AS d(day)
            LEFT JOIN room r ON r.started_at >= d.day AND r.started_at < d.day + interval '1 day'
            GROUP BY d.day ORDER BY d.day
            """))
        await using (var reader = await cmd.ExecuteReaderAsync())
            while (await reader.ReadAsync()) days.Add(reader.GetInt32(0));
        var supers = new Dictionary<int, int>();
        await using (var cmd = conn.Cmd("SELECT movie_id, count(*)::int FROM swipe WHERE decision = 'Super' GROUP BY movie_id"))
        await using (var reader = await cmd.ExecuteReaderAsync())
            while (await reader.ReadAsync()) supers.Add(reader.GetInt32(0), reader.GetInt32(1));
        return new(counts, last, days.ToArray(), rooms.ToArray(), supers);
    }
}
