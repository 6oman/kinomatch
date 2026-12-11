using KinoMatch.Web.Domain;
using Npgsql;

namespace KinoMatch.Web.Data.Repositories;

public sealed class UserRepo(Db db)
{
    private const string Cols = "id, email, password_hash, nickname, avatar_id, avatar_color, created_at";

    private static User Read(NpgsqlDataReader r) => new(
        r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetString(3),
        r.IsDBNull(4) ? null : r.GetInt16(4), r.GetString(5), r.GetDateTime(6));

    public async Task<User?> FindByEmailAsync(string email)
    {
        await using var conn = await db.OpenAsync();
        await using var cmd = conn.Cmd($"SELECT {Cols} FROM users WHERE lower(email) = lower(@e)").P("e", email.Trim());
        await using var r = await cmd.ExecuteReaderAsync();
        return await r.ReadAsync() ? Read(r) : null;
    }

    public async Task<User?> GetAsync(int id)
    {
        await using var conn = await db.OpenAsync();
        await using var cmd = conn.Cmd($"SELECT {Cols} FROM users WHERE id = @id").P("id", id);
        await using var r = await cmd.ExecuteReaderAsync();
        return await r.ReadAsync() ? Read(r) : null;
    }

    public async Task<List<string>> GetRolesAsync(int userId)
    {
        await using var conn = await db.OpenAsync();
        await using var cmd = conn.Cmd(
            "SELECT r.name FROM user_role ur JOIN role r ON r.id = ur.role_id WHERE ur.user_id = @u ORDER BY r.id").P("u", userId);
        await using var r = await cmd.ExecuteReaderAsync();
        var list = new List<string>();
        while (await r.ReadAsync()) list.Add(r.GetString(0));
        return list;
    }

    /// <summary>
    /// Регистрация в одной транзакции: пользователь, роль User (и Admin при isAdmin), системные списки
    /// и перенос гостевых участий по GuestToken. Возвращает null, если почта занята.
    /// </summary>
    public async Task<int?> CreateAsync(string email, string passwordHash, string nickname, int avatarId, string color,
        Guid? guestToken, bool isAdmin = false)
    {
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        int userId;
        try
        {
            await using var cmd = conn.Cmd("""
                INSERT INTO users (email, password_hash, nickname, avatar_id, avatar_color)
                VALUES (@e, @h, @n, @a, @c) RETURNING id
                """, tx).P("e", email.Trim()).P("h", passwordHash).P("n", nickname).P("a", (short)avatarId).P("c", color);
            userId = (int)(await cmd.ExecuteScalarAsync())!;
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            await tx.RollbackAsync();
            return null;
        }

        await using (var cmd = conn.Cmd("""
            INSERT INTO user_role (user_id, role_id)
            SELECT @u, id FROM role WHERE name = 'User' OR (@admin AND name = 'Admin')
            """, tx).P("u", userId).P("admin", isAdmin))
            await cmd.ExecuteNonQueryAsync();

        await using (var cmd = conn.Cmd("""
            INSERT INTO user_list (user_id, name, is_system) VALUES (@u, @want, true), (@u, @seen, true)
            """, tx).P("u", userId).P("want", WatchlistRepo.Want).P("seen", WatchlistRepo.Seen))
            await cmd.ExecuteNonQueryAsync();

        if (guestToken is { } gt)
        {
            // Гостевые игры с этим токеном становятся играми пользователя — статистика кабинета считается по participant.user_id
            await using var cmd = conn.Cmd(
                "UPDATE participant SET user_id = @u WHERE guest_token = @g AND user_id IS NULL", tx).P("u", userId).P("g", gt);
            await cmd.ExecuteNonQueryAsync();
            await WatchlistRepo.TransferSupersAsync(conn, tx, userId);
        }

        await tx.CommitAsync();
        return userId;
    }

    public async Task<bool> AnyWithEmailAsync(string email) => await FindByEmailAsync(email) != null;
}
