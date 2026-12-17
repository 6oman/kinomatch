# КиноМэтч

Групповой выбор фильма в реальном времени. ASP.NET Core 10 (Razor Pages + SignalR), PostgreSQL, доступ к БД только через ADO.NET (Npgsql), без EF Core и Dapper.

Учебный проект Московского Политеха, курс «Проектирование интернет-приложений» (преподаватель Шульга М. В.).
**Авторы:** Андрей Андреев, Игорь Софинский · группа 241-363 · вопросы — Telegram [@gggoman](https://t.me/gggoman).
**Сайт:** https://85-155-125-104.sslip.io

**База данных:** 26 таблиц в 4 группах (каталог 10, пользователи 5, игра 9, сервис 2) + представление `v_movie_stats`; схема — `db/schema.sql`, миграции — `db/v2.sql…v4.sql`. Составные внешние ключи вместо «двойных связей», рекурсий нет.

## Запуск локально

1. Установить .NET 10 SDK и PostgreSQL 16+.
2. Создать пользователя и базу:
   ```bash
   sudo -u postgres psql -c "CREATE USER kinomatch WITH PASSWORD 'kinomatch'"
   sudo -u postgres psql -c "CREATE DATABASE kinomatch OWNER kinomatch"
   ```
   Строка подключения для разработки лежит в `src/KinoMatch.Web/appsettings.Development.json`.
3. Запустить:
   ```bash
   cd src/KinoMatch.Web
   dotnet run
   ```
   Сайт: http://localhost:5240. При первом старте приложение само применяет `db/schema.sql` и `db/seed.sql`
   (если в базе нет таблиц) и создаёт администратора `admin@kinomatch.local` / `admin12345`.

Применить скрипты вручную (на чистой базе):
```bash
psql -h localhost -U kinomatch -d kinomatch -v ON_ERROR_STOP=1 -f db/schema.sql -f db/seed.sql
```
Пересоздать базу с нуля: `DROP DATABASE kinomatch; CREATE DATABASE kinomatch OWNER kinomatch;` и перезапустить приложение.

### Телефоны в той же Wi‑Fi
Приложение слушает `0.0.0.0:5240`. Открой проектор по адресу `http://<IP ноутбука>:5240` — тогда QR-код будет вести на этот же адрес.
На сервере адрес для QR задаётся в `appsettings.Production.json`: `"PublicBaseUrl": "https://kinomatch.example"`.

### Настройки
| Ключ | Где | Зачем |
|---|---|---|
| `ConnectionStrings:Default` | appsettings.{Env}.json | PostgreSQL |
| `PublicBaseUrl` | appsettings.json | адрес в QR-коде (пусто — адрес из запроса) |
| `Admin:Password` | appsettings.Production.json / secrets.local.json | пароль админа при первом запуске |

`appsettings.Production.json`, `secrets.local.json` и `keys/` в `.gitignore`.

## Проверка

```bash
python3 -m pip install playwright opencv-python
python3 -m playwright install chromium
python3 tests/e2e.py  # приложение должно быть запущено
```
Скрипт проверяет этапы 1–6, включая QR, игру трёх телефонов до итогов, каталог, сохранённые фильмы и правку в админке. Для установленного Google Chrome можно задать путь через `KM_CHROME`. Если macOS запрещает запуск многопроцессного Chromium с ошибкой `MachPortRendezvousServer`, запусти тест с `KM_CHROMIUM_SINGLE_PROCESS=1`. В этом режиме у каждого профиля свой экземпляр браузера.

## Структура
```
db/schema.sql, db/seed.sql            — схема (27 таблиц) и демо-данные
src/KinoMatch.Web/Program.cs          — DI, cookie-авторизация, SignalR, маршруты
  Data/Db.cs, Data/DbInitializer.cs   — соединения Npgsql, автоприменение скриптов, админ
  Data/Repositories/*.cs              — весь SQL (MovieRepo, RoomRepo, UserRepo)
  Domain/Models.cs                    — record-классы
  Services/GameService.cs             — правила игры (код комнаты, колода, время, вход, старт)
  Hubs/RoomHub.cs                     — SignalR
  Pages/                              — Razor Pages (разметка из design/*.html)
  wwwroot/css, js                     — стили и скрипты экранов (перенесены из дизайна)
tests/e2e.py                          — сквозная проверка в headless Chrome
```

## Импорт каталога при старте

Если в БД меньше 50 фильмов, приложение ищет экспорт `data/movies.json` в папке приложения, рядом со сборкой, в корне решения и в соседней папке проекта. В рабочей папке поддерживается также `tools/Import/data/movies.json`. Для конкретного файла задай `Import__Path` в окружении. Изображения размести рядом с JSON в `movies/{tmdbId}/poster.jpg` и `movies/{tmdbId}/still1.jpg` … `still4.jpg`.

Импорт принимает массив фильмов по контракту `tools/Import` с TMDB ID, базовыми полями, жанрами, актёрами, рейтингами, изображениями и рецензиями. Приложение дополняет существующие карточки, добавляет новые и пишет результат в `import_log`. Если файла нет или его не удаётся прочитать, доступен текущий каталог. Порог применяется ко всей загрузке: например, при 32 фильмах из экспорта импортируются все подходящие записи.

`python3 tests/import_smoke.py` проверяет запуск с искусственным экспортом, повторный запуск и порог на отдельной временной базе. Перед тестом собери решение и проверь, что локальная роль PostgreSQL может создавать тестовые базы.
