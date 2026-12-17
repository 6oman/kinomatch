using Npgsql;

namespace KinoMatch.Web.Data.Repositories;

/// <summary>Админка, кроме фильмов (их правит AdminMovieRepo): пользователи и роли, колоды, комнаты, журнал импорта.</summary>
public class AdminRepo(Db db)
{
    public record UserRow(int Id, string Email, string Nickname, DateTime CreatedAt, int Games, bool IsAdmin, int Decks);
    public record DeckRow(int Id, string Name, string? Author, int Count, bool IsPublic, DateTime CreatedAt, DateOnly? FeaturedUntil);
    public record RoomRow(int Id, string Code, string Status, string DeckSource, int Players, DateTime CreatedAt, string? Winner,
        int? WinnerId, string? DeckName, string[] Nicks);
    public record DeckMovie(int Id, string Title, int Year, string? Poster);
    public record ImportRow(string Source, DateTime StartedAt, DateTime? FinishedAt, int MoviesAdded, string? Errors);

    public async Task<List<UserRow>> UsersAsync()
    {
        await using var conn = await db.OpenAsync();
        await using var cmd = conn.Cmd("""
            SELECT u.id, u.email, u.nickname, u.created_at,
                   (SELECT count(DISTINCT p.room_id) FROM participant p WHERE p.user_id = u.id)::int,
                   EXISTS (SELECT 1 FROM user_role ur JOIN role r ON r.id = ur.role_id WHERE ur.user_id = u.id AND r.name = 'Admin'),
                   (SELECT count(*) FROM collection c WHERE c.owner_user_id = u.id)::int
            FROM users u ORDER BY u.created_at DESC LIMIT 200
            """);
        return await ReadAsync(cmd, r => new UserRow(r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetDateTime(3), r.GetInt32(4), r.GetBoolean(5), r.GetInt32(6)));
    }

    /// <summary>Выдать или снять роль Admin. Сам себе роль снять нельзя, чтобы не остаться без админки.</summary>
    public async Task<bool> SetAdminAsync(int userId, bool admin, int currentUser)
    {
        if (userId == currentUser) return false;
        await using var conn = await db.OpenAsync();
        await using var cmd = conn.Cmd(admin
            ? "INSERT INTO user_role (user_id, role_id) SELECT @u, id FROM role WHERE name = 'Admin' ON CONFLICT DO NOTHING"
            : "DELETE FROM user_role WHERE user_id = @u AND role_id = (SELECT id FROM role WHERE name = 'Admin')").P("u", userId);
        await cmd.ExecuteNonQueryAsync();
        return true;
    }

    /// <summary>Подборки сайта (Author = null) и открытые колоды игроков.</summary>
    public async Task<List<DeckRow>> DecksAsync()
    {
        await using var conn = await db.OpenAsync();
        await using var cmd = conn.Cmd("""
            SELECT c.id, c.name, u.nickname, (SELECT count(*) FROM collection_movie cm WHERE cm.collection_id = c.id)::int,
                   c.is_public, c.created_at, c.featured_until
            FROM collection c LEFT JOIN users u ON u.id = c.owner_user_id
            WHERE c.owner_user_id IS NULL OR c.is_public
            ORDER BY c.owner_user_id IS NOT NULL, c.sort, c.created_at DESC
            """);
        return await ReadAsync(cmd, r => new DeckRow(r.GetInt32(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2), r.GetInt32(3),
            r.GetBoolean(4), r.GetDateTime(5), r.IsDBNull(6) ? null : r.GetFieldValue<DateOnly>(6)));
    }

    /// <summary>Модерация: снять колоду игрока из публичных (сама колода остаётся у автора).</summary>
    public Task<int> HideDeckAsync(int id) =>
        ExecAsync("UPDATE collection SET is_public = false WHERE id = @id AND owner_user_id IS NOT NULL", id);

    /// <summary>«Актуальная» подборка сайта: первая в списке и со снегом до даты; null — обычная.</summary>
    public async Task<int> SetFeaturedAsync(int id, DateOnly? until)
    {
        await using var conn = await db.OpenAsync();
        await using var cmd = conn.Cmd("UPDATE collection SET featured_until = @d WHERE id = @id AND owner_user_id IS NULL")
            .P("id", id).P("d", until);
        return await cmd.ExecuteNonQueryAsync();
    }

    public async Task<List<RoomRow>> RoomsAsync()
    {
        await using var conn = await db.OpenAsync();
        await using var cmd = conn.Cmd("""
            SELECT r.id, r.code, r.status, r.deck_source, (SELECT count(*) FROM participant p WHERE p.room_id = r.id)::int,
                   r.created_at, m.title, m.id, c.name,
                   COALESCE((SELECT array_agg(p.nickname ORDER BY p.joined_at) FROM participant p WHERE p.room_id = r.id), '{}')
            FROM room r LEFT JOIN match_result mr ON mr.room_id = r.id LEFT JOIN movie m ON m.id = mr.movie_id
            LEFT JOIN collection c ON c.id = r.collection_id
            ORDER BY r.created_at DESC LIMIT 50
            """);
        return await ReadAsync(cmd, r => new RoomRow(r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetInt32(4),
            r.GetDateTime(5), r.IsDBNull(6) ? null : r.GetString(6), r.IsDBNull(7) ? null : r.GetInt32(7),
            r.IsDBNull(8) ? null : r.GetString(8), r.GetFieldValue<string[]>(9)));
    }

    /// <summary>Фильмы колод для раскрывающегося списка в админке: id колоды → фильмы по порядку.</summary>
    public async Task<Dictionary<int, List<DeckMovie>>> DeckMoviesAsync(int[] deckIds)
    {
        await using var conn = await db.OpenAsync();
        await using var cmd = conn.Cmd("""
            SELECT cm.collection_id, m.id, m.title, m.year,
                   (SELECT path FROM movie_image i WHERE i.movie_id = m.id AND i.kind = 'poster' ORDER BY sort, id LIMIT 1)
            FROM collection_movie cm JOIN movie m ON m.id = cm.movie_id
            WHERE cm.collection_id = ANY(@ids) ORDER BY cm.collection_id, cm.sort, m.title
            """).P("ids", deckIds);
        var result = new Dictionary<int, List<DeckMovie>>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            if (!result.TryGetValue(r.GetInt32(0), out var list)) result[r.GetInt32(0)] = list = [];
            list.Add(new DeckMovie(r.GetInt32(1), r.GetString(2), r.GetInt16(3), r.IsDBNull(4) ? null : r.GetString(4)));
        }
        return result;
    }

    /// <summary>Удалить зависшую комнату: каскадом уходят участники, свайпы, финал и итог.</summary>
    public Task<int> DeleteRoomAsync(int id) => ExecAsync("DELETE FROM room WHERE id = @id", id);

    public async Task<List<ImportRow>> ImportLogAsync()
    {
        await using var conn = await db.OpenAsync();
        await using var cmd = conn.Cmd("SELECT source, started_at, finished_at, movies_added, errors FROM import_log ORDER BY started_at DESC LIMIT 20");
        return await ReadAsync(cmd, r => new ImportRow(r.GetString(0), r.GetDateTime(1), r.IsDBNull(2) ? null : r.GetDateTime(2),
            r.GetInt32(3), r.IsDBNull(4) ? null : r.GetString(4)));
    }

    private async Task<int> ExecAsync(string sql, int id)
    {
        await using var conn = await db.OpenAsync();
        await using var cmd = conn.Cmd(sql).P("id", id);
        return await cmd.ExecuteNonQueryAsync();
    }

    private static async Task<List<T>> ReadAsync<T>(NpgsqlCommand cmd, Func<NpgsqlDataReader, T> map)
    {
        var list = new List<T>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync()) list.Add(map(r));
        return list;
    }
}
