# КиноМэтч — прогресс (этапы 1–3 из TASKS.md)

Обновлено: 09.12.2026. Проверка: `python3 tests/e2e.py` — **30/30** на чистой базе (база удалена → `dotnet run` сам применил скрипты → тест).

## Этап 1. Каркас и база — готово
- `KinoMatch.sln` (классический .sln) + `src/KinoMatch.Web` (Razor Pages, net10.0). Пакеты: `Npgsql`, `QRCoder`. EF Core и Dapper не используются.
- `db/schema.sql` — **27 таблиц**: genre, movie, movie_image, movie_review, person, movie_cast, movie_genre, avatar, collection, collection_movie, users, role, user_role, user_genre_interest, user_list, user_list_item, room, participant, room_movie (с `is_picked` вместо отдельной RoomPick), swipe, revote_ballot, match_result, tap_stat, achievement, participant_achievement, final_bet, import_log.
  Ограничения: уникальный `swipe(participant_id, movie_id)`; `room.code` уникален среди активных (частичный индекс `WHERE status <> 'Finished'`) и проверяется CHECK `^[A-HJ-NP-Z]{4}$`; `participant(room_id, avatar_id)` и `participant(room_id, lower(nickname))` уникальны; `lower(users.email)` уникален; CHECK на рейтинги, возраст 0/6/12/16/18, статусы, решения свайпа.
  Таблицы в snake_case; `User` → `users` (user — зарезервированное слово PostgreSQL).
- `db/seed.sql` — роли User/Admin, 16 аватаров, 10 жанров, 32 фильма (русские названия, годы, длительность, возраст, IMDb/КП, логлайн, синопсис, страна, популярность, цвет заглушки), 4 подборки, 7 ачивок, несколько людей и рецензий. Картинки только у Интерстеллара (постер + кадр `still1.jpg`), Начала, Дюны, Довода — в `wwwroot/movies/{id}/`; у остальных интерфейс рисует цветную заглушку с названием.
- Админ создаётся в C# (`DbInitializer`), хеш — `PasswordHasher<User>`: `admin@kinomatch.local` / `admin12345` (на сервере — `Admin:Password`).
- Автоприменение схемы: если `to_regclass('public.movie')` пуст — schema.sql + seed.sql в одной транзакции. Скрипты копируются в `bin/.../db/` через csproj.
- Главная `/` — перенос `design/index.html` (iframe-превью экранов — статичные копии дизайна в `wwwroot/demo/`).

## Этап 2. Вход и регистрация — готово
- `/auth` (`?m=login|register|after`) по `design/auth.html`. Одна форма, режим в скрытом поле `mode`; клиентская валидация из дизайна + та же на сервере.
- Хеш — только `PasswordHasher<User>`; cookie-аутентификация (`km_auth`, 30 дней, sliding), роли — клеймы `ClaimTypes.Role`.
- Неверный пароль и неизвестная почта → одна ошибка «Неверная почта или пароль». Занятая почта при регистрации → «Эта почта уже занята — войди в аккаунт».
- Регистрация в **одной транзакции** (`UserRepo.CreateAsync`): users + user_role + системные списки «Хочу посмотреть»/«Любимое» + `UPDATE participant SET user_id … WHERE guest_token = @cookie`. После — редирект в `/me`.
- Аватар при регистрации: зверёк и цвет последнего гостевого вечера (иначе Лисёнок), «Сменить» перебирает зверьков.
- `?m=after` показывает «Итоги вечера сохранятся» с кодом комнаты и числом оценок последнего гостевого вечера (роли/победителя пока нет — этап 5).
- `/me` — временный кабинет: ник, аватар, «Мои вечера» (видно перенос гостевой игры), выход. `/admin` — заглушка с политикой Admin; без роли → `/denied` «Нет доступа» (403).
- `/404`, `/denied`, `/error` — по `design/404.html` (`/404?room=1` — «Этой комнаты уже нет»).

## Этап 3. Комната и лобби — готово
- `/create` по `design/create.html`: «Наугад» (по умолчанию, рейтинг ≥ 6.5), 4 подборки из БД, «Своя колода» с вкладками «По фильтрам» / «Выбрать фильмы» и «Чем добрать» (наугад / по фильтрам / не добирать), размер 10/15/20/25/30/40, время `T = clamp(N×6, 60, 180)`. «Играю с телефона» — неактивна с меткой «скоро». Счётчик «подходит N фильмов» считается в браузере по тем же правилам, что SQL (`MovieRepo.AddFilters` ↔ `create.js matches()`); колоду собирает сервер (`GameService.CreateRoomAsync`), выбранные вручную помечаются `room_movie.is_picked`. Меньше 5 фильмов — кнопка неактивна, сервер тоже отказывает. `?picks=1,2,3` (на будущее из каталога) — предвыбор фильмов.
- Код комнаты: 4 буквы без I/O (`RandomNumberGenerator`), уникальность — частичный индекс + повтор при конфликте; перед созданием комнаты старше 24 ч закрываются.
- `/room/{code}/host` по `design/host-lobby.html`: настоящий QR (QRCoder → PNG data URI) на `/j/{code}`, плитки кода, колода/кол-во/время, участники вживую, хомяк с комбо x1…x16, «Тапов в комнате», «Старт» (≥ 2 игроков). После старта — заглушка с обратным отсчётом (экран host-v2 — этап 4).
- `/join` (ввод кода) и `/j/{code}` по `design/join.html`: лимит 16 и экран «Комната заполнена 16/16», занятые зверьки гаснут вживую, ник уникален в комнате, цвет свободный; у зарегистрированного блок «🔒 … закреплён за тобой» + «Другой на эту игру». Если уже в комнате — сразу в лобби.
- `/room/{code}` по `design/lobby.html`: участники вживую («Ты» первым), хомяк — тапы копятся и уходят пачкой раз в 250 мс, чужие тапы вылетают хомяками, баннер пересадки (AvatarBumped). После `SwipingStarted` — заглушка «Свайпы скоро» с таймером.

### Как проверено (tests/e2e.py, headless Chrome, ноутбук 1440×900, телефоны 390×844)
1. Главная 200; ≥ 22 таблиц; 30+ фильмов, 4 подборки, 16 аватаров.
2. Регистрация → /me; хеш `AQAAAA…`; выход; неверный пароль и неизвестная почта — одинаковая ошибка; вход; /admin обычному — 403 «Нет доступа»; админ — 200.
3. Своя колода: 3 выбранных + добор = 20, `is_picked` = 3.
4. Комната «Наугад»: код по регулярке, 20 фильмов, T = 120 с; QR декодирован OpenCV → `…/j/{code}`.
5. Два телефона по ссылке из QR: зверёк первого погашен у второго; ник «маша» отклонён; аватарки появляются на проекторе и у первого телефона без перезагрузки.
6. Хомяк: 8 тапов телефона 2 → телефон 1 и проектор показывают 8, tap_stat = 8; автокликер 200 тапов → сервер принял 15.
7. Гость занял Лисёнка → зарегистрированный с Лисёнком заходит → гость пересажен, у него баннер «Теперь ты …».
8. Игрок вызывает StartGame — отказ; хост жмёт «Старт» → оба телефона получили SwipingStarted, статус Swiping.
9. Гость из комнаты регистрируется через `?m=after` → его вечер в /me.
10. 16 участников → 17-й видит «Комната заполнена 16/16».
11. Нет JS-ошибок на проекторе и телефонах. Скриншоты — `tests/shots/` (в .gitignore).

## Известные пробелы / решения
- Присутствие (online/offline) и лимит тапов — в памяти процесса (один сервер). `ParticipantLeft` только гасит аватар, участник из комнаты не удаляется (перезагрузка телефона не теряет место).
- Событие `AvatarTaken` отдельно не шлётся — занятость зверька передаёт `ParticipantJoined` (в нём `avatarId`).
- Случай «свой зверёк занят другим зарегистрированным» реализован (`ownBlocked` → обычный выбор), но e2e не покрыт. Одновременный вход двух людей защищён `SELECT … FOR UPDATE` комнаты + уникальными индексами; нагрузочно не проверялся.
- Хомяк на проекторе: комбо считается по частоте пачек (каждые 250 мс), а не отдельных тапов.
- Ссылки «Каталог» и «Больше фильмов… в каталоге» ведут на `/catalog` — пока 404 (этап 6).
- Шрифты грузятся с Google Fonts (без сети — системный шрифт). SignalR-клиент лежит локально: `wwwroot/lib/signalr.min.js` (8.0.7).
- В лобби не перенесён режим «организатор с телефона» (`share`/`hostbar`/QR-шторка) — заморожен по ТЗ §21.
- Ключи DataProtection сохраняются в `src/KinoMatch.Web/keys/` (в .gitignore) — чтобы cookie переживали перезапуск.

## Отступления от дизайна / ARCHITECTURE.md
- Таблицы в snake_case, `users` вместо `User`; ручной выбор колоды — флаг `room_movie.is_picked` (вариант, разрешённый в §5).
- Добавлены поля, которых не было в §12.2: `room.host_token, fill_mode, filters jsonb, started_at, ends_at, expires_at`, `movie.country, popularity, color, tmdb_id`, `collection.sort`, `collection_movie.sort`, `achievement.emoji`.
- Добавлен метод хаба `WatchRoom(code)` (подписка на группу + снимок состояния) — нужен всем экранам; `JoinRoom` получил 5-й параметр `own` («взять закреплённого зверька»).
- `/auth`: в блоке «Вечер с …» вместо постера победителя — аватар (итогов ещё нет); тег роли появится на этапе 5.
- Цвет при «Сменить» аватар в регистрации не меняется (только зверёк).

## Заметки для этапов 4–7
**Cookies:** `GuestToken` (GUID, у каждого посетителя, middleware `Who.UseGuestToken`); `km_auth` (вход); `km_host_{CODE}` = `room.host_token` (ставится при создании, проверка `Who.IsHost`).
Идентификация игрока: `RoomRepo.FindParticipantAsync(roomId, Who.GuestToken(ctx), Who.UserId(User))`.

**RoomHub** (`/hubs/room`, группы `room:{CODE}` и `host:{CODE}` — только экран организатора):
- клиент → сервер: `WatchRoom(code)` → `{ok,status,endsAt,isHost,me,participants[],tapsTotal,tapsMine}` (вызывать после каждого (пере)подключения — это делает `wwwroot/js/hub.js`), `JoinRoom(code,nick,avatarId,color,own)` → `{ok,error,kind: nick|avatar|full|started|room,participant}`, `TapHamster(count)`, `StartGame()` → `{ok,error,endsAt}`.
- сервер → клиенты: `ParticipantJoined(dto)`, `ParticipantLeft(id)`, `AvatarBumped({id,avatarId,avatar,by})`, `HamsterTapped({id,count,mine,total})`, `SwipingStarted(endsAt ISO UTC)`.
- dto участника: `{id,nick,avatarId,avatar(code),color(soda|corn|coral|sky|pink|paper),registered,online}`.
- В `Context.Items`: `code`, `roomId`, `pid` (участник этого соединения) — Swipe/PlaceBet/Vote могут брать игрока отсюда.

**Репозитории:** `MovieRepo` (GetCatalogLiteAsync, GetGenresAsync, GetCollectionsAsync, PickAsync(source,count,collectionId,filters,exclude), ExistingAsync); `RoomRepo` (GetAvatarsAsync, ExpireOldAsync, CreateAsync, GetByCodeAsync(+FOR UPDATE вариант), GetParticipantsAsync, FindParticipantAsync, InsertParticipantAsync, SetAvatarAsync, StartAsync, AddTapsAsync, GetTapsAsync, GetLastGuestNightAsync, GetUserNightsAsync); `UserRepo` (FindByEmailAsync, GetAsync, GetRolesAsync, CreateAsync). Хелперы `conn.Cmd(sql, tx).P("name", value)` в `Data/Db.cs`. Для `SwipeRepo` нет файла — создать на этапе 4.
**GameService:** константы (MaxPlayers=16, DeckSizes, Colors, SecondsPerCard=6, 60…180), `RoundSeconds(n)`, `NewCode/IsValidCode`, `CreateRoomAsync`, `JoinAsync`, `StartAsync`. Колода комнаты — `room_movie(room_id, movie_id, position, is_picked)`; `room.ends_at` — серверный таймер; итог по истечении — фоновая задача этапа 4/5.
**Фронт:** у каждой страницы `window.KM` (данные с сервера) + `wwwroot/js/<экран>.js`; CSS экрана — `wwwroot/css/<дизайн>.css` (перенос без изменений + блок «дополнения» в конце). Подключение signalr: `/lib/signalr.min.js` объявляет глобальные `t` и `e` — не объявлять верхнеуровневые `let/const t|e` в скриптах страниц. Заглушки, которые заменит этап 4: `.started .soon` в lobby, `.started .call` на проекторе (`host.js showStarted`).

## Файлы
```
KinoMatch.sln, .gitignore, README.md, PROGRESS.md
db/schema.sql, db/seed.sql
tests/e2e.py
src/KinoMatch.Web/
  KinoMatch.Web.csproj, Program.cs, appsettings.json, appsettings.Development.json, Properties/launchSettings.json
  Data/Db.cs, Data/DbInitializer.cs
  Data/Repositories/MovieRepo.cs, RoomRepo.cs, UserRepo.cs
  Domain/Models.cs
  Services/GameService.cs, Who.cs, Ru.cs
  Hubs/RoomHub.cs
  Pages/_ViewImports.cshtml, Shared/_Head.cshtml, Shared/_Oops.cshtml
  Pages/Index.cshtml, Auth.cshtml(.cs), Create.cshtml(.cs), Join.cshtml(.cs), Me.cshtml(.cs), Admin.cshtml,
        NotFound.cshtml, Denied.cshtml, Error.cshtml, Room/Host.cshtml(.cs), Room/Lobby.cshtml(.cs)
  wwwroot/css/tokens.css, index.css, auth.css, create.css, host-lobby.css, join.css, lobby.css, 404.css, stub.css
  wwwroot/js/hub.js, index.js, auth.js, create.js, host.js, join.js, lobby.js
  wwwroot/lib/signalr.min.js, wwwroot/demo/host-v2.html, swipe.html
  wwwroot/avatars/*.svg (16), wwwroot/img/* (картинки дизайна, logo-mark.svg), wwwroot/favicon.svg
  wwwroot/movies/1/poster.jpg, still1.jpg; 2/poster.jpg; 3/poster.jpg; 4/poster.jpg
```

## Этап 4. Свайпы и проектор — реализовано

- Телефон переключается из лобби на карточки в том же URL и соединении SignalR. Работают жесты, кнопки, пропуск, кадры, подробности, лимит суперлайков, серверный таймер и восстановление карточки при подключении.
- Выдача, запись решения и проверка лимита проходят под блокировкой комнаты. Пропущенные карточки возвращаются после новых, уникальный индекс защищает от дублирования решений.
- Проектор получает прогресс только организатора, запрашивает сводку не чаще раза в 550 мс и показывает скрытый топ, градусник, граф и два вида вкусов. Оси по доступным данным: популярность, год, длительность. При отсутствии оценок граф ждёт данные. Экраны сделаны на основе HTML и CSS утверждённых макетов.
- Изменены `RoomHub`, репозитории фильмов и свайпов, сервисы игры и статистики, `db/round.sql`, экраны `swipe` и `projector`, тест трёх телефонов в `tests/e2e.py`.
- Проверка в этой среде: JavaScript разобран JavaScriptCore, тестовый Python-файл компилируется. C# и Razor дополнительно проверены локальной сборкой с временными подстановками API зависимостей вне репозитория. `dotnet build` и `dotnet run` с настоящими пакетами блокируются отсутствием Npgsql и QRCoder в кэше и недоступностью NuGet (NU1101). Песочница запрещает PostgreSQL выделить shared memory и локальному серверу открыть порт. Сквозная проверка в браузере ожидает рабочую среду.

## Этап 5. Ставка, финал и итоги — реализовано

- По серверному таймеру раунд закрывается под блокировкой комнаты. Один полный мэтч сразу становится победителем, несколько полных мэтчей или лучшие фильмы по очкам попадают в финал. При отсутствии лайков показывается сценарий «Ничего не зашло».
- Ставка длится 10 секунд, голосование — до 15 секунд или до последнего голоса. Сервер хранит один выбор каждого игрока на фазу. При равенстве голосов он выбирает победителя один раз и сохраняет его до показа рулетки на проекторе и телефонах. После перезапуска ход вечера восстанавливается из БД.
- Итоги по макету: победитель, близнец и антипод, личная роль и ачивки, PNG-стикер, граф компании, темп и радар жанров. Угадавшие получают «В яблочко». «Сохранить результаты» ведёт на регистрацию с конкретным вечером, просмотр из кабинета привязан к ID вечера.
- Изменены `db/round.sql`, `FinalRepo`, `FinalService`, `NightRoles`, хаб и Razor-оболочки комнаты, `auth`, шаблоны `bet`, `vote`, `final`, `results`. В `tests/e2e.py` добавлен сценарий для трёх телефонов, завершающийся рулеткой.
- Проверка в этой среде: JavaScriptCore, синтаксис Python, локальная проверка компиляции C#/Razor с временными подстановками API. Обычная сборка и запуск заблокированы недоступными пакетами NuGet. Playwright отсутствует, установка из PyPI заблокирована. Сквозной браузерный сценарий не выполнен.

## Этап 6. Каталог, фильм, кабинет, админка и 404 — реализовано

- `/catalog`: поиск по названию, режиссёру и актёрам, сортировка, пять групп фильтров, постраничный показ, сохранение в «Хочу посмотреть», режим `?edit=1` и передача фильтров и выбранных ID в `/create`.
- `/movie/{id}`: карточка из БД, постер или цветная заглушка, кадры, рейтинги, актёры, рецензии, похожие фильмы, статистика игр и личная отметка с оценкой 1–10.
- `/me`: история комнат, сохранённые результаты, жанровый радар и списки «Хочу посмотреть», «Смотрел» и «Хотел, но так и не посмотрел». Суперлайки попадают в список, в том числе при регистрации после гостевой игры.
- `/admin`: список и фильтры, боковая форма создания и редактирования, подтверждение удаления. Удаление архивирует фильм, чтобы ссылки в состоявшихся играх продолжали работать. `/404` и отсутствующий фильм отвечают кодом 404.
- Изменены Razor-страницы `Catalog`, `Movie`, `Me`, `Admin`, `NotFound`, репозитории каталога и пользовательских списков, `db/catalog.sql`, CSS и JS по макетам. Добавлен браузерный сценарий CRUD и проверки списков.
- Проверка в этой среде: JavaScriptCore, синтаксис Python, локальная проверка компиляции C#/Razor с временными подстановками API. Обычная сборка и запуск заблокированы недоступностью NuGet, сквозной браузерный тест — отсутствием Playwright и ограничениями на запуск PostgreSQL и сервера.
