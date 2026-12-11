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
    -- тип итога: 'majority' (правило «большинство») так и не появилось
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_match_result_type')
       AND NOT EXISTS (SELECT 1 FROM match_result WHERE type = 'majority') THEN
        ALTER TABLE match_result DROP CONSTRAINT IF EXISTS match_result_type_check;
        ALTER TABLE match_result ADD CONSTRAINT ck_match_result_type CHECK (type IN ('full', 'revote', 'roulette', 'none'));
    END IF;
END $$;
