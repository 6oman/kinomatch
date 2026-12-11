using KinoMatch.Web.Domain;
using Npgsql;

namespace KinoMatch.Web.Data.Repositories;

/// <summary>
/// «Свои колоды»: пользователь сохраняет набор фильмов из каталога (collection с owner_user_id),
/// может открыть его всем (is_public) — тогда из колоды играют другие.
/// Подборки сайта — те же строки collection, но с owner_user_id IS NULL.
/// </summary>
public sealed class DeckRepo(Db db)
{
    public const int MinMovies = 5, MaxMovies = 40, MaxName = 60;
    private static readonly string[] Colors = ["soda", "corn", "coral", "sky", "pink"];

    /// <summary>Мои колоды и публичные колоды других игроков; у каждой — 3 постера для «веера».</summary>
    public async Task<List<UserDeck>> ListAsync(int? user)
    {
        await using var conn = await db.OpenAsync();
        await using var cmd = conn.Cmd("""
            SELECT c.id, c.name, c.color, c.is_public, c.owner_user_id = @u AS mine, u.nickname,
                   count(cm.movie_id)::int,
                   (array_agg(i.path ORDER BY cm.sort) FILTER (WHERE i.path IS NOT NULL))[1:3]
            FROM collection c
            JOIN users u ON u.id = c.owner_user_id
            LEFT JOIN collection_movie cm ON cm.collection_id = c.id
            LEFT JOIN movie_image i ON i.movie_id = cm.movie_id AND i.kind = 'poster' AND i.sort = 0
            WHERE c.owner_user_id = @u OR c.is_public
            GROUP BY c.id, u.nickname
            ORDER BY mine DESC, c.created_at DESC
            LIMIT 60
            """).P("u", user ?? 0);
        var list = new List<UserDeck>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
            list.Add(new(r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetBoolean(3), r.GetBoolean(4), r.GetString(5),
                r.GetInt32(6), r.IsDBNull(7) ? [] : r.GetFieldValue<string[]>(7)));
        return list;
    }

    /// <summary>Сохраняет колоду. Фильмы проверяются в той же вставке: скрытые и удалённые не попадут. Ошибка — текст для пользователя.</summary>
    public async Task<(int? Id, string? Error)> SaveAsync(int user, string name, bool isPublic, int[] movieIds)
    {
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        int id;
        try
        {
            await using var cmd = conn.Cmd("""
                INSERT INTO collection (name, color, sort, owner_user_id, is_public)
                VALUES (@n, @c, 100, @u, @p) RETURNING id
                """, tx).P("n", name).P("c", Colors[Random.Shared.Next(Colors.Length)]).P("u", user).P("p", isPublic);
            id = (int)(await cmd.ExecuteScalarAsync())!;
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return (null, "У тебя уже есть колода с таким названием");
        }

        // unnest … WITH ORDINALITY сохраняет порядок, в котором фильмы отмечали в каталоге
        await using (var cmd = conn.Cmd("""
            INSERT INTO collection_movie (collection_id, movie_id, sort)
            SELECT @id, x.movie_id, min(x.n) - 1
            FROM unnest(@ids) WITH ORDINALITY AS x(movie_id, n)
            JOIN movie m ON m.id = x.movie_id AND NOT m.hidden AND m.deleted_at IS NULL
            GROUP BY x.movie_id
            """, tx).P("id", id).P("ids", movieIds))
        {
            if (await cmd.ExecuteNonQueryAsync() < MinMovies)
            {
                await tx.RollbackAsync();
                return (null, $"В колоде должно быть хотя бы {MinMovies} фильмов");
            }
        }
        await tx.CommitAsync();
        return (id, null);
    }

    public async Task<bool> SetPublicAsync(int user, int id, bool isPublic)
    {
        await using var conn = await db.OpenAsync();
        await using var cmd = conn.Cmd("UPDATE collection SET is_public = @p WHERE id = @id AND owner_user_id = @u")
            .P("p", isPublic).P("id", id).P("u", user);
        return await cmd.ExecuteNonQueryAsync() == 1;
    }

    /// <summary>Удалить можно только свою колоду. Комнаты, сыгранные из неё, остаются (room.collection_id → NULL).</summary>
    public async Task<bool> DeleteAsync(int user, int id)
    {
        await using var conn = await db.OpenAsync();
        await using var cmd = conn.Cmd("DELETE FROM collection WHERE id = @id AND owner_user_id = @u").P("id", id).P("u", user);
        return await cmd.ExecuteNonQueryAsync() == 1;
    }

    /// <summary>Сколько фильмов в колоде, если играть из неё можно: подборка сайта, своя или публичная. Иначе null.</summary>
    public async Task<int?> PlayableCountAsync(int id, int? user)
    {
        await using var conn = await db.OpenAsync();
        await using var cmd = conn.Cmd("""
            SELECT (SELECT count(*) FROM collection_movie cm WHERE cm.collection_id = c.id)::int
            FROM collection c
            WHERE c.id = @id AND (c.owner_user_id IS NULL OR c.owner_user_id = @u OR c.is_public)
            """).P("id", id).P("u", user ?? 0);
        return await cmd.ExecuteScalarAsync() as int?;
    }
}
