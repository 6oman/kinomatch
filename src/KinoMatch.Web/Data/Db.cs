using Npgsql;

namespace KinoMatch.Web.Data;

/// <summary>Фабрика соединений с PostgreSQL. Только ADO.NET (Npgsql), без ORM.</summary>
public sealed class Db
{
    private readonly NpgsqlDataSource _source;

    public Db(IConfiguration cfg)
    {
        var cs = cfg.GetConnectionString("Default")
                 ?? throw new InvalidOperationException("Не задана строка подключения ConnectionStrings:Default");
        _source = NpgsqlDataSource.Create(cs);
    }

    public async Task<NpgsqlConnection> OpenAsync()
    {
        return await _source.OpenConnectionAsync();
    }
}

public static class NpgsqlExt
{
    public static NpgsqlCommand Cmd(this NpgsqlConnection conn, string sql, NpgsqlTransaction? tx = null)
        => new(sql, conn, tx);

    public static NpgsqlCommand P(this NpgsqlCommand cmd, string name, object? value)
    {
        cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return cmd;
    }

    public static T? Get<T>(this NpgsqlDataReader r, string col)
    {
        var i = r.GetOrdinal(col);
        return r.IsDBNull(i) ? default : r.GetFieldValue<T>(i);
    }
}
