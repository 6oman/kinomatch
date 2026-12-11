namespace KinoMatch.Web.Data.Repositories;

/// <summary>
/// «Умный поиск» по каталогу. Два механизма PostgreSQL вместе:
/// 1) полнотекстовый (movie.search_doc + websearch_to_tsquery): находит слова в любой форме — «ограбление» ↔ «ограбления»;
/// 2) триграммы pg_trgm (word_similarity): находит с опечатками — «интерстелар» → «Интерстеллар», и по актёрам/режиссёрам.
/// Итоговое место = релевантность текста × 2 + похожесть названия + похожесть имени человека × 0,8.
/// </summary>
public sealed class SearchRepo(Db db)
{
    // ё → е и нижний регистр: «Ёлки» ищется как «елки»
    private const string Norm = "translate(lower({0}), 'ё', 'е')";
    private static string N(string column) => string.Format(Norm, column);

    private static readonly string WithTrgm = $"""
        WITH q AS (SELECT websearch_to_tsquery('russian', @q) AS ts, {N("@q")} AS s),
        people AS (
            SELECT mc.movie_id, max(word_similarity(q.s, {N("p.name")})) AS sim
            FROM person p JOIN movie_cast mc ON mc.person_id = p.id CROSS JOIN q
            WHERE {N("p.name")} %> q.s
            GROUP BY mc.movie_id)
        SELECT m.id
        FROM movie m CROSS JOIN q LEFT JOIN people pp ON pp.movie_id = m.id
        WHERE NOT m.hidden AND m.deleted_at IS NULL
          AND (m.search_doc @@ q.ts
               OR {N("m.title")} %> q.s
               OR {N("coalesce(m.original_title, '')")} %> q.s
               OR strpos({N("m.title")}, q.s) > 0
               OR pp.movie_id IS NOT NULL)
        ORDER BY ts_rank(m.search_doc, q.ts) * 2
                 + greatest(word_similarity(q.s, {N("m.title")}), word_similarity(q.s, {N("coalesce(m.original_title, '')")}))
                 + coalesce(pp.sim, 0) * 0.8 DESC,
                 m.popularity DESC
        LIMIT 60
        """;

    // Запасной вариант, если на сервере нет pg_trgm: полнотекстовый поиск + вхождение подстроки
    private static readonly string WithoutTrgm = $"""
        WITH q AS (SELECT websearch_to_tsquery('russian', @q) AS ts, {N("@q")} AS s)
        SELECT m.id
        FROM movie m CROSS JOIN q
        WHERE NOT m.hidden AND m.deleted_at IS NULL
          AND (m.search_doc @@ q.ts
               OR strpos({N("m.title || ' ' || coalesce(m.original_title, '')")}, q.s) > 0
               OR EXISTS (SELECT 1 FROM movie_cast mc JOIN person p ON p.id = mc.person_id
                          WHERE mc.movie_id = m.id AND strpos({N("p.name")}, q.s) > 0))
        ORDER BY ts_rank(m.search_doc, q.ts) DESC, m.popularity DESC
        LIMIT 60
        """;

    private bool? _trgm;

    /// <summary>id найденных фильмов, самые подходящие первыми.</summary>
    public async Task<List<int>> SearchAsync(string query)
    {
        await using var conn = await db.OpenAsync();
        if (_trgm is null)
        {
            await using var check = conn.Cmd("SELECT EXISTS (SELECT 1 FROM pg_extension WHERE extname = 'pg_trgm')");
            _trgm = (bool)(await check.ExecuteScalarAsync())!;
        }
        if (_trgm == true)
        {
            // порог похожести 0,5 вместо 0,6 по умолчанию: «ди каприо» находит «ДиКаприо»
            await using var threshold = conn.Cmd("SET pg_trgm.word_similarity_threshold = 0.5");
            await threshold.ExecuteNonQueryAsync();
        }
        await using var cmd = conn.Cmd(_trgm == true ? WithTrgm : WithoutTrgm).P("q", query);
        var ids = new List<int>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync()) ids.Add(r.GetInt32(0));
        return ids;
    }
}
