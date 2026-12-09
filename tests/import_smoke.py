"""Проверка стартового импорта в отдельной временной базе PostgreSQL."""
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import time
import urllib.error
import urllib.request
import uuid

ROOT = Path(__file__).resolve().parents[1]
PGHOST = os.environ.get("PGHOST", "localhost")
PGPORT = os.environ.get("PGPORT", "5432")
OWNER = os.environ.get("KM_PG_USER", "kinomatch")
PASSWORD = os.environ.get("KM_PG_PASSWORD", "kinomatch")
DB = "km_import_" + uuid.uuid4().hex[:12]
WEB_PORT = os.environ.get("KM_IMPORT_SMOKE_PORT", "5241")
BASE = f"http://127.0.0.1:{WEB_PORT}"
PG = ["-h", PGHOST, "-p", PGPORT]
OWNER_ENV = {**os.environ, "PGPASSWORD": PASSWORD}


def query(sql):
    result = subprocess.run(
        ["psql", *PG, "-U", OWNER, "-d", DB, "-v", "ON_ERROR_STOP=1", "-tAc", sql],
        env=OWNER_ENV, check=True, text=True, capture_output=True,
    )
    return result.stdout.strip()


def check_start(path, checks):
    env = {
        **os.environ,
        "ConnectionStrings__Default": f"Host={PGHOST};Port={PGPORT};Database={DB};Username={OWNER};Password={PASSWORD}",
        "Import__Path": str(path),
        "ASPNETCORE_URLS": BASE,
    }
    with tempfile.TemporaryFile(mode="w+t") as log:
        proc = subprocess.Popen(
            ["dotnet", "run", "--project", "src/KinoMatch.Web", "--no-build", "--no-launch-profile"],
            cwd=ROOT, env=env, stdout=log, stderr=subprocess.STDOUT,
        )
        try:
            for _ in range(75):
                if proc.poll() is not None:
                    log.seek(0)
                    raise RuntimeError(log.read())
                try:
                    with urllib.request.urlopen(BASE + "/catalog", timeout=1) as response:
                        if response.status == 200:
                            break
                except (urllib.error.URLError, TimeoutError):
                    time.sleep(.2)
            else:
                log.seek(0)
                raise RuntimeError("Приложение не открылось\n" + log.read())
            checks()
        finally:
            proc.terminate()
            try:
                proc.wait(timeout=5)
            except subprocess.TimeoutExpired:
                proc.kill()
                proc.wait()


def record(key):
    return {
        "tmdbId": key, "imdbId": f"tt{key}", "title": f"Тестовый фильм {key}", "originalTitle": f"Film {key}",
        "year": 2024, "durationMin": 104, "ageRating": 12, "genres": ["Драма"], "countries": ["Россия"],
        "logline": "Семья приезжает в город", "synopsis": "Семья возвращается в родной город.",
        "director": "Ирина Морева", "cast": [{"name": "Алексей Северин", "character": "Сосед"}],
        "ratings": {"tmdb": 8.1, "imdb": 7.8, "kp": 7.6, "rt": 87, "metacritic": 71},
        "popularity": 72, "poster": f"movies/{key}/poster.jpg", "stills": [],
        "reviews": [{"source": "TMDB", "excerpt": "Запоминающийся фильм.", "url": "https://www.themoviedb.org/"}],
    }


def verify_first():
    assert query("select count(*) from movie where tmdb_id in (101001,101002)") == "2"
    assert query("select count(*) from movie_cast where character_name='Сосед'") == "2"
    assert query("select count(*) from movie_review where excerpt='Запоминающийся фильм.'") == "2"
    assert query("select movies_added from import_log order by id desc limit 1") == "2"
    movie = query("select id from movie where tmdb_id=101001")
    with urllib.request.urlopen(BASE + f"/movie/{movie}", timeout=5) as response:
        assert "Тестовый фильм 101001" in response.read().decode()
    with urllib.request.urlopen(BASE + "/imported-movies/101001/poster.jpg", timeout=5) as response:
        assert response.headers.get_content_type() == "image/jpeg"


def verify_repeat():
    assert query("select count(*) from movie where tmdb_id in (101001,101002)") == "2"
    assert query("select count(*) from movie_review where excerpt='Запоминающийся фильм.'") == "2"
    assert query("select movies_added from import_log order by id desc limit 1") == "0"


def verify_threshold():
    assert query("select count(*) from movie where tmdb_id=101003") == "0"
    assert query("select count(*) from import_log") == "2"


if __name__ == "__main__":
    subprocess.run(["createdb", *PG, "-O", OWNER, DB], check=True)
    try:
        with tempfile.TemporaryDirectory(prefix="km-import-") as directory:
            data = Path(directory)
            path = data / "movies.json"
            movies = [record(101001), record(101002), record(101002), {"tmdbId": 2, "year": 0}]
            path.write_text(json.dumps(movies, ensure_ascii=False), encoding="utf-8")
            poster = data / "movies" / "101001" / "poster.jpg"
            poster.parent.mkdir(parents=True)
            shutil.copyfile(ROOT / "src/KinoMatch.Web/wwwroot/movies/1/poster.jpg", poster)
            check_start(path, verify_first)
            check_start(path, verify_repeat)
            query("insert into movie(title, year) select 'Служебный фильм ' || n, 2024 from generate_series(1,20) n")
            path.write_text(json.dumps(movies + [record(101003)], ensure_ascii=False), encoding="utf-8")
            check_start(path, verify_threshold)
        print("PASS старт, повтор и порог импорта")
    finally:
        subprocess.run(["dropdb", *PG, "--if-exists", DB], check=True)
