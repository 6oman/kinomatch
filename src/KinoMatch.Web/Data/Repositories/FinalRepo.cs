using KinoMatch.Web.Domain;
using Npgsql;

namespace KinoMatch.Web.Data.Repositories;

public sealed class FinalRepo(Db db)
{
    public async Task<List<int>> DueAsync()
    {
        await using var conn = await db.OpenAsync();
        await using var cmd = conn.Cmd("""
            SELECT id FROM room WHERE status IN ('Swiping', 'Betting', 'Voting') AND ends_at <= clock_timestamp()
            ORDER BY ends_at LIMIT 50
            """);
        await using var reader = await cmd.ExecuteReaderAsync();
        var rooms = new List<int>();
        while (await reader.ReadAsync()) rooms.Add(reader.GetInt32(0));
        return rooms;
    }

    public async Task MarkSkipsAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int room)
    {
        await using var cmd = conn.Cmd("""
            INSERT INTO swipe (participant_id, movie_id, room_id, decision)
            SELECT p.id, rm.movie_id, @r, 'Skip' FROM participant p JOIN room_movie rm USING (room_id)
            WHERE p.room_id = @r ON CONFLICT (participant_id, movie_id) DO NOTHING
            """, tx).P("r", room);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task<int[]> GetCandidatesAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int room)
    {
        await using var cmd = conn.Cmd("SELECT movie_id FROM room_finalist WHERE room_id = @r ORDER BY position", tx).P("r", room);
        await using var reader = await cmd.ExecuteReaderAsync();
        var result = new List<int>();
        while (await reader.ReadAsync()) result.Add(reader.GetInt32(0));
        return result.ToArray();
    }

    public async Task SaveCandidatesAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int room, int[] ids)
    {
        await using var cmd = conn.Cmd("""
            INSERT INTO room_finalist (room_id, movie_id, position)
            SELECT @r, movie, position::smallint FROM unnest(@movies) WITH ORDINALITY AS x(movie, position)
            """, tx).P("r", room).P("movies", ids);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task SetPhaseAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int room, string phase, DateTime until)
    {
        await using var cmd = conn.Cmd("UPDATE room SET status = @phase, ends_at = @until WHERE id = @r", tx)
            .P("r", room).P("phase", phase).P("until", until);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task<bool> CastAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int room, int player, int movie, bool bet)
    {
        var sql = bet ? """
            INSERT INTO final_bet (room_id, participant_id, movie_id)
            SELECT @r, p.id, @m FROM participant p JOIN room_finalist f ON f.room_id = p.room_id AND f.movie_id = @m
            WHERE p.id = @p AND p.room_id = @r ON CONFLICT DO NOTHING
            """ : """
            INSERT INTO revote_ballot (room_id, participant_id, movie_id)
            SELECT @r, p.id, @m FROM participant p JOIN room_finalist f ON f.room_id = p.room_id AND f.movie_id = @m
            WHERE p.id = @p AND p.room_id = @r ON CONFLICT DO NOTHING
            """;
        await using var cmd = conn.Cmd(sql, tx).P("r", room).P("p", player).P("m", movie);
        return await cmd.ExecuteNonQueryAsync() == 1;
    }

    public async Task<Dictionary<int, int>> GetChoicesAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int room, bool bet)
    {
        var table = bet ? "final_bet" : "revote_ballot";
        await using var cmd = conn.Cmd($"SELECT participant_id, movie_id FROM {table} WHERE room_id = @r", tx).P("r", room);
        await using var reader = await cmd.ExecuteReaderAsync();
        var result = new Dictionary<int, int>();
        while (await reader.ReadAsync()) result.Add(reader.GetInt32(0), reader.GetInt32(1));
        return result;
    }

    public async Task FinishAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int room, int? movie, string outcome,
        IReadOnlyDictionary<int, NightRole> roles)
    {
        await using (var cmd = conn.Cmd("""
            INSERT INTO match_result (room_id, movie_id, type) VALUES (@r, @m::int, @kind)
            """, tx).P("r", room).P("m", movie).P("kind", outcome))
            await cmd.ExecuteNonQueryAsync();
        await using var roleCmd = conn.Cmd("""
            UPDATE participant p SET night_role = assign.role
            FROM unnest(@ids, @roles) AS assign(id, role) WHERE p.id = assign.id AND p.room_id = @r
            """, tx).P("r", room).P("ids", roles.Keys.ToArray()).P("roles", roles.Values.Select(role => role.Code).ToArray());
        await roleCmd.ExecuteNonQueryAsync();
        await SetPhaseAsync(conn, tx, room, "Finished", DateTime.UtcNow);
    }

    public async Task<(int? Winner, string? Outcome, DateTime? At)> ResultAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int room)
    {
        await using var cmd = conn.Cmd("SELECT movie_id, type, matched_at FROM match_result WHERE room_id = @r", tx).P("r", room);
        await using var reader = await cmd.ExecuteReaderAsync();
        return await reader.ReadAsync() ? (reader.IsDBNull(0) ? null : reader.GetInt32(0), reader.GetString(1), reader.GetDateTime(2))
            : (null, null, null);
    }

    public async Task<Dictionary<int, (int Frames, string? Role)>> PlayerStatsAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int room)
    {
        await using var cmd = conn.Cmd("SELECT id, frames_seen, night_role FROM participant WHERE room_id = @r", tx).P("r", room);
        await using var reader = await cmd.ExecuteReaderAsync();
        var result = new Dictionary<int, (int, string?)>();
        while (await reader.ReadAsync()) result.Add(reader.GetInt32(0), (reader.GetInt32(1), reader.Get<string>("night_role")));
        return result;
    }

    public async Task<Review[]> AchievementsAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int player)
    {
        await using var cmd = conn.Cmd("""
            SELECT a.emoji, a.title FROM participant_achievement pa JOIN achievement a ON a.id = pa.achievement_id
            WHERE pa.participant_id = @p ORDER BY pa.at, a.id
            """, tx).P("p", player);
        await using var reader = await cmd.ExecuteReaderAsync();
        var result = new List<Review>();
        while (await reader.ReadAsync()) result.Add(new(reader.GetString(0), reader.GetString(1), null));
        return result.ToArray();
    }
}
