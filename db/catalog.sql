ALTER TABLE movie ADD COLUMN IF NOT EXISTS hidden boolean NOT NULL DEFAULT false;
ALTER TABLE movie ADD COLUMN IF NOT EXISTS deleted_at timestamptz;
ALTER TABLE movie_cast ADD COLUMN IF NOT EXISTS character_name varchar(120);
ALTER TABLE movie ADD COLUMN IF NOT EXISTS tmdb_rating numeric(3,1) CHECK (tmdb_rating BETWEEN 0 AND 10);
ALTER TABLE movie ADD COLUMN IF NOT EXISTS imdb_id varchar(24);
ALTER TABLE movie ADD COLUMN IF NOT EXISTS original_language varchar(8);
ALTER TABLE movie ADD COLUMN IF NOT EXISTS vote_count int;
CREATE TABLE IF NOT EXISTS app_state (key varchar(40) PRIMARY KEY, value text NOT NULL);
