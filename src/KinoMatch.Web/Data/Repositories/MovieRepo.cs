using KinoMatch.Web.Domain;
using Npgsql;

namespace KinoMatch.Web.Data.Repositories;

public sealed class MovieRepo(Db db)
{
    /// <summary>Порог качества для колоды «Наугад».</summary>
    public const decimal RandomMinRating = 6.5m;

    private const string Visible = " WHERE NOT m.hidden AND m.deleted_at IS NULL";

    /// <summary>Фильм годится для автоматической колоды: только с постером (без постера фильм остаётся в каталоге).</summary>
    private const string HasPoster = "EXISTS (SELECT 1 FROM movie_image pi WHERE pi.movie_id = m.id AND pi.kind = 'poster')";

    /// <summary>
    /// Каталог под российского зрителя для «Наугад» и колод по фильтрам: язык оригинала из списка, от 2000 голосов TMDB (ru — от 100).
    /// Пустые поля (каталог до повторного импорта) не отсекают фильм.
    /// </summary>
    private const string ForAudience = """
        (m.original_language IS NULL OR m.original_language IN ('en','ru','fr','de','it','es','sv','da','no','ja','ko','zh','cn'))
        AND (m.vote_count IS NULL OR m.vote_count >= CASE WHEN m.original_language = 'ru' THEN 100 ELSE 2000 END)
        """;

    /// <summary>Фильмы на ja/ko/zh — не больше 10% автоматической колоды.</summary>
    private const string Asian = "m.original_language IN ('ja','ko','zh')";

    /// <summary>id фильмов, годных для «Наугад»/фильтров (для подсчёта «подходит N» на /create).</summary>
    public async Task<HashSet<int>> DeckEligibleAsync()
    {
        await using var conn = await db.OpenAsync();
        await using var cmd = conn.Cmd($"SELECT m.id FROM movie m{Visible} AND {HasPoster} AND {ForAudience}");
        var set = new HashSet<int>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync()) set.Add(r.GetInt32(0));
        return set;
    }

    private const string LiteSql = """
        SELECT m.id, m.title, m.year, m.duration_min, m.age_rating, m.imdb_rating, m.kp_rating, m.color,
               (SELECT path FROM movie_image i WHERE i.movie_id = m.id AND i.kind = 'poster' ORDER BY sort LIMIT 1) AS poster,
               COALESCE((SELECT array_agg(genre_id::int ORDER BY genre_id) FROM movie_genre g WHERE g.movie_id = m.id), '{}') AS genres, m.tmdb_rating
        FROM movie m
        """;

    private static MovieLite ReadLite(NpgsqlDataReader r) => new(
        r.GetInt32(0), r.GetString(1), r.GetInt16(2), r.IsDBNull(3) ? null : r.GetInt16(3), r.GetInt16(4),
        r.IsDBNull(5) ? null : r.GetDecimal(5), r.IsDBNull(6) ? null : r.GetDecimal(6), r.GetString(7),
        r.IsDBNull(8) ? null : r.GetString(8), r.GetFieldValue<int[]>(9), r.IsDBNull(10) ? null : r.GetDecimal(10));

    public async Task<List<MovieLite>> GetCatalogLiteAsync()
    {
        await using var conn = await db.OpenAsync();
        await using var cmd = conn.Cmd(LiteSql + Visible + " ORDER BY m.popularity DESC, m.id");
        await using var r = await cmd.ExecuteReaderAsync();
        var list = new List<MovieLite>();
        while (await r.ReadAsync()) list.Add(ReadLite(r));
        return list;
    }

    private const string CardSql = """
        SELECT m.id, m.title, m.original_title, m.year, m.duration_min, m.age_rating, m.logline, m.synopsis,
               m.imdb_rating, m.kp_rating, m.rt_rating, m.metacritic_rating, m.country, m.popularity, m.color,
               (SELECT path FROM movie_image i WHERE i.movie_id = m.id AND kind = 'poster' ORDER BY sort, id LIMIT 1),
               ARRAY(SELECT path FROM movie_image i WHERE i.movie_id = m.id AND kind = 'still' ORDER BY sort, id LIMIT 3),
               ARRAY(SELECT g.name FROM movie_genre mg JOIN genre g ON g.id = mg.genre_id WHERE mg.movie_id = m.id ORDER BY g.id),
               ARRAY(SELECT p.name FROM movie_cast mc JOIN person p ON p.id = mc.person_id WHERE mc.movie_id = m.id AND role = 'director' ORDER BY sort, p.id),
               ARRAY(SELECT p.name FROM movie_cast mc JOIN person p ON p.id = mc.person_id WHERE mc.movie_id = m.id AND role = 'actor' ORDER BY sort, p.id),
               COALESCE((SELECT jsonb_agg(jsonb_build_object('Source', source, 'Excerpt', excerpt, 'Url', url) ORDER BY id)
                         FROM movie_review mr WHERE mr.movie_id = m.id), '[]'::jsonb)::text,
               m.tmdb_rating, m.hidden,
               ARRAY(SELECT COALESCE(mc.character_name, '') FROM movie_cast mc JOIN person p ON p.id = mc.person_id
                     WHERE mc.movie_id = m.id AND role = 'actor' ORDER BY sort, p.id)
        FROM movie m
        """;

    public async Task<MovieCard?> GetCardAsync(int id)
    {
        await using var conn = await db.OpenAsync();
        return (await ReadCardsAsync(conn, null, Visible + " AND m.id = @id", id)).SingleOrDefault();
    }

    public Task<List<MovieCard>> GetRoomCardsAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int room) =>
        ReadCardsAsync(conn, tx, " JOIN room_movie rm ON rm.movie_id = m.id WHERE rm.room_id = @id ORDER BY rm.position", room);

    public async Task<MovieCard?> GetCardAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int id) =>
        (await ReadCardsAsync(conn, tx, " WHERE m.id = @id", id)).SingleOrDefault();

    /// <summary>Сколько фильмов видно в каталоге — для главной.</summary>
    public async Task<int> CountVisibleAsync()
    {
        await using var conn = await db.OpenAsync();
        await using var cmd = conn.Cmd($"SELECT count(*)::int FROM movie m{Visible}");
        return (int)(await cmd.ExecuteScalarAsync())!;
    }

    public async Task<List<MovieCard>> GetCardsAsync(bool admin)
    {
        await using var conn = await db.OpenAsync();
        return await ReadCardsAsync(conn, null, (admin ? " WHERE m.deleted_at IS NULL" : Visible) + " ORDER BY m.popularity DESC, m.id", null);
    }

    public async Task<List<MovieLite>> SimilarAsync(int id)
    {
        await using var conn = await db.OpenAsync();
        await using var cmd = conn.Cmd(LiteSql + Visible + """
             AND m.id <> @id AND EXISTS (
                 SELECT 1 FROM movie_genre a JOIN movie_genre b USING (genre_id) WHERE a.movie_id = @id AND b.movie_id = m.id
             )
             ORDER BY m.popularity DESC, m.id LIMIT 3
            """).P("id", id);
        await using var reader = await cmd.ExecuteReaderAsync();
        var result = new List<MovieLite>();
        while (await reader.ReadAsync()) result.Add(ReadLite(reader));
        return result;
    }

    private static async Task<List<MovieCard>> ReadCardsAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, string tail, int? id)
    {
        await using var cmd = conn.Cmd(CardSql + tail, tx);
        if (id.HasValue) cmd.P("id", id.Value);
        await using var reader = await cmd.ExecuteReaderAsync();
        var result = new List<MovieCard>();
        while (await reader.ReadAsync())
            result.Add(new(reader.GetInt32(0), reader.GetString(1), Str(2), reader.GetInt16(3), Small(4), reader.GetInt16(5),
                Str(6), Str(7), Decimal(8), Decimal(9), Small(10), Small(11), Str(12), reader.GetDecimal(13), reader.GetString(14),
                Str(15), reader.GetFieldValue<string[]>(16), reader.GetFieldValue<string[]>(17), reader.GetFieldValue<string[]>(18),
                reader.GetFieldValue<string[]>(19), System.Text.Json.JsonSerializer.Deserialize<Review[]>(reader.GetString(20)) ?? [],
                Decimal(21), reader.GetBoolean(22), reader.GetFieldValue<string[]>(23)));

        return result;

        string? Str(int i) => reader.IsDBNull(i) ? null : reader.GetString(i);
        int? Small(int i) => reader.IsDBNull(i) ? null : reader.GetInt16(i);
        decimal? Decimal(int i) => reader.IsDBNull(i) ? null : reader.GetDecimal(i);
    }

    /// <summary>Жанры. visibleOnly — только жанры, у которых есть фильм не скрытый и не удалённый (каталог, создание комнаты); админке нужны все.</summary>
    public async Task<List<Genre>> GetGenresAsync(bool visibleOnly = false)
    {
        await using var conn = await db.OpenAsync();
        await using var cmd = conn.Cmd("SELECT g.id, g.name FROM genre g" + (visibleOnly ? """
             WHERE EXISTS (SELECT 1 FROM movie_genre mg JOIN movie m ON m.id = mg.movie_id
                           WHERE mg.genre_id = g.id AND NOT m.hidden AND m.deleted_at IS NULL)
            """ : "") + " ORDER BY g.id");
        await using var r = await cmd.ExecuteReaderAsync();
        var list = new List<Genre>();
        while (await r.ReadAsync()) list.Add(new Genre(r.GetInt16(0), r.GetString(1)));
        return list;
    }

    /// <summary>Подборки сайта (без колод пользователей) с числом фильмов, «веером» из 3 фильмов и 2 запасными для превью.</summary>
    public async Task<List<Collection>> GetCollectionsAsync()
    {
        await using var conn = await db.OpenAsync();
        var result = new List<(int Id, string Name, string Color, int Count, bool Featured)>();
        await using (var cmd = conn.Cmd($"""
            SELECT c.id, c.name, c.color, (SELECT count(*) FROM collection_movie cm JOIN movie m ON m.id = cm.movie_id WHERE cm.collection_id = c.id AND NOT m.hidden AND m.deleted_at IS NULL AND {HasPoster})::int,
                   COALESCE(c.featured_until >= current_date, false)
            FROM collection c WHERE c.owner_user_id IS NULL
            ORDER BY COALESCE(c.featured_until >= current_date, false) DESC, c.sort, c.id   -- актуальная подборка первой
            """))
        await using (var r = await cmd.ExecuteReaderAsync())
            while (await r.ReadAsync()) result.Add((r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetInt32(3), r.GetBoolean(4)));

        // Фильмы подборок: сначала с постером, затем по популярности — для «веера» на карточке колоды
        var members = new Dictionary<int, List<int>>();
        await using (var cmd = conn.Cmd("""
            SELECT cm.collection_id, cm.movie_id FROM collection_movie cm JOIN movie m ON m.id = cm.movie_id
            JOIN collection c ON c.id = cm.collection_id
            WHERE c.owner_user_id IS NULL AND NOT m.hidden AND m.deleted_at IS NULL
            ORDER BY cm.collection_id, EXISTS (SELECT 1 FROM movie_image i WHERE i.movie_id = m.id AND i.kind = 'poster') DESC,
                     m.popularity DESC, cm.sort
            """))
        await using (var r = await cmd.ExecuteReaderAsync())
            while (await r.ReadAsync())
            {
                if (!members.TryGetValue(r.GetInt32(0), out var l)) members[r.GetInt32(0)] = l = [];
                l.Add(r.GetInt32(1));
            }

        // В порядке показа каждая колода берёт 3 самых популярных фильма, ещё не занятых соседними обложками.
        var all = (await GetCatalogLiteAsync()).ToDictionary(m => m.Id);
        var used = new HashSet<int>();
        var fans = result.Select(c =>
        {
            var fan = (members.GetValueOrDefault(c.Id) ?? []).Where(id => all.ContainsKey(id) && !used.Contains(id)).Take(3).ToList();
            used.UnionWith(fan);
            return fan;
        }).ToList();
        // Ещё 2 фильма для боковых карт превью: не с этой плитки, по возможности и не с чужих
        return result.Select((c, i) =>
        {
            var rest = (members.GetValueOrDefault(c.Id) ?? []).Where(id => all.ContainsKey(id) && !fans[i].Contains(id)).ToList();
            var extra = rest.Where(id => !used.Contains(id)).Concat(rest.Where(used.Contains)).Take(2);
            return new Collection(c.Id, c.Name, c.Color, c.Count, c.Featured, fans[i].Select(id => all[id]).ToList(), extra.Select(id => all[id]).ToList());
        }).ToList();
    }

    /// <summary>Случайные фильмы для колоды. exclude — уже отобранные (ручной выбор).</summary>
    public async Task<List<int>> PickAsync(string source, int count, int? collectionId, DeckFilters? filters, int[] exclude)
    {
        if (count <= 0) return [];
        await using var conn = await db.OpenAsync();
        await using var cmd = conn.Cmd("");
        var where = new List<string> { "NOT m.hidden", "m.deleted_at IS NULL", "NOT (m.id = ANY(@ex))", HasPoster };
        cmd.P("ex", exclude);
        var audience = source is "random" or "filters" or "any";
        if (audience) where.Add(ForAudience);
        switch (source)
        {
            case "random":
                where.Add("GREATEST(COALESCE(m.imdb_rating, 0), COALESCE(m.kp_rating, 0), COALESCE(m.tmdb_rating, 0)) >= @minr");
                cmd.P("minr", RandomMinRating);
                break;
            case "preset":
                where.Add("EXISTS (SELECT 1 FROM collection_movie cm WHERE cm.movie_id = m.id AND cm.collection_id = @c)");
                cmd.P("c", collectionId ?? 0);
                break;
            case "filters":
                AddFilters(filters ?? DeckFilters.Any, where, cmd);
                break;
            case "any":
                break;
            default:
                throw new ArgumentException("Неизвестный источник колоды", nameof(source));
        }
        // Для колод с квотой читаем весь подходящий каталог в случайном порядке (сотни строк) и отбираем в C#.
        cmd.CommandText = $"SELECT m.id, COALESCE({Asian}, false) FROM movie m WHERE {string.Join(" AND ", where)} ORDER BY random()" +
            (audience ? "" : " LIMIT @n");
        cmd.P("n", count);
        var ids = new List<int>();
        int asianLeft = count / 10;
        await using var r = await cmd.ExecuteReaderAsync();
        while (ids.Count < count && await r.ReadAsync())
        {
            if (audience && r.GetBoolean(1) && asianLeft-- <= 0) continue;
            ids.Add(r.GetInt32(0));
        }
        return ids;
    }

    /// <summary>
    /// Единый фильтр каталога и создания комнаты (жанры, годы, длительность, оценка, возраст).
    /// Ids — все видимые фильмы под фильтр (каталог), Deck — те из них, что годятся в колоду (постер, зритель).
    /// </summary>
    public async Task<(List<int> Ids, List<int> Deck)> FilterAsync(DeckFilters filters)
    {
        await using var conn = await db.OpenAsync();
        await using var cmd = conn.Cmd("");
        var where = new List<string> { "NOT m.hidden", "m.deleted_at IS NULL" };
        AddFilters(filters, where, cmd);
        cmd.CommandText = $"SELECT m.id, {HasPoster} AND COALESCE({ForAudience}, false) FROM movie m WHERE {string.Join(" AND ", where)}";
        var ids = new List<int>();
        var deck = new List<int>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            ids.Add(r.GetInt32(0));
            if (r.GetBoolean(1)) deck.Add(r.GetInt32(0));
        }
        return (ids, deck);
    }

    /// <summary>
    /// Колода «Новое для тебя»: фильмы, которых пользователь ещё не видел ни в одной игре и не отметил «Смотрел».
    /// Сверху — жанры, которые он лайкал, и менее раскрученные фильмы (нижняя часть по популярности), с долей случайности.
    /// </summary>
    public async Task<List<int>> PersonalAsync(int user, int count)
    {
        await using var conn = await db.OpenAsync();
        await using var cmd = conn.Cmd($"""
            WITH mine AS (SELECT s.movie_id, s.decision FROM swipe s JOIN participant p ON p.id = s.participant_id WHERE p.user_id = @u),
            taste AS (SELECT mg.genre_id, count(*) AS w FROM mine JOIN movie_genre mg ON mg.movie_id = mine.movie_id
                      WHERE mine.decision IN ('Like', 'Super') GROUP BY mg.genre_id),
            seen AS (SELECT movie_id FROM mine
                     UNION SELECT i.movie_id FROM user_list_item i JOIN user_list l ON l.id = i.list_id WHERE l.user_id = @u AND i.watched),
            pool AS (SELECT m.id,
                            1 + COALESCE((SELECT sum(t.w) FROM taste t JOIN movie_genre mg ON mg.genre_id = t.genre_id WHERE mg.movie_id = m.id), 0) AS fit,
                            percent_rank() OVER (ORDER BY m.popularity) AS fame
                     FROM movie m{Visible} AND {HasPoster}
                       AND GREATEST(COALESCE(m.imdb_rating, 0), COALESCE(m.kp_rating, 0), COALESCE(m.tmdb_rating, 0)) >= @minr
                       AND NOT EXISTS (SELECT 1 FROM seen WHERE seen.movie_id = m.id))
            SELECT id FROM pool ORDER BY fit * (1.6 - fame) * (0.5 + random()) DESC LIMIT @n
            """).P("u", user).P("minr", RandomMinRating).P("n", count);
        var ids = new List<int>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync()) ids.Add(r.GetInt32(0));
        return ids;
    }

    /// <summary>Оставляет только существующие id (ручной выбор приходит из браузера).</summary>
    public async Task<List<int>> ExistingAsync(int[] ids)
    {
        if (ids.Length == 0) return [];
        await using var conn = await db.OpenAsync();
        await using var cmd = conn.Cmd("SELECT m.id FROM movie m" + Visible + " AND m.id = ANY(@ids)").P("ids", ids);
        var set = new HashSet<int>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync()) set.Add(r.GetInt32(0));
        return ids.Where(set.Contains).Distinct().ToList();
    }

    // Единственное место с правилами фильтров: каталог и /create спрашивают сервер (FilterAsync), колоду собирает PickAsync
    private static void AddFilters(DeckFilters f, List<string> where, NpgsqlCommand cmd)
    {
        if (f.Genres.Length > 0)
        {
            where.Add("EXISTS (SELECT 1 FROM movie_genre mg WHERE mg.movie_id = m.id AND mg.genre_id = ANY(@g))");
            cmd.P("g", f.Genres.Select(x => (short)x).ToArray());
        }
        var years = f.Years.Where(i => i >= 0 && i < DeckFilters.YearRanges.Length).Distinct().ToArray();
        if (years.Length > 0)
        {
            where.Add("EXISTS (SELECT 1 FROM unnest(@ylo, @yhi) AS r(lo, hi) WHERE m.year BETWEEN r.lo AND r.hi)");
            cmd.P("ylo", years.Select(i => DeckFilters.YearRanges[i].Lo).ToArray());
            cmd.P("yhi", years.Select(i => DeckFilters.YearRanges[i].Hi).ToArray());
        }
        if (f.Len is >= 0 and < 3 && DeckFilters.LenMax[f.Len] is int maxLen)
        {
            where.Add("m.duration_min <= @maxlen");
            cmd.P("maxlen", maxLen);
        }
        if (f.Rate is > 0 and < 4)
        {
            where.Add("GREATEST(COALESCE(m.imdb_rating, 0), COALESCE(m.kp_rating, 0), COALESCE(m.tmdb_rating, 0)) >= @minrate");
            cmd.P("minrate", DeckFilters.RateMin[f.Rate]);
        }
        if (f.Age is >= 0 and < 5)
        {
            where.Add("m.age_rating <= @maxage");
            cmd.P("maxage", DeckFilters.AgeMax[f.Age]);
        }
    }
}
