-- КиноМэтч · схема БД (PostgreSQL 16+)
-- Имена таблиц в snake_case без кавычек; таблица пользователей называется users (user — зарезервированное слово).
-- Применяется на чистой базе: psql -d kinomatch -f db/schema.sql

-- ============ Каталог ============
CREATE TABLE genre (
  id    smallserial PRIMARY KEY,
  name  varchar(40) NOT NULL UNIQUE
);

CREATE TABLE movie (
  id                serial PRIMARY KEY,
  title             varchar(200) NOT NULL,
  original_title    varchar(200),
  year              smallint NOT NULL CHECK (year BETWEEN 1888 AND 2100),
  duration_min      smallint CHECK (duration_min > 0),
  age_rating        smallint NOT NULL DEFAULT 0 CHECK (age_rating IN (0, 6, 12, 16, 18)),
  logline           varchar(300),
  synopsis          text,
  imdb_rating       numeric(3,1) CHECK (imdb_rating BETWEEN 0 AND 10),
  kp_rating         numeric(3,1) CHECK (kp_rating BETWEEN 0 AND 10),
  rt_rating         smallint CHECK (rt_rating BETWEEN 0 AND 100),
  metacritic_rating smallint CHECK (metacritic_rating BETWEEN 0 AND 100),
  country           varchar(80),
  popularity        numeric(8,2) NOT NULL DEFAULT 0,
  color             varchar(12) NOT NULL DEFAULT 'sky',   -- цвет заглушки, если нет картинок
  tmdb_id           int UNIQUE,
  created_at        timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX ix_movie_year ON movie (year);
CREATE INDEX ix_movie_title ON movie (lower(title));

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

CREATE TABLE movie_cast (
  movie_id   int NOT NULL REFERENCES movie(id) ON DELETE CASCADE,
  person_id  int NOT NULL REFERENCES person(id) ON DELETE CASCADE,
  role       varchar(10) NOT NULL CHECK (role IN ('actor', 'director')),
  sort       smallint NOT NULL DEFAULT 0,
  PRIMARY KEY (movie_id, person_id, role)
);

CREATE TABLE movie_genre (
  movie_id  int NOT NULL REFERENCES movie(id) ON DELETE CASCADE,
  genre_id  smallint NOT NULL REFERENCES genre(id) ON DELETE CASCADE,
  PRIMARY KEY (movie_id, genre_id)
);
CREATE INDEX ix_movie_genre_genre ON movie_genre (genre_id);

CREATE TABLE avatar (
  id        smallserial PRIMARY KEY,
  code      varchar(20) NOT NULL UNIQUE,     -- fox, cat… = имя файла
  name      varchar(30) NOT NULL,            -- «Лиса»
  svg_path  varchar(100) NOT NULL
);

CREATE TABLE collection (
  id     serial PRIMARY KEY,
  name   varchar(80) NOT NULL UNIQUE,
  color  varchar(12) NOT NULL DEFAULT 'sky',
  sort   smallint NOT NULL DEFAULT 0
);

CREATE TABLE collection_movie (
  collection_id  int NOT NULL REFERENCES collection(id) ON DELETE CASCADE,
  movie_id       int NOT NULL REFERENCES movie(id) ON DELETE CASCADE,
  sort           smallint NOT NULL DEFAULT 0,
  PRIMARY KEY (collection_id, movie_id)
);

-- ============ Пользователи ============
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

CREATE TABLE user_genre_interest (
  user_id   int NOT NULL REFERENCES users(id) ON DELETE CASCADE,
  genre_id  smallint NOT NULL REFERENCES genre(id) ON DELETE CASCADE,
  weight    real NOT NULL DEFAULT 0,
  PRIMARY KEY (user_id, genre_id)
);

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

-- ============ Игра ============
CREATE TABLE room (
  id                serial PRIMARY KEY,
  code              char(4) NOT NULL CHECK (code ~ '^[A-HJ-NP-Z]{4}$'),
  host_user_id      int REFERENCES users(id) ON DELETE SET NULL,
  host_token        uuid NOT NULL,
  status            varchar(10) NOT NULL DEFAULT 'Lobby' CHECK (status IN ('Lobby', 'Swiping', 'Voting', 'Finished')),
  mode              varchar(5) NOT NULL DEFAULT 'tv' CHECK (mode IN ('tv', 'phone')),
  deck_source       varchar(8) NOT NULL CHECK (deck_source IN ('random', 'preset', 'filters', 'picked')),
  collection_id     int REFERENCES collection(id) ON DELETE SET NULL,
  fill_mode         varchar(8) NOT NULL DEFAULT 'none' CHECK (fill_mode IN ('rand', 'filters', 'none')),
  filters           jsonb,
  match_rule        varchar(10) NOT NULL DEFAULT 'all',
  deck_size         smallint NOT NULL CHECK (deck_size BETWEEN 5 AND 40),
  seconds_per_card  smallint NOT NULL DEFAULT 6,
  seconds_total     smallint NOT NULL CHECK (seconds_total BETWEEN 60 AND 180),
  created_at        timestamptz NOT NULL DEFAULT now(),
  started_at        timestamptz,
  ends_at           timestamptz,
  expires_at        timestamptz NOT NULL DEFAULT now() + interval '24 hours'
);
-- код уникален среди активных комнат
CREATE UNIQUE INDEX ux_room_code_active ON room (code) WHERE status <> 'Finished';

CREATE TABLE participant (
  id            serial PRIMARY KEY,
  room_id       int NOT NULL REFERENCES room(id) ON DELETE CASCADE,
  user_id       int REFERENCES users(id) ON DELETE SET NULL,
  guest_token   uuid,
  nickname      varchar(16) NOT NULL,
  avatar_id     smallint NOT NULL REFERENCES avatar(id),
  avatar_color  varchar(12) NOT NULL,
  is_host       boolean NOT NULL DEFAULT false,
  joined_at     timestamptz NOT NULL DEFAULT now(),
  CHECK (guest_token IS NOT NULL OR user_id IS NOT NULL)
);
CREATE UNIQUE INDEX ux_participant_avatar ON participant (room_id, avatar_id);   -- зверёк в комнате один
CREATE UNIQUE INDEX ux_participant_nick ON participant (room_id, lower(nickname));
CREATE INDEX ix_participant_guest ON participant (guest_token);
CREATE INDEX ix_participant_user ON participant (user_id);

CREATE TABLE room_movie (
  room_id    int NOT NULL REFERENCES room(id) ON DELETE CASCADE,
  movie_id   int NOT NULL REFERENCES movie(id) ON DELETE CASCADE,
  position   smallint NOT NULL,
  is_picked  boolean NOT NULL DEFAULT false,      -- выбран вручную в «Своей колоде»
  PRIMARY KEY (room_id, movie_id),
  UNIQUE (room_id, position)
);

CREATE TABLE swipe (
  id                bigserial PRIMARY KEY,
  participant_id    int NOT NULL REFERENCES participant(id) ON DELETE CASCADE,
  movie_id          int NOT NULL REFERENCES movie(id) ON DELETE CASCADE,
  room_id           int NOT NULL REFERENCES room(id) ON DELETE CASCADE,
  decision          varchar(8) NOT NULL CHECK (decision IN ('Like', 'Dislike', 'Super', 'Skip')),
  swiped_at         timestamptz NOT NULL DEFAULT now(),
  decision_time_ms  int CHECK (decision_time_ms >= 0)
);
CREATE UNIQUE INDEX ux_swipe_once ON swipe (participant_id, movie_id);
CREATE INDEX ix_swipe_room_movie ON swipe (room_id, movie_id);

CREATE TABLE revote_ballot (
  id              serial PRIMARY KEY,
  room_id         int NOT NULL REFERENCES room(id) ON DELETE CASCADE,
  participant_id  int NOT NULL REFERENCES participant(id) ON DELETE CASCADE,
  movie_id        int NOT NULL REFERENCES movie(id) ON DELETE CASCADE,
  points          smallint NOT NULL DEFAULT 1,
  round           smallint NOT NULL DEFAULT 1,
  UNIQUE (participant_id, round)
);

CREATE TABLE match_result (
  room_id     int PRIMARY KEY REFERENCES room(id) ON DELETE CASCADE,
  movie_id    int REFERENCES movie(id) ON DELETE SET NULL,
  matched_at  timestamptz NOT NULL DEFAULT now(),
  type        varchar(10) NOT NULL CHECK (type IN ('full', 'majority', 'revote', 'roulette', 'none'))
);

CREATE TABLE tap_stat (
  room_id         int NOT NULL REFERENCES room(id) ON DELETE CASCADE,
  participant_id  int NOT NULL REFERENCES participant(id) ON DELETE CASCADE,
  taps            int NOT NULL DEFAULT 0 CHECK (taps >= 0),
  PRIMARY KEY (room_id, participant_id)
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

CREATE TABLE final_bet (
  room_id         int NOT NULL REFERENCES room(id) ON DELETE CASCADE,
  participant_id  int NOT NULL REFERENCES participant(id) ON DELETE CASCADE,
  movie_id        int NOT NULL REFERENCES movie(id) ON DELETE CASCADE,
  placed_at       timestamptz NOT NULL DEFAULT now(),
  PRIMARY KEY (room_id, participant_id)
);

-- ============ Сервис ============
CREATE TABLE import_log (
  id             serial PRIMARY KEY,
  source         varchar(40) NOT NULL,
  started_at     timestamptz NOT NULL DEFAULT now(),
  finished_at    timestamptz,
  movies_added   int NOT NULL DEFAULT 0,
  errors         text
);
