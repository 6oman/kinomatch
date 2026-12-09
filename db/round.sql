ALTER TABLE participant ADD COLUMN IF NOT EXISTS current_movie_id int REFERENCES movie(id) ON DELETE SET NULL;
ALTER TABLE participant ADD COLUMN IF NOT EXISTS frames_seen int NOT NULL DEFAULT 0;

ALTER TABLE participant ADD COLUMN IF NOT EXISTS night_role varchar(20);
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conrelid = 'room'::regclass AND conname = 'ck_room_phase') THEN
        ALTER TABLE room DROP CONSTRAINT IF EXISTS room_status_check;
        ALTER TABLE room ADD CONSTRAINT ck_room_phase CHECK (status IN ('Lobby', 'Swiping', 'Betting', 'Voting', 'Finished'));
    END IF;
END $$;
CREATE TABLE IF NOT EXISTS room_finalist (
    room_id int NOT NULL REFERENCES room(id) ON DELETE CASCADE,
    movie_id int NOT NULL REFERENCES movie(id) ON DELETE CASCADE,
    position smallint NOT NULL,
    PRIMARY KEY (room_id, movie_id),
    UNIQUE (room_id, position)
);
