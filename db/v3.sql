-- КиноМэтч · ревизия БД 11.12.2026 (выполняется при каждом старте, повторный запуск ничего не ломает)
-- 1) убираем то, что код не читает; 2) составные ключи по фильмам; 3) индексы; 4) проверки значений.

-- ============ 1. Мёртвые колонки и таблица ============
-- match_rule, seconds_per_card — остались от первого ТЗ; mode — режим «играю с телефона» заморожен, всегда 'tv';
-- fill_mode, is_picked, is_host, svg_path — только записывались, ни один запрос их не читал.
ALTER TABLE room DROP COLUMN IF EXISTS match_rule, DROP COLUMN IF EXISTS seconds_per_card,
                 DROP COLUMN IF EXISTS mode, DROP COLUMN IF EXISTS fill_mode;
ALTER TABLE participant DROP COLUMN IF EXISTS is_host;
ALTER TABLE room_movie DROP COLUMN IF EXISTS is_picked;
ALTER TABLE avatar DROP COLUMN IF EXISTS svg_path;
-- Интересы считаются по свайпам на лету (CatalogStatsRepo.TasteAsync), отдельная таблица так и не понадобилась.
DROP TABLE IF EXISTS user_genre_interest;

-- revote_ballot: раунд голосования всегда один, поэтому «один голос на участника» вместо (participant_id, round)
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ux_revote_ballot_participant') THEN
        ALTER TABLE revote_ballot ADD CONSTRAINT ux_revote_ballot_participant UNIQUE (participant_id);
    END IF;
END $$;
ALTER TABLE revote_ballot DROP COLUMN IF EXISTS points, DROP COLUMN IF EXISTS round;

-- ============ 2. Составные ключи по фильмам ============
-- Тот же приём, что с участником: фильм проверяется вместе с комнатой.
--   swipe (room_id, movie_id)         → room_movie   — свайп только по фильму из колоды этой комнаты
--   room_finalist (room_id, movie_id) → room_movie   — финалист только из колоды
--   final_bet / revote_ballot (room_id, movie_id) → room_finalist — ставка и голос только за финалиста
-- Простые ключи movie_id → movie(id) и room_id → room(id) в этих таблицах становятся лишними: до фильма и комнаты
-- база доходит через колоду. Удаление фильма или комнаты по-прежнему каскадом удаляет зависимые строки.
DO $$
DECLARE
    link record;
    fk record;
    bad bigint;
BEGIN
    FOR link IN SELECT * FROM (VALUES
        ('swipe', 'room_movie', 'fk_swipe_room_movie'),
        ('room_finalist', 'room_movie', 'fk_room_finalist_room_movie'),
        ('final_bet', 'room_finalist', 'fk_final_bet_finalist'),
        ('revote_ballot', 'room_finalist', 'fk_revote_ballot_finalist')) AS v(child, parent, conname)
    LOOP
        FOR fk IN
            SELECT c.conname FROM pg_constraint c
            WHERE c.conrelid = link.child::regclass AND c.contype = 'f'
              AND c.confrelid IN ('movie'::regclass, 'room'::regclass) AND array_length(c.conkey, 1) = 1
        LOOP
            EXECUTE format('ALTER TABLE %I DROP CONSTRAINT %I', link.child, fk.conname);
        END LOOP;

        IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = link.conname) THEN
            EXECUTE format('ALTER TABLE %I ADD CONSTRAINT %I FOREIGN KEY (room_id, movie_id) '
                           'REFERENCES %I (room_id, movie_id) ON DELETE CASCADE NOT VALID',
                           link.child, link.conname, link.parent);
            EXECUTE format('SELECT count(*) FROM %I x WHERE NOT EXISTS '
                           '(SELECT 1 FROM %I p WHERE p.room_id = x.room_id AND p.movie_id = x.movie_id)',
                           link.child, link.parent) INTO bad;
            IF bad = 0 THEN
                EXECUTE format('ALTER TABLE %I VALIDATE CONSTRAINT %I', link.child, link.conname);
            ELSE
                RAISE WARNING '%: % старых строк не сходятся с %, ключ оставлен NOT VALID', link.child, bad, link.parent;
            END IF;
        END IF;
    END LOOP;
END $$;

-- ============ 3. Индексы ============
-- Таймер раунда (RoundClock) каждые 0,45 с ищет комнаты, у которых вышло время. Частичный индекс — только идущие игры.
CREATE INDEX IF NOT EXISTS ix_room_due ON room (ends_at) WHERE status IN ('Swiping', 'Betting', 'Voting');
-- Импорт ищет людей по имени
CREATE INDEX IF NOT EXISTS ix_person_name ON person (name);

-- ============ 4. Проверки значений ============
DO $$
BEGIN
    -- роль вечера — один из кодов NightRoles.cs
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_participant_night_role') THEN
        ALTER TABLE participant ADD CONSTRAINT ck_participant_night_role CHECK (night_role IN
            ('prophet', 'storyboard', 'hamster', 'tourist', 'picky', 'voice', 'rebel', 'soul', 'dark', 'flash', 'observer')) NOT VALID;
        IF NOT EXISTS (SELECT 1 FROM participant WHERE night_role NOT IN
            ('prophet', 'storyboard', 'hamster', 'tourist', 'picky', 'voice', 'rebel', 'soul', 'dark', 'flash', 'observer')) THEN
            ALTER TABLE participant VALIDATE CONSTRAINT ck_participant_night_role;
        END IF;
    END IF;
    -- тип итога: full — лайкнули все, majority — единственный лайкнутый фильм, revote — голосование, roulette — рулетка
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_match_result_type') THEN
        ALTER TABLE match_result DROP CONSTRAINT IF EXISTS match_result_type_check;
        ALTER TABLE match_result ADD CONSTRAINT ck_match_result_type CHECK (type IN ('full', 'majority', 'revote', 'roulette', 'none'));
    END IF;
END $$;

-- ============ 5. «Уже смотрел» ============
-- Новое решение по карточке: Seen — игрок видел фильм. Не мнение (не идёт в совместимость и топ), карточка не возвращается.
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_swipe_decision') THEN
        ALTER TABLE swipe DROP CONSTRAINT IF EXISTS swipe_decision_check;
        ALTER TABLE swipe ADD CONSTRAINT ck_swipe_decision CHECK (decision IN ('Like', 'Dislike', 'Super', 'Skip', 'Seen'));
    END IF;
END $$;
-- статистика топа: «Уже смотрел» не считается оценкой (v2.sql создаёт старую версию, здесь она заменяется)
CREATE OR REPLACE VIEW v_movie_stats AS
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

-- Жанры из TMDB приходили с маленькой буквы («фантастика») и задваивали жанры из seed.sql («Фантастика»).
-- Переносим фильмы на жанр с заглавной, удаляем копию, остальным ставим заглавную. Повторный запуск ничего не меняет.
-- translate, а не upper(): upper зависит от локали базы и в локали C кириллицу не меняет.
CREATE OR REPLACE FUNCTION pg_temp.cap(s text) RETURNS text LANGUAGE sql IMMUTABLE AS $$
  SELECT translate(left(s, 1), 'абвгдеёжзийклмнопрстуфхцчшщъыьэюя', 'АБВГДЕЁЖЗИЙКЛМНОПРСТУФХЦЧШЩЪЫЬЭЮЯ') || substr(s, 2)
$$;
INSERT INTO movie_genre (movie_id, genre_id)
SELECT mg.movie_id, big.id
FROM movie_genre mg
JOIN genre small ON small.id = mg.genre_id
JOIN genre big ON big.name = pg_temp.cap(small.name) AND big.id <> small.id
ON CONFLICT DO NOTHING;
DELETE FROM genre small USING genre big
WHERE big.name = pg_temp.cap(small.name) AND big.id <> small.id;
UPDATE genre SET name = pg_temp.cap(name) WHERE name <> pg_temp.cap(name);
