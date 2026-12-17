using KinoMatch.Web.Data.Repositories;
using KinoMatch.Web.Domain;
using Microsoft.AspNetCore.Identity;

namespace KinoMatch.Web.Data;

/// <summary>При старте: если таблиц нет — применяет db/schema.sql и db/seed.sql; создаёт админа, если его нет.</summary>
public static class DbInitializer
{
    public const string AdminEmail = "admin@kinomatch.local";

    public static async Task RunAsync(IServiceProvider sp, ILogger log)
    {
        var db = sp.GetRequiredService<Db>();
        var cfg = sp.GetRequiredService<IConfiguration>();
        var dir = Path.Combine(AppContext.BaseDirectory, "db");

        await using (var conn = await db.OpenAsync())
        {
            await using var check = conn.Cmd("SELECT to_regclass('public.movie') IS NOT NULL");
            var exists = (bool)(await check.ExecuteScalarAsync())!;
            if (!exists)
            {
                log.LogInformation("База пустая — применяю schema.sql и seed.sql из {Dir}", dir);
                await using var tx = await conn.BeginTransactionAsync();
                foreach (var file in new[] { "schema.sql", "seed.sql" })
                {
                    await using var cmd = conn.Cmd(await File.ReadAllTextAsync(Path.Combine(dir, file)), tx);
                    await cmd.ExecuteNonQueryAsync();
                }
                await tx.CommitAsync();
            }
            // round…v3 знают про таблицы до 17.12 (final_bet, revote_ballot, tap_stat): нужны только старой базе
            await using var legacyCheck = conn.Cmd("SELECT to_regclass('public.final_bet') IS NOT NULL");
            var legacy = (bool)(await legacyCheck.ExecuteScalarAsync())!;
            var migrations = legacy ? new[] { "round.sql", "catalog.sql", "v2.sql", "v3.sql", "v4.sql" } : new[] { "v4.sql" };
            foreach (var file in migrations)
            {
                await using var migration = conn.Cmd(await File.ReadAllTextAsync(Path.Combine(dir, file)));
                await migration.ExecuteNonQueryAsync();
            }
        }

        var users = sp.GetRequiredService<UserRepo>();
        if (await users.FindByEmailAsync(AdminEmail) == null)
        {
            // Пароль по умолчанию только для локального запуска; на сервере задаётся через Admin:Password
            var password = cfg["Admin:Password"] ?? "admin12345";
            var hash = new PasswordHasher<User>().HashPassword(null!, password);
            await users.CreateAsync(AdminEmail, hash, "Админ", 16, "corn", null, isAdmin: true);
            log.LogInformation("Создан администратор {Email}", AdminEmail);
        }
    }
}
