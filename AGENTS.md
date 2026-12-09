# AGENTS.md — правила для агента (Codex)

- Сначала прочитай PROGRESS.md (что готово, API хаба и репозиториев, cookies), затем ../handoff-gpt/ARCHITECTURE.md и ../handoff-gpt/TASKS.md. Дизайн — ../design/*.html (утверждён, переносить почти без изменений).
- БД только через ADO.NET (Npgsql, @-параметры). Без EF Core/Dapper. SQL только в Data/Repositories.
- Схема: db/schema.sql, демо-данные: db/seed.sql (применяются при старте, если таблиц нет). Таблицы в snake_case, пользователи — `users`.
- Запуск: `export PATH=$HOME/.dotnet:$PATH` (или brew dotnet), PostgreSQL: Host=localhost;Database=kinomatch;Username=kinomatch;Password=kinomatch; `dotnet run --project src/KinoMatch.Web`.
- Тесты: tests/e2e.py (Python Playwright, headless Chrome). Не ломай существующие проверки; добавляй свои на каждый этап.
- signalr.min.js объявляет глобальные `t` и `e` — не заводи в скриптах страниц переменные с такими именами.
- После каждого этапа: dotnet build без ошибок, e2e зелёный, запись в PROGRESS.md, git commit.
- Секреты (ключи API, пароли сервера) не печатать и не коммитить: secrets.local.json и appsettings.Production.json в .gitignore.
