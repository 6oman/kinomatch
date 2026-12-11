-- КиноМэтч · миграция 11.12.2026 (выполняется при каждом старте, повторный запуск ничего не ломает)
-- 1) составной внешний ключ вместо «двойной связи»; 2) свои колоды; 3) умный поиск; 4) статистика для «Топ КиноМэтча».

-- ============ 1. Составной внешний ключ ============
-- Раньше swipe/final_bet/revote_ballot/tap_stat ссылались на participant(id) и отдельно на room(id):
-- база не проверяла, что участник сидит именно в этой комнате. Теперь пара (participant_id, room_id)
-- должна существовать в participant — участник из чужой комнаты не пройдёт.
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ux_participant_id_room') THEN
        ALTER TABLE participant ADD CONSTRAINT ux_participant_id_room UNIQUE (id, room_id);
    END IF;
END $$;

DO $$
DECLARE
    t text;
    fk record;
    bad bigint;
BEGIN
    FOREACH t IN ARRAY ARRAY['swipe', 'final_bet', 'revote_ballot', 'tap_stat'] LOOP
        -- старые простые ключи participant_id → participant(id) и room_id → room(id) становятся дублями составного:
        -- комната теперь достаётся только через участника (swipe → participant → room), второй дороги нет
        FOR fk IN
            SELECT c.conname FROM pg_constraint c
            WHERE c.conrelid = t::regclass AND c.contype = 'f' AND c.confrelid IN ('participant'::regclass, 'room'::regclass)
              AND array_length(c.conkey, 1) = 1
        LOOP
            EXECUTE format('ALTER TABLE %I DROP CONSTRAINT %I', t, fk.conname);
        END LOOP;

        IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'fk_' || t || '_participant_room') THEN
            EXECUTE format('ALTER TABLE %I ADD CONSTRAINT %I FOREIGN KEY (participant_id, room_id) '
                           'REFERENCES participant (id, room_id) ON DELETE CASCADE NOT VALID',
                           t, 'fk_' || t || '_participant_room');
            -- старые строки проверяем отдельно: если нашлась несостыковка, ключ всё равно действует для новых строк
            EXECUTE format('SELECT count(*) FROM %I x WHERE NOT EXISTS '
                           '(SELECT 1 FROM participant p WHERE p.id = x.participant_id AND p.room_id = x.room_id)', t) INTO bad;
            IF bad = 0 THEN
                EXECUTE format('ALTER TABLE %I VALIDATE CONSTRAINT %I', t, 'fk_' || t || '_participant_room');
            ELSE
                RAISE WARNING '%: % строк с участником из другой комнаты, ключ оставлен NOT VALID', t, bad;
            END IF;
        END IF;
    END LOOP;
END $$;

-- ============ 2. Свои колоды ============
-- owner_user_id IS NULL — подборка сайта (собирает админ), иначе колода пользователя.
ALTER TABLE collection ADD COLUMN IF NOT EXISTS owner_user_id int REFERENCES users(id) ON DELETE CASCADE;
ALTER TABLE collection ADD COLUMN IF NOT EXISTS is_public boolean NOT NULL DEFAULT false;
ALTER TABLE collection ADD COLUMN IF NOT EXISTS created_at timestamptz NOT NULL DEFAULT now();
-- название уникально у одного владельца (у двух пользователей может быть по «Моему вечеру»)
ALTER TABLE collection DROP CONSTRAINT IF EXISTS collection_name_key;
CREATE UNIQUE INDEX IF NOT EXISTS ux_collection_owner_name ON collection (owner_user_id, name) NULLS NOT DISTINCT;
CREATE INDEX IF NOT EXISTS ix_collection_public ON collection (created_at DESC) WHERE is_public;

-- ============ 3. Умный поиск ============
-- Полнотекстовый документ фильма: название и оригинал важнее всего (A), логлайн (B), синопсис (C).
-- Колонка вычисляется самой базой (GENERATED) и индексируется GIN.
ALTER TABLE movie ADD COLUMN IF NOT EXISTS search_doc tsvector GENERATED ALWAYS AS (
    setweight(to_tsvector('russian', coalesce(title, '')), 'A') ||
    setweight(to_tsvector('simple', coalesce(original_title, '')), 'A') ||
    setweight(to_tsvector('russian', coalesce(logline, '')), 'B') ||
    setweight(to_tsvector('russian', coalesce(synopsis, '')), 'C')) STORED;
CREATE INDEX IF NOT EXISTS ix_movie_search ON movie USING gin (search_doc);

-- Поиск с опечатками: триграммы. Если у пользователя БД нет прав на расширение, сайт работает без опечаток.
DO $$
BEGIN
    CREATE EXTENSION IF NOT EXISTS pg_trgm;
EXCEPTION WHEN insufficient_privilege THEN
    RAISE WARNING 'pg_trgm не установлен: нет прав. Поиск с опечатками выключен.';
END $$;
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_extension WHERE extname = 'pg_trgm') THEN
        -- выражения те же, что в SearchRepo: нижний регистр и ё → е
        CREATE INDEX IF NOT EXISTS ix_movie_title_trgm ON movie USING gin (translate(lower(title), 'ё', 'е') gin_trgm_ops);
        CREATE INDEX IF NOT EXISTS ix_movie_otitle_trgm ON movie USING gin (translate(lower(coalesce(original_title, '')), 'ё', 'е') gin_trgm_ops);
        CREATE INDEX IF NOT EXISTS ix_person_name_trgm ON person USING gin (translate(lower(name), 'ё', 'е') gin_trgm_ops);
    END IF;
END $$;

-- ============ 4. Статистика фильмов для «Топ КиноМэтча» ============
-- Одна строка на фильм: сколько раз оценивали, лайки, суперлайки, сколько завершённых игр с ним и побед.
CREATE OR REPLACE VIEW v_movie_stats AS
SELECT m.id AS movie_id,
       count(s.id) FILTER (WHERE s.decision <> 'Skip')::int           AS rated,
       count(s.id) FILTER (WHERE s.decision IN ('Like', 'Super'))::int AS likes,
       count(s.id) FILTER (WHERE s.decision = 'Super')::int            AS supers,
       (SELECT count(*) FROM room_movie rm JOIN room r ON r.id = rm.room_id
        WHERE rm.movie_id = m.id AND r.status = 'Finished')::int        AS games,
       (SELECT count(*) FROM match_result mr WHERE mr.movie_id = m.id)::int AS wins
FROM movie m
LEFT JOIN swipe s ON s.movie_id = m.id
WHERE NOT m.hidden AND m.deleted_at IS NULL
GROUP BY m.id;
