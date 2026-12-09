using System.Text.Json;
using KinoMatch.Web.Domain;
using Npgsql;
using NpgsqlTypes;

namespace KinoMatch.Web.Data.Repositories;

public sealed class RoomRepo(Db db)
{
    private const string RoomCols = """
        r.id, r.code, r.host_token, r.status, r.mode, r.deck_source, r.collection_id, c.name AS collection_name,
        (SELECT count(*) FROM room_movie rm WHERE rm.room_id = r.id)::int AS deck, r.seconds_total, r.created_at, r.ends_at
        """;

    private static Room ReadRoom(NpgsqlDataReader r) => new(
        r.GetInt32(0), r.GetString(1), r.GetGuid(2), r.GetString(3), r.GetString(4), r.GetString(5),
        r.IsDBNull(6) ? null : r.GetInt32(6), r.IsDBNull(7) ? null : r.GetString(7), r.GetInt32(8), r.GetInt16(9),
        r.GetDateTime(10), r.IsDBNull(11) ? null : r.GetDateTime(11));

    private const string PartCols = """
        p.id, p.room_id, p.user_id, p.guest_token, p.nickname, p.avatar_id, a.code, p.avatar_color, p.joined_at
        """;

    private static Participant ReadPart(NpgsqlDataReader r) => new(
        r.GetInt32(0), r.GetInt32(1), r.IsDBNull(2) ? null : r.GetInt32(2), r.IsDBNull(3) ? null : r.GetGuid(3),
        r.GetString(4), r.GetInt16(5), r.GetString(6), r.GetString(7), r.GetDateTime(8));

    public async Task<List<Avatar>> GetAvatarsAsync()
    {
        await using var conn = await db.OpenAsync();
        await using var cmd = conn.Cmd("SELECT id, code, name, svg_path FROM avatar ORDER BY id");
        await using var r = await cmd.ExecuteReaderAsync();
        var list = new List<Avatar>();
        while (await r.ReadAsync()) list.Add(new Avatar(r.GetInt16(0), r.GetString(1), r.GetString(2), r.GetString(3)));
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
        string fillMode, DeckFilters? filters, int secondsTotal, IReadOnlyList<int> movieIds, ISet<int> picked)
    {
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        int roomId;
        try
        {
            await using var cmd = conn.Cmd("""
                INSERT INTO room (code, host_user_id, host_token, mode, deck_source, collection_id, fill_mode, filters, deck_size, seconds_total)
                VALUES (@code, @hu, @ht, 'tv', @src, @col, @fill, @f, @n, @t) RETURNING id
                """, tx)
                .P("code", code).P("hu", hostUserId).P("ht", hostToken).P("src", deckSource).P("col", collectionId)
                .P("fill", fillMode).P("n", (short)movieIds.Count).P("t", (short)secondsTotal);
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
            INSERT INTO room_movie (room_id, movie_id, position, is_picked)
            SELECT @r, m.id, m.pos::smallint, m.id = ANY(@picked)
            FROM unnest(@ids) WITH ORDINALITY AS m(id, pos)
            """, tx).P("r", roomId).P("ids", movieIds.ToArray()).P("picked", picked.ToArray()))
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

    /// <summary>Добавляет тапы хомяка участнику; возвращает (его тапы, всего в комнате).</summary>
    public async Task<(int Mine, int Total)> AddTapsAsync(int roomId, int participantId, int taps)
    {
        await using var conn = await db.OpenAsync();
        await using var cmd = conn.Cmd("""
            WITH up AS (
              INSERT INTO tap_stat (room_id, participant_id, taps) VALUES (@r, @p, @n)
              ON CONFLICT (room_id, participant_id) DO UPDATE SET taps = tap_stat.taps + EXCLUDED.taps
              RETURNING taps)
            SELECT (SELECT taps FROM up),
                   (SELECT COALESCE(sum(taps), 0) FROM tap_stat WHERE room_id = @r AND participant_id <> @p) + (SELECT taps FROM up)
            """).P("r", roomId).P("p", participantId).P("n", taps);
        await using var r = await cmd.ExecuteReaderAsync();
        await r.ReadAsync();
        return (r.GetInt32(0), (int)r.GetInt64(1));
    }

    public async Task<Dictionary<int, int>> GetTapsAsync(int roomId)
    {
        await using var conn = await db.OpenAsync();
        await using var cmd = conn.Cmd("SELECT participant_id, taps FROM tap_stat WHERE room_id = @r").P("r", roomId);
        await using var r = await cmd.ExecuteReaderAsync();
        var d = new Dictionary<int, int>();
        while (await r.ReadAsync()) d[r.GetInt32(0)] = r.GetInt32(1);
        return d;
    }

    /// <summary>Последний вечер гостя — для режима /auth?m=after («сохрани этот вечер»).</summary>
    public async Task<(string Code, string AvatarCode, string Color, string Nick, int Swipes)?> GetLastGuestNightAsync(Guid guestToken)
    {
        await using var conn = await db.OpenAsync();
        await using var cmd = conn.Cmd("""
            SELECT r.code, a.code, p.avatar_color, p.nickname,
                   (SELECT count(*) FROM swipe s WHERE s.participant_id = p.id AND s.decision <> 'Skip')::int
            FROM participant p JOIN room r ON r.id = p.room_id JOIN avatar a ON a.id = p.avatar_id
            WHERE p.guest_token = @g AND p.user_id IS NULL
            ORDER BY p.joined_at DESC LIMIT 1
            """).P("g", guestToken);
        await using var r = await cmd.ExecuteReaderAsync();
        if (!await r.ReadAsync()) return null;
        return (r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetInt32(4));
    }

    /// <summary>Вечера пользователя (включая сыгранные гостем до регистрации) — для кабинета.</summary>
    public async Task<List<(string Code, DateTime JoinedAt, string Nick, string AvatarCode, string Color)>> GetUserNightsAsync(int userId)
    {
        await using var conn = await db.OpenAsync();
        await using var cmd = conn.Cmd("""
            SELECT r.code, p.joined_at, p.nickname, a.code, p.avatar_color
            FROM participant p JOIN room r ON r.id = p.room_id JOIN avatar a ON a.id = p.avatar_id
            WHERE p.user_id = @u ORDER BY p.joined_at DESC
            """).P("u", userId);
        await using var r = await cmd.ExecuteReaderAsync();
        var list = new List<(string, DateTime, string, string, string)>();
        while (await r.ReadAsync()) list.Add((r.GetString(0), r.GetDateTime(1), r.GetString(2), r.GetString(3), r.GetString(4)));
        return list;
    }
}
