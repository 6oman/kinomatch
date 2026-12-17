-- КиноМэтч · миграция 17.12.2026 (выполняется при каждом старте, повторный запуск ничего не ломает)
-- Замечание преподавателя «ненужные таблицы»: 28 → 26 таблиц.
--   final_bet + revote_ballot → final_choice (поле kind: 'bet' | 'vote') — две таблицы с одинаковыми колонками
--   tap_stat → participant.taps — строка 1:1 с участником, отдельная таблица не нужна
-- Плюс collection.featured_until — «актуальная» подборка сайта.

ALTER TABLE participant ADD COLUMN IF NOT EXISTS taps int NOT NULL DEFAULT 0 CHECK (taps >= 0);
ALTER TABLE collection ADD COLUMN IF NOT EXISTS featured_until date;

CREATE TABLE IF NOT EXISTS final_choice (
  room_id         int NOT NULL,
  participant_id  int NOT NULL,
  kind            varchar(4) NOT NULL CHECK (kind IN ('bet', 'vote')),
  movie_id        int NOT NULL,
  made_at         timestamptz NOT NULL DEFAULT now(),
  PRIMARY KEY (participant_id, kind),
  CONSTRAINT fk_final_choice_participant_room FOREIGN KEY (participant_id, room_id) REFERENCES participant (id, room_id) ON DELETE CASCADE,
  CONSTRAINT fk_final_choice_finalist FOREIGN KEY (room_id, movie_id) REFERENCES room_finalist (room_id, movie_id) ON DELETE CASCADE
);
CREATE INDEX IF NOT EXISTS ix_final_choice_room ON final_choice (room_id, kind);

-- Переносим данные и удаляем старые таблицы (только если они ещё есть)
DO $$
BEGIN
    IF to_regclass('public.final_bet') IS NOT NULL THEN
        INSERT INTO final_choice (room_id, participant_id, kind, movie_id, made_at)
        SELECT room_id, participant_id, 'bet', movie_id, placed_at FROM final_bet ON CONFLICT DO NOTHING;
        DROP TABLE final_bet;
    END IF;
    IF to_regclass('public.revote_ballot') IS NOT NULL THEN
        INSERT INTO final_choice (room_id, participant_id, kind, movie_id)
        SELECT room_id, participant_id, 'vote', movie_id FROM revote_ballot ON CONFLICT DO NOTHING;
        DROP TABLE revote_ballot;
    END IF;
    IF to_regclass('public.tap_stat') IS NOT NULL THEN
        UPDATE participant p SET taps = t.taps FROM tap_stat t WHERE t.participant_id = p.id;
        DROP TABLE tap_stat;
    END IF;
END $$;

-- Колода «Новое для тебя» (MovieRepo.PersonalAsync): новый источник колоды
ALTER TABLE room DROP CONSTRAINT IF EXISTS room_deck_source_check;
ALTER TABLE room DROP CONSTRAINT IF EXISTS ck_room_deck_source;
ALTER TABLE room ADD CONSTRAINT ck_room_deck_source CHECK (deck_source IN ('random', 'preset', 'filters', 'picked', 'personal'));
