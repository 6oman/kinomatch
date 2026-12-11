using System.Text.Json;
using KinoMatch.Web.Domain;
using Npgsql;
using NpgsqlTypes;

namespace KinoMatch.Web.Data.Repositories;

public sealed class RoomRepo(Db db)
{
    private const string RoomCols = """
        r.id, r.code, r.host_token, r.status, r.deck_source, r.collection_id, c.name AS collection_name,
        (SELECT count(*) FROM room_movie rm WHERE rm.room_id = r.id)::int AS deck, r.seconds_total, r.created_at, r.ends_at
        """;

    private static Room ReadRoom(NpgsqlDataReader r) => new(
        r.GetInt32(0), r.GetString(1), r.GetGuid(2), r.GetString(3), r.GetString(4),
        r.IsDBNull(5) ? null : r.GetInt32(5), r.IsDBNull(6) ? null : r.GetString(6), r.GetInt32(7), r.GetInt16(8),
        r.GetDateTime(9), r.IsDBNull(10) ? null : r.GetDateTime(10));

    private const string PartCols = """
        p.id, p.room_id, p.user_id, p.guest_token, p.nickname, p.avatar_id, a.code, p.avatar_color, p.joined_at
        """;

    private static Participant ReadPart(NpgsqlDataReader r) => new(
        r.GetInt32(0), r.GetInt32(1), r.IsDBNull(2) ? null : r.GetInt32(2), r.IsDBNull(3) ? null : r.GetGuid(3),
        r.GetString(4), r.GetInt16(5), r.GetString(6), r.GetString(7), r.GetDateTime(8));

    public async Task<List<Avatar>> GetAvatarsAsync()
    {
        await using var conn = await db.OpenAsync();
        await using var cmd = conn.Cmd("SELECT id, code, name FROM avatar ORDER BY id");
        await using var r = await cmd.ExecuteReaderAsync();
        var list = new List<Avatar>();
        while (await r.ReadAsync()) list.Add(new Avatar(r.GetInt16(0), r.GetString(1), r.GetString(2)));
        return list;
    }

    /// <summary>Комнаты старше 24 часов закрываются — их коды снова свободны.</summary>
    public async Task ExpireOldAsync()
    {
        await using var conn = await db.OpenAsync();
        await using var cmd = conn.Cmd("UPDATE room SET status = 'Finished' WHERE status <> 'Finished' AND expires_at < now()");
        await cmd.ExecuteNonQueryAsync();
    }

    /// <summary>Создаёт комнату и её колоду в одной транзакции. null — код уже занят активной комнатой.</summary>
    public async Task<int?> CreateAsync(string code, Guid hostToken, int? hostUserId, string deckSource, int? collectionId,
        DeckFilters? filters, int secondsTotal, IReadOnlyList<int> movieIds)
    {
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        int roomId;
        try
        {
            await using var cmd = conn.Cmd("""
                INSERT INTO room (code, host_user_id, host_token, deck_source, collection_id, filters, deck_size, seconds_total)
                VALUES (@code, @hu, @ht, @src, @col, @f, @n, @t) RETURNING id
                """, tx)
                .P("code", code).P("hu", hostUserId).P("ht", hostToken).P("src", deckSource).P("col", collectionId)
                .P("n", (short)movieIds.Count).P("t", (short)secondsTotal);
            cmd.Parameters.Add(new NpgsqlParameter("f", NpgsqlDbType.Jsonb)
                { Value = filters == null ? DBNull.Value : JsonSerializer.Serialize(filters) });
            roomId = (int)(await cmd.ExecuteScalarAsync())!;
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            await tx.RollbackAsync();
            return null;
        }

        await using (var cmd = conn.Cmd("""
            INSERT INTO room_movie (room_id, movie_id, position)
            SELECT @r, m.id, m.pos::smallint
            FROM unnest(@ids) WITH ORDINALITY AS m(id, pos)
            """, tx).P("r", roomId).P("ids", movieIds.ToArray()))
            await cmd.ExecuteNonQueryAsync();

        await tx.CommitAsync();
        return roomId;
    }

    /// <summary>Активная комната по коду (не закрыта и не устарела).</summary>
    public async Task<Room?> GetByCodeAsync(string code)
    {
        await using var conn = await db.OpenAsync();
        return await GetByCodeAsync(conn, null, code, false);
    }

    public async Task<Room?> GetByCodeAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, string code, bool forUpdate)
    {
        await using var cmd = conn.Cmd($"""
            SELECT {RoomCols} FROM room r LEFT JOIN collection c ON c.id = r.collection_id
            WHERE r.code = @code AND r.status <> 'Finished' AND r.expires_at > now()
            {(forUpdate ? "FOR UPDATE OF r" : "")}
            """, tx).P("code", code.ToUpperInvariant());
        await using var r = await cmd.ExecuteReaderAsync();
        return await r.ReadAsync() ? ReadRoom(r) : null;
    }

    public async Task<Room?> GetScreenRoomAsync(string code, int? nightId, bool includeExpired = false)
    {
        await using var conn = await db.OpenAsync();
        await using var cmd = conn.Cmd($"""
            SELECT {RoomCols} FROM room r LEFT JOIN collection c ON c.id = r.collection_id
            WHERE r.code = @code
                AND (r.status <> 'Finished' OR EXISTS (SELECT 1 FROM match_result mr WHERE mr.room_id = r.id))
                AND ((@id::int IS NULL AND r.expires_at > now())
                     OR (r.id = @id::int AND (@old OR r.expires_at > now())))
            ORDER BY (r.status = 'Finished'), r.id DESC LIMIT 1
            """).P("code", code.ToUpperInvariant()).P("id", nightId).P("old", includeExpired);
        await using var reader = await cmd.ExecuteReaderAsync();
        return await reader.ReadAsync() ? ReadRoom(reader) : null;
    }

    /// <summary>Настройки колоды прошлого вечера для «Сыграть ещё раз»: фильтры и уже показанные фильмы.</summary>
    public async Task<(DeckFilters? Filters, int[] Shown)> GetReplayDeckAsync(int roomId)
    {
        await using var conn = await db.OpenAsync();
        await using var cmd = conn.Cmd("""
            SELECT r.filters::text, COALESCE((SELECT array_agg(rm.movie_id) FROM room_movie rm WHERE rm.room_id = r.id), '{}')
            FROM room r WHERE r.id = @id
            """).P("id", roomId);
        await using var r = await cmd.ExecuteReaderAsync();
        if (!await r.ReadAsync()) return (null, []);
        var filters = r.IsDBNull(0) ? null : JsonSerializer.Deserialize<DeckFilters>(r.GetString(0));
        return (filters, r.GetFieldValue<int[]>(1));
    }

    /// <summary>
    /// Фильмы всех вечеров, которые этот браузер проводил как организатор: у него есть cookie km_host_{код} с токеном
    /// каждой комнаты (живут сутки). Так «Сыграть ещё раз» не повторяет и позапрошлые вечера, без ссылки комнаты на комнату.
    /// </summary>
    public async Task<int[]> ShownToHostAsync(Guid[] hostTokens)
    {
        if (hostTokens.Length == 0) return [];
        await using var conn = await db.OpenAsync();
        await using var cmd = conn.Cmd("""
            SELECT DISTINCT rm.movie_id FROM room_movie rm JOIN room r ON r.id = rm.room_id WHERE r.host_token = ANY(@t)
            """).P("t", hostTokens);
        var ids = new List<int>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync()) ids.Add(r.GetInt32(0));
        return ids.ToArray();
    }

    public async Task<Room?> GetByIdAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int id, bool forUpdate = false)
    {
        await using var cmd = conn.Cmd($"""
            SELECT {RoomCols} FROM room r LEFT JOIN collection c ON c.id = r.collection_id
            WHERE r.id = @r {(forUpdate ? "FOR UPDATE OF r" : "")}
            """, tx).P("r", id);
        await using var reader = await cmd.ExecuteReaderAsync();
        return await reader.ReadAsync() ? ReadRoom(reader) : null;
    }

    public async Task<List<Participant>> GetParticipantsAsync(int roomId)
    {
        await using var conn = await db.OpenAsync();
        return await GetParticipantsAsync(conn, null, roomId);
    }

    public async Task<List<Participant>> GetParticipantsAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int roomId)
    {
        await using var cmd = conn.Cmd($"""
            SELECT {PartCols} FROM participant p JOIN avatar a ON a.id = p.avatar_id
            WHERE p.room_id = @r ORDER BY p.joined_at, p.id
            """, tx).P("r", roomId);
        await using var r = await cmd.ExecuteReaderAsync();
        var list = new List<Participant>();
        while (await r.ReadAsync()) list.Add(ReadPart(r));
        return list;
    }

    /// <summary>Участник этой комнаты для данного гостя или пользователя.</summary>
    public async Task<Participant?> FindParticipantAsync(int roomId, Guid? guestToken, int? userId)
    {
        if (guestToken == null && userId == null) return null;
        await using var conn = await db.OpenAsync();
        await using var cmd = conn.Cmd($"""
            SELECT {PartCols} FROM participant p JOIN avatar a ON a.id = p.avatar_id
            WHERE p.room_id = @r AND (p.guest_token = @g OR p.user_id = @u)
            ORDER BY (p.user_id = @u) DESC NULLS LAST LIMIT 1
            """).P("r", roomId).P("g", guestToken).P("u", userId);
        await using var r = await cmd.ExecuteReaderAsync();
        return await r.ReadAsync() ? ReadPart(r) : null;
    }

    public async Task<int> InsertParticipantAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int roomId, int? userId,
        Guid? guestToken, string nickname, int avatarId, string color)
    {
        await using var cmd = conn.Cmd("""
            INSERT INTO participant (room_id, user_id, guest_token, nickname, avatar_id, avatar_color)
            VALUES (@r, @u, @g, @n, @a, @c) RETURNING id
            """, tx).P("r", roomId).P("u", userId).P("g", guestToken).P("n", nickname).P("a", (short)avatarId).P("c", color);
        return (int)(await cmd.ExecuteScalarAsync())!;
    }

    public async Task SetAvatarAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int participantId, int avatarId)
    {
        await using var cmd = conn.Cmd("UPDATE participant SET avatar_id = @a WHERE id = @id", tx)
            .P("a", (short)avatarId).P("id", participantId);
        await cmd.ExecuteNonQueryAsync();
    }

    /// <summary>Lobby → Swiping. false — комната уже не в лобби.</summary>
    public async Task<bool> StartAsync(int roomId, DateTime endsAtUtc)
    {
        await using var conn = await db.OpenAsync();
        await using var cmd = conn.Cmd("""
            UPDATE room SET status = 'Swiping', started_at = now(), ends_at = @e WHERE id = @id AND status = 'Lobby'
            """).P("e", endsAtUtc).P("id", roomId);
        return await cmd.ExecuteNonQueryAsync() == 1;
    }

    /// <summary>Добавляет тапы Хрумки участнику; возвращает (его тапы, всего в комнате).</summary>
    public async Task<(int Mine, int Total)> AddTapsAsync(int roomId, int participantId, int taps)
    {
        await using var conn = await db.OpenAsync();
        await using var cmd = conn.Cmd("""
            WITH up AS (
              INSERT INTO tap_stat (room_id, participant_id, taps)
              SELECT r.id, @p, @n FROM room r WHERE r.id = @r AND r.status IN ('Lobby', 'Voting') FOR SHARE
              ON CONFLICT (room_id, participant_id) DO UPDATE SET taps = tap_stat.taps + EXCLUDED.taps
              RETURNING taps)
            SELECT (SELECT taps FROM up),
                   (SELECT COALESCE(sum(taps), 0) FROM tap_stat WHERE room_id = @r AND participant_id <> @p) + (SELECT taps FROM up)
            """).P("r", roomId).P("p", participantId).P("n", taps);
        await using var r = await cmd.ExecuteReaderAsync();
        await r.ReadAsync();
        return r.IsDBNull(0) ? (0, 0) : (r.GetInt32(0), (int)r.GetInt64(1));
    }

    public async Task<Dictionary<int, int>> GetTapsAsync(int roomId)
    {
        await using var conn = await db.OpenAsync();
        return await GetTapsAsync(conn, null, roomId);
    }

    public async Task<Dictionary<int, int>> GetTapsAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int roomId)
    {
        await using var cmd = conn.Cmd("SELECT participant_id, taps FROM tap_stat WHERE room_id = @r", tx).P("r", roomId);
        await using var r = await cmd.ExecuteReaderAsync();
        var d = new Dictionary<int, int>();
        while (await r.ReadAsync()) d[r.GetInt32(0)] = r.GetInt32(1);
        return d;
    }

    private const string NightSql = """
        SELECT r.id, r.code, p.joined_at, p.nickname, a.code, p.avatar_color,
               (SELECT count(*) FROM swipe s WHERE s.participant_id = p.id AND s.decision <> 'Skip')::int,
               m.id, m.title,
               (SELECT path FROM movie_image i WHERE i.movie_id = m.id AND i.kind = 'poster' ORDER BY sort, id LIMIT 1),
               p.night_role, r.status
        FROM participant p JOIN room r ON r.id = p.room_id JOIN avatar a ON a.id = p.avatar_id
        LEFT JOIN match_result mr ON mr.room_id = r.id LEFT JOIN movie m ON m.id = mr.movie_id
        """;

    public async Task<NightSummary?> GetLastGuestNightAsync(Guid guestToken, int? nightId = null)
    {
        await using var conn = await db.OpenAsync();
        await using var cmd = conn.Cmd(NightSql + """
             WHERE p.guest_token = @g AND p.user_id IS NULL AND (@night::int IS NULL OR r.id = @night::int)
             ORDER BY p.joined_at DESC LIMIT 1
            """).P("g", guestToken).P("night", nightId);
        await using var reader = await cmd.ExecuteReaderAsync();
        return await reader.ReadAsync() ? ReadNight(reader) : null;
    }

    public async Task<List<NightSummary>> GetUserNightsAsync(int userId)
    {
        await using var conn = await db.OpenAsync();
        await using var cmd = conn.Cmd(NightSql + " WHERE p.user_id = @u ORDER BY p.joined_at DESC").P("u", userId);
        await using var reader = await cmd.ExecuteReaderAsync();
        var list = new List<NightSummary>();
        while (await reader.ReadAsync()) list.Add(ReadNight(reader));
        return list;
    }

    private static NightSummary ReadNight(NpgsqlDataReader r) => new(
        r.GetInt32(0), r.GetString(1), r.GetDateTime(2), r.GetString(3), r.GetString(4), r.GetString(5), r.GetInt32(6),
        r.IsDBNull(7) ? null : r.GetInt32(7), r.Get<string>("title"), r.IsDBNull(9) ? null : r.GetString(9),
        r.Get<string>("night_role"), r.GetString(11));
}
