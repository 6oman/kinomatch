-- КиноМэтч · схема БД (PostgreSQL 16+) — актуальная на 11.12.2026: 28 таблиц и 1 представление.
-- Применяется на пустой базе: psql -d kinomatch -f db/schema.sql (так делает DbInitializer при первом запуске).
-- Рабочая база обновляется миграциями round.sql → catalog.sql → v2.sql → v3.sql; на этой схеме они ничего не меняют.
-- Имена таблиц в snake_case без кавычек; пользователи — users (user — зарезервированное слово).
--
-- Группы: Каталог (10, из них 2 — колоды) · Пользователи (5) · Игра (11) · Сервис (2)
-- Главный приём против «двойных связей» — составные внешние ключи: строка игры ссылается на пару
-- (participant_id, room_id) и (room_id, movie_id), поэтому база сама не даст смешать участника, комнату и фильм
-- из разных игр. Самоссылок (рекурсий) в схеме нет.

CREATE EXTENSION IF NOT EXISTS pg_trgm;   -- триграммы для поиска с опечатками

-- ============ Каталог (11) ============
CREATE TABLE genre (
  id    smallserial PRIMARY KEY,
  name  varchar(40) NOT NULL UNIQUE
);

CREATE TABLE movie (
  id                 serial PRIMARY KEY,
  title              varchar(200) NOT NULL,
  original_title     varchar(200),
  year               smallint NOT NULL CHECK (year BETWEEN 1888 AND 2100),
  duration_min       smallint CHECK (duration_min > 0),
  age_rating         smallint NOT NULL DEFAULT 0 CHECK (age_rating IN (0, 6, 12, 16, 18)),
  logline            varchar(300),
  synopsis           text,
  imdb_rating        numeric(3,1) CHECK (imdb_rating BETWEEN 0 AND 10),
  kp_rating          numeric(3,1) CHECK (kp_rating BETWEEN 0 AND 10),
  tmdb_rating        numeric(3,1) CHECK (tmdb_rating BETWEEN 0 AND 10),
  rt_rating          smallint CHECK (rt_rating BETWEEN 0 AND 100),
  metacritic_rating  smallint CHECK (metacritic_rating BETWEEN 0 AND 100),
  country            varchar(80),
  original_language  varchar(8),
  vote_count         int,
  popularity         numeric(8,2) NOT NULL DEFAULT 0,
  color              varchar(12) NOT NULL DEFAULT 'sky',   -- цвет заглушки, если нет картинок
  tmdb_id            int UNIQUE,
  imdb_id            varchar(24),
  hidden             boolean NOT NULL DEFAULT false,       -- скрыт админом из колод и каталога
  deleted_at         timestamptz,                          -- мягкое удаление: история игр сохраняется
  created_at         timestamptz NOT NULL DEFAULT now(),
  -- документ для полнотекстового поиска: название и оригинал (A) важнее логлайна (B) и синопсиса (C)
  search_doc         tsvector GENERATED ALWAYS AS (
      setweight(to_tsvector('russian', coalesce(title, '')), 'A') ||
      setweight(to_tsvector('simple', coalesce(original_title, '')), 'A') ||
      setweight(to_tsvector('russian', coalesce(logline, '')), 'B') ||
      setweight(to_tsvector('russian', coalesce(synopsis, '')), 'C')) STORED
);
CREATE INDEX ix_movie_year ON movie (year);
CREATE INDEX ix_movie_title ON movie (lower(title));
CREATE INDEX ix_movie_search ON movie USING gin (search_doc);
CREATE INDEX ix_movie_title_trgm ON movie USING gin (translate(lower(title), 'ё', 'е') gin_trgm_ops);
CREATE INDEX ix_movie_otitle_trgm ON movie USING gin (translate(lower(coalesce(original_title, '')), 'ё', 'е') gin_trgm_ops);

CREATE TABLE movie_image (
  id        serial PRIMARY KEY,
  movie_id  int NOT NULL REFERENCES movie(id) ON DELETE CASCADE,
  path      varchar(300) NOT NULL,
  kind      varchar(10) NOT NULL CHECK (kind IN ('poster', 'still')),
  sort      smallint NOT NULL DEFAULT 0
);
CREATE INDEX ix_movie_image_movie ON movie_image (movie_id, kind, sort);

CREATE TABLE movie_review (
  id        serial PRIMARY KEY,
  movie_id  int NOT NULL REFERENCES movie(id) ON DELETE CASCADE,
  source    varchar(80) NOT NULL,
  excerpt   text NOT NULL,
  url       varchar(400)
);
CREATE INDEX ix_movie_review_movie ON movie_review (movie_id);

CREATE TABLE person (
  id    serial PRIMARY KEY,
  name  varchar(120) NOT NULL
);
CREATE INDEX ix_person_name ON person (name);
CREATE INDEX ix_person_name_trgm ON person USING gin (translate(lower(name), 'ё', 'е') gin_trgm_ops);

CREATE TABLE movie_cast (
  movie_id        int NOT NULL REFERENCES movie(id) ON DELETE CASCADE,
  person_id       int NOT NULL REFERENCES person(id) ON DELETE CASCADE,
  role            varchar(10) NOT NULL CHECK (role IN ('actor', 'director')),
  sort            smallint NOT NULL DEFAULT 0,
  character_name  varchar(120),
  PRIMARY KEY (movie_id, person_id, role)
);

CREATE TABLE movie_genre (
  movie_id  int NOT NULL REFERENCES movie(id) ON DELETE CASCADE,
  genre_id  smallint NOT NULL REFERENCES genre(id) ON DELETE CASCADE,
  PRIMARY KEY (movie_id, genre_id)
);
CREATE INDEX ix_movie_genre_genre ON movie_genre (genre_id);

CREATE TABLE avatar (
  id    smallserial PRIMARY KEY,
  code  varchar(20) NOT NULL UNIQUE,     -- fox, cat… = имя файла /avatars/{code}.svg
  name  varchar(30) NOT NULL             -- «Лиса»
);

-- ============ Пользователи (5) ============
CREATE TABLE users (
  id             serial PRIMARY KEY,
  email          varchar(200) NOT NULL,
  password_hash  varchar(200) NOT NULL,
  nickname       varchar(16) NOT NULL,
  avatar_id      smallint REFERENCES avatar(id),
  avatar_color   varchar(12) NOT NULL DEFAULT 'soda',
  created_at     timestamptz NOT NULL DEFAULT now()
);
CREATE UNIQUE INDEX ux_users_email ON users (lower(email));

CREATE TABLE role (
  id    smallserial PRIMARY KEY,
  name  varchar(20) NOT NULL UNIQUE
);

CREATE TABLE user_role (
  user_id  int NOT NULL REFERENCES users(id) ON DELETE CASCADE,
  role_id  smallint NOT NULL REFERENCES role(id) ON DELETE CASCADE,
  PRIMARY KEY (user_id, role_id)
);

-- полки: «Хочу посмотреть» и «Смотрел» (создаются при регистрации)
CREATE TABLE user_list (
  id          serial PRIMARY KEY,
  user_id     int NOT NULL REFERENCES users(id) ON DELETE CASCADE,
  name        varchar(60) NOT NULL,
  is_system   boolean NOT NULL DEFAULT false,
  created_at  timestamptz NOT NULL DEFAULT now(),
  UNIQUE (user_id, name)
);

CREATE TABLE user_list_item (
  list_id      int NOT NULL REFERENCES user_list(id) ON DELETE CASCADE,
  movie_id     int NOT NULL REFERENCES movie(id) ON DELETE CASCADE,
  added_at     timestamptz NOT NULL DEFAULT now(),
  watched      boolean NOT NULL DEFAULT false,
  score_1to10  smallint CHECK (score_1to10 BETWEEN 1 AND 10),
  PRIMARY KEY (list_id, movie_id)
);

-- Каталог, продолжение — колоды: подборки сайта (owner_user_id IS NULL) и колоды пользователей.
-- Объявлены после users, потому что ссылаются на неё.
CREATE TABLE collection (
  id             serial PRIMARY KEY,
  name           varchar(80) NOT NULL,
  color          varchar(12) NOT NULL DEFAULT 'sky',
  sort           smallint NOT NULL DEFAULT 0,
  owner_user_id  int REFERENCES users(id) ON DELETE CASCADE,
  is_public      boolean NOT NULL DEFAULT false,
  created_at     timestamptz NOT NULL DEFAULT now()
);
-- название уникально у одного владельца; NULLS NOT DISTINCT — и среди подборок сайта тоже
CREATE UNIQUE INDEX ux_collection_owner_name ON collection (owner_user_id, name) NULLS NOT DISTINCT;
CREATE INDEX ix_collection_public ON collection (created_at DESC) WHERE is_public;

CREATE TABLE collection_movie (
  collection_id  int NOT NULL REFERENCES collection(id) ON DELETE CASCADE,
  movie_id       int NOT NULL REFERENCES movie(id) ON DELETE CASCADE,
  sort           smallint NOT NULL DEFAULT 0,
  PRIMARY KEY (collection_id, movie_id)
);

-- ============ Игра (10) ============
CREATE TABLE room (
  id             serial PRIMARY KEY,
  code           char(4) NOT NULL CHECK (code ~ '^[A-HJ-NP-Z]{4}$'),
  host_user_id   int REFERENCES users(id) ON DELETE SET NULL,
  host_token     uuid NOT NULL,                       -- cookie организатора: им подтверждаются «Старт» и смена фаз
  status         varchar(10) NOT NULL DEFAULT 'Lobby',
  deck_source    varchar(8) NOT NULL CHECK (deck_source IN ('random', 'preset', 'filters', 'picked')),
  collection_id  int REFERENCES collection(id) ON DELETE SET NULL,
  filters        jsonb,                               -- снимок фильтров для «Сыграть ещё раз»
  deck_size      smallint NOT NULL CHECK (deck_size BETWEEN 5 AND 40),
  seconds_total  smallint NOT NULL CHECK (seconds_total BETWEEN 60 AND 180),
  created_at     timestamptz NOT NULL DEFAULT now(),
  started_at     timestamptz,
  ends_at        timestamptz,
  expires_at     timestamptz NOT NULL DEFAULT now() + interval '24 hours',
  CONSTRAINT ck_room_phase CHECK (status IN ('Lobby', 'Swiping', 'Betting', 'Voting', 'Finished'))
);
-- код уникален среди активных комнат
CREATE UNIQUE INDEX ux_room_code_active ON room (code) WHERE status <> 'Finished';
-- таймер раунда ищет комнаты с истёкшим временем — только среди идущих игр
CREATE INDEX ix_room_due ON room (ends_at) WHERE status IN ('Swiping', 'Betting', 'Voting');

CREATE TABLE participant (
  id                serial PRIMARY KEY,
  room_id           int NOT NULL REFERENCES room(id) ON DELETE CASCADE,
  user_id           int REFERENCES users(id) ON DELETE SET NULL,
  guest_token       uuid,
  nickname          varchar(16) NOT NULL,
  avatar_id         smallint NOT NULL REFERENCES avatar(id),
  avatar_color      varchar(12) NOT NULL,
  joined_at         timestamptz NOT NULL DEFAULT now(),
  current_movie_id  int REFERENCES movie(id) ON DELETE SET NULL,   -- какую карточку игрок видит сейчас
  frames_seen       int NOT NULL DEFAULT 0,                         -- для роли «Раскадровщик»
  night_role        varchar(20),                                    -- роль в итогах, коды из NightRoles.cs
  CHECK (guest_token IS NOT NULL OR user_id IS NOT NULL),
  CONSTRAINT ck_participant_night_role CHECK (night_role IN
      ('prophet', 'storyboard', 'hamster', 'tourist', 'picky', 'voice', 'rebel', 'soul', 'dark', 'flash', 'observer')),
  -- id и так уникален; пара нужна как цель составных внешних ключей ниже
  CONSTRAINT ux_participant_id_room UNIQUE (id, room_id)
);
CREATE UNIQUE INDEX ux_participant_avatar ON participant (room_id, avatar_id);   -- зверёк в комнате один
CREATE UNIQUE INDEX ux_participant_nick ON participant (room_id, lower(nickname));
CREATE INDEX ix_participant_guest ON participant (guest_token);
CREATE INDEX ix_participant_user ON participant (user_id);

-- колода комнаты
CREATE TABLE room_movie (
  room_id   int NOT NULL REFERENCES room(id) ON DELETE CASCADE,
  movie_id  int NOT NULL REFERENCES movie(id) ON DELETE CASCADE,
  position  smallint NOT NULL,
  PRIMARY KEY (room_id, movie_id),
  UNIQUE (room_id, position)
);

CREATE TABLE swipe (
  id                bigserial PRIMARY KEY,
  participant_id    int NOT NULL,
  room_id           int NOT NULL,
  movie_id          int NOT NULL,
  decision          varchar(8) NOT NULL,   -- Seen — «Уже смотрел»: не мнение о фильме, карточка не вернётся
  swiped_at         timestamptz NOT NULL DEFAULT now(),
  decision_time_ms  int CHECK (decision_time_ms >= 0),
  CONSTRAINT ck_swipe_decision CHECK (decision IN ('Like', 'Dislike', 'Super', 'Skip', 'Seen')),
  -- участник этой комнаты и фильм из колоды этой комнаты
  CONSTRAINT fk_swipe_participant_room FOREIGN KEY (participant_id, room_id) REFERENCES participant (id, room_id) ON DELETE CASCADE,
  CONSTRAINT fk_swipe_room_movie FOREIGN KEY (room_id, movie_id) REFERENCES room_movie (room_id, movie_id) ON DELETE CASCADE
);
CREATE UNIQUE INDEX ux_swipe_once ON swipe (participant_id, movie_id);   -- одна оценка фильма от игрока
CREATE INDEX ix_swipe_room_movie ON swipe (room_id, movie_id);

-- до трёх финалистов, если мэтча не было
CREATE TABLE room_finalist (
  room_id   int NOT NULL,
  movie_id  int NOT NULL,
  position  smallint NOT NULL,
  PRIMARY KEY (room_id, movie_id),
  UNIQUE (room_id, position),
  CONSTRAINT fk_room_finalist_room_movie FOREIGN KEY (room_id, movie_id) REFERENCES room_movie (room_id, movie_id) ON DELETE CASCADE
);

-- ставка «кто победит» на финалиста
CREATE TABLE final_bet (
  room_id         int NOT NULL,
  participant_id  int NOT NULL,
  movie_id        int NOT NULL,
  placed_at       timestamptz NOT NULL DEFAULT now(),
  PRIMARY KEY (room_id, participant_id),
  CONSTRAINT fk_final_bet_participant_room FOREIGN KEY (participant_id, room_id) REFERENCES participant (id, room_id) ON DELETE CASCADE,
  CONSTRAINT fk_final_bet_finalist FOREIGN KEY (room_id, movie_id) REFERENCES room_finalist (room_id, movie_id) ON DELETE CASCADE
);

-- голос в финальном голосовании: один на участника
CREATE TABLE revote_ballot (
  id              serial PRIMARY KEY,
  room_id         int NOT NULL,
  participant_id  int NOT NULL,
  movie_id        int NOT NULL,
  CONSTRAINT ux_revote_ballot_participant UNIQUE (participant_id),
  CONSTRAINT fk_revote_ballot_participant_room FOREIGN KEY (participant_id, room_id) REFERENCES participant (id, room_id) ON DELETE CASCADE,
  CONSTRAINT fk_revote_ballot_finalist FOREIGN KEY (room_id, movie_id) REFERENCES room_finalist (room_id, movie_id) ON DELETE CASCADE
);

-- итог вечера (1:1 с комнатой)
CREATE TABLE match_result (
  room_id     int PRIMARY KEY REFERENCES room(id) ON DELETE CASCADE,
  movie_id    int REFERENCES movie(id) ON DELETE SET NULL,
  matched_at  timestamptz NOT NULL DEFAULT now(),
  type        varchar(10) NOT NULL,
  CONSTRAINT ck_match_result_type CHECK (type IN ('full', 'majority', 'revote', 'roulette', 'none'))
);

-- тапы Хрумки в лобби (агрегат)
CREATE TABLE tap_stat (
  room_id         int NOT NULL,
  participant_id  int NOT NULL,
  taps            int NOT NULL DEFAULT 0 CHECK (taps >= 0),
  PRIMARY KEY (room_id, participant_id),
  CONSTRAINT fk_tap_stat_participant_room FOREIGN KEY (participant_id, room_id) REFERENCES participant (id, room_id) ON DELETE CASCADE
);

CREATE TABLE achievement (
  id     smallserial PRIMARY KEY,
  code   varchar(30) NOT NULL UNIQUE,
  title  varchar(60) NOT NULL,
  emoji  varchar(8)
);

CREATE TABLE participant_achievement (
  participant_id  int NOT NULL REFERENCES participant(id) ON DELETE CASCADE,
  achievement_id  smallint NOT NULL REFERENCES achievement(id) ON DELETE CASCADE,
  at              timestamptz NOT NULL DEFAULT now(),
  PRIMARY KEY (participant_id, achievement_id)
);

-- ============ Сервис (2) ============
CREATE TABLE import_log (
  id            serial PRIMARY KEY,
  source        varchar(40) NOT NULL,
  started_at    timestamptz NOT NULL DEFAULT now(),
  finished_at   timestamptz,
  movies_added  int NOT NULL DEFAULT 0,
  errors        text
);

-- ключ–значение: хеш последнего импортированного movies.json
CREATE TABLE app_state (
  key    varchar(40) PRIMARY KEY,
  value  text NOT NULL
);

-- ============ Представление ============
-- Статистика фильма по всем играм для «Топ КиноМэтча»
CREATE VIEW v_movie_stats AS
SELECT m.id AS movie_id,
       count(s.id) FILTER (WHERE s.decision NOT IN ('Skip', 'Seen'))::int AS rated,
       count(s.id) FILTER (WHERE s.decision IN ('Like', 'Super'))::int AS likes,
       count(s.id) FILTER (WHERE s.decision = 'Super')::int            AS supers,
       (SELECT count(*) FROM room_movie rm JOIN room r ON r.id = rm.room_id
        WHERE rm.movie_id = m.id AND r.status = 'Finished')::int        AS games,
       (SELECT count(*) FROM match_result mr WHERE mr.movie_id = m.id)::int AS wins
FROM movie m
LEFT JOIN swipe s ON s.movie_id = m.id
WHERE NOT m.hidden AND m.deleted_at IS NULL
GROUP BY m.id;
