"""
Сквозная проверка этапов 1–6 в headless Chromium (Playwright).
Запуск: приложение на http://localhost:5240, затем  python3 tests/e2e.py
Скриншоты кладутся в tests/shots/.
"""
import base64, os, re, shutil, subprocess, sys, time, uuid
from playwright.sync_api import Error, sync_playwright, expect

BASE = os.environ.get("KM_BASE", "http://localhost:5240")
SHOTS = os.path.join(os.path.dirname(__file__), "shots")
os.makedirs(SHOTS, exist_ok=True)
DESK = {"viewport": {"width": 1440, "height": 900}}
PHONE = {"viewport": {"width": 390, "height": 844}, "is_mobile": True, "has_touch": True, "device_scale_factor": 2}
ok = []


def check(name, cond):
    print(("PASS " if cond else "FAIL ") + name)
    ok.append(cond)


def psql(sql):
    return subprocess.run(["psql", "-h", "localhost", "-U", "kinomatch", "-d", "kinomatch", "-tAc", sql],
                          env={**os.environ, "PGPASSWORD": "kinomatch"}, capture_output=True, text=True).stdout.strip()


def errors_of(page, bag):
    page.on("pageerror", lambda e: bag.append(str(e)))
    page.on("console", lambda m: bag.append(m.text) if m.type == "error" and "fonts.g" not in m.text else None)


def create_room(browser, deck_click=None, shot=None):
    host = browser.new_context(**DESK)
    hp = host.new_page()
    errs = []
    errors_of(hp, errs)
    hp.goto(BASE + "/create")
    if deck_click:
        deck_click(hp)
    if shot:
        hp.screenshot(path=f"{SHOTS}/{shot}.png")
    hp.click("#go")
    hp.wait_for_url(re.compile(r"/room/[A-Z]{4}/host$"))
    code = hp.url.split("/")[-2]
    return host, hp, code, errs


def join(browser, code, nick, ctx=None, pick_index=None):
    c = ctx or browser.new_context(**PHONE)
    p = c.new_page()
    errs = []
    errors_of(p, errs)
    p.goto(f"{BASE}/j/{code}")
    p.fill("#nick", nick)
    if pick_index is not None:
        p.locator("#grid .pick").nth(pick_index).click()
    p.click("#go")
    p.wait_for_url(f"{BASE}/room/{code}")
    return c, p, errs


def launch_browser(chromium, single_process=False):
    options = {}
    if single_process:
        options["args"] = ["--single-process", "--in-process-gpu", "--disable-gpu",
                           "--disable-crashpad-for-testing"]
    custom_chrome = os.environ.get("KM_CHROME")
    if custom_chrome:
        return chromium.launch(executable_path=custom_chrome, **options)
    try:
        return chromium.launch(**options)
    except Error as error:
        if "Executable doesn't exist" not in str(error):
            raise
        system_chrome = shutil.which("google-chrome")
        if not system_chrome and sys.platform == "darwin":
            mac_chrome = "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome"
            if os.path.isfile(mac_chrome):
                system_chrome = mac_chrome
        if not system_chrome:
            raise
        return chromium.launch(executable_path=system_chrome, **options)


class SeparateBrowsers:
    """Один процесс Chromium на контекст для macOS с ограничением на Mach IPC."""

    def __init__(self, chromium):
        self.chromium = chromium
        self.browsers = []

    def new_context(self, **options):
        browser = launch_browser(self.chromium, single_process=True)
        self.browsers.append(browser)
        return browser.new_context(**options)

    def new_page(self, **options):
        return self.new_context(**options).new_page()

    def close(self):
        for browser in self.browsers:
            if browser.is_connected():
                browser.close()


with sync_playwright() as pw:
    browser = SeparateBrowsers(pw.chromium) if os.environ.get("KM_CHROMIUM_SINGLE_PROCESS") == "1" else launch_browser(pw.chromium)

    # ---------- Этап 1 ----------
    ctx = browser.new_context(**DESK)
    pg = ctx.new_page()
    r = pg.goto(BASE + "/")
    check("главная открывается (200)", r.status == 200)
    pg.screenshot(path=f"{SHOTS}/index.png")
    check("в базе ≥ 22 таблиц", int(psql("select count(*) from information_schema.tables where table_schema='public'")) >= 22)
    check("30+ фильмов, 4 подборки, 16 аватаров",
          psql("select (select count(*) from movie)>=30 and (select count(*) from collection)=4 and (select count(*) from avatar)=16") == "t")

    # ---------- Этап 2: вход и регистрация ----------
    email = f"test{uuid.uuid4().hex[:6]}@mail.ru"
    pg.goto(BASE + "/auth?m=register")
    pg.screenshot(path=f"{SHOTS}/auth-register.png")
    pg.fill("#email", email); pg.fill("#pass", "popcorn123"); pg.fill("#nick", "Тестер")
    pg.click("#go")
    pg.wait_for_url(BASE + "/me")
    check("регистрация → /me", "Тестер" in pg.content())
    check("хеш пароля, а не пароль", psql(f"select password_hash like 'AQAAAA%' from users where email='{email}'") == "t")
    pg.click("#logout")
    pg.wait_for_url(BASE + "/")
    pg.goto(BASE + "/auth")
    pg.fill("#email", email); pg.fill("#pass", "wrong-pass")
    pg.click("#go")
    pg.wait_for_load_state()
    e1 = pg.locator("#formerr.on").inner_text() if pg.locator("#formerr.on").count() else ""
    pg.screenshot(path=f"{SHOTS}/auth-login-error.png")
    pg.fill("#email", "nobody@mail.ru"); pg.fill("#pass", "whatever1")
    pg.click("#go"); pg.wait_for_load_state()
    e2 = pg.locator("#formerr.on").inner_text() if pg.locator("#formerr.on").count() else ""
    check("неверный пароль и неизвестная почта — одна общая ошибка", e1 == e2 == "Неверная почта или пароль")
    pg.fill("#email", email); pg.fill("#pass", "popcorn123"); pg.click("#go")
    pg.wait_for_url(BASE + "/me")
    check("вход после выхода", "Тестер" in pg.content())
    r = pg.goto(BASE + "/admin")
    check("/admin без роли Admin — «Нет доступа»", "Нет доступа" in pg.content() and r.status == 403)
    pg.screenshot(path=f"{SHOTS}/denied.png")
    ctx.close()

    actx = browser.new_context(**DESK)
    ap = actx.new_page()
    ap.goto(BASE + "/auth"); ap.fill("#email", "admin@kinomatch.local"); ap.fill("#pass", "admin12345"); ap.click("#go")
    ap.wait_for_url(BASE + "/me")
    r = ap.goto(BASE + "/admin")
    check("админ открывает /admin", r.status == 200 and "Админка" in ap.content())
    actx.close()

    # ---------- Этап 3: комната и лобби ----------
    # «Своя колода» → «Выбрать фильмы» (вид создания)
    def own_pick(p):
        p.locator('input[name="deck"]').last.evaluate("e=>{e.checked=true;e.dispatchEvent(new Event('change',{bubbles:true}))}")
        p.click('.otabs button[data-t="p"]')
        for i in range(3):
            p.locator("#pgrid .pf").nth(i).click()
    h0, hp0, code0, _ = create_room(browser, own_pick, "create-pick")
    n = int(psql(f"select count(*) from room_movie rm join room r on r.id=rm.room_id where r.code='{code0}'"))
    picked = int(psql(f"select count(*) from room_movie rm join room r on r.id=rm.room_id where r.code='{code0}' and is_picked"))
    check(f"своя колода: 3 выбранных + добор до 20 (колода {n}, выбрано {picked})", n == 20 and picked == 3)
    h0.close()

    hctx, hp, code, herr = create_room(browser, shot="create")
    check(f"комната создана, код {code} из 4 букв без I/O", re.fullmatch(r"[A-HJ-NP-Z]{4}", code) is not None)
    row = psql(f"select deck_source, deck_size, seconds_total from room where code='{code}'")
    check(f"колода «Наугад» 20 фильмов, T=120 с ({row})", row == "random|20|120")
    # QR ведёт на /j/{code}
    qr_src = hp.locator(".qr img").get_attribute("src")
    try:
        import cv2, numpy as np
        img = cv2.imdecode(np.frombuffer(base64.b64decode(qr_src.split(",", 1)[1]), np.uint8), cv2.IMREAD_COLOR)
        data, _, _ = cv2.QRCodeDetector().detectAndDecode(img)
    except Exception as ex:  # noqa
        data = f"decode error {ex}"
    check(f"настоящий QR → {data}", data.endswith(f"/j/{code}"))
    expect(hp.locator("#start")).to_be_disabled()
    hp.screenshot(path=f"{SHOTS}/host-lobby-solo.png")

    # два телефона заходят по ссылке из QR
    c1, p1, e1 = join(browser, code, "Маша", pick_index=0)
    p1.screenshot(path=f"{SHOTS}/lobby-1.png")
    expect(hp.locator('#people .p:not(.wait)')).to_have_count(1, timeout=5000)
    c2 = browser.new_context(**PHONE)
    jp = c2.new_page(); e2 = []; errors_of(jp, e2)
    jp.goto(f"{BASE}/j/{code}")
    taken = jp.locator("#grid .pick:disabled").count()
    jp.screenshot(path=f"{SHOTS}/join.png")
    check("зверёк Маши на входе второго погашен", taken == 1)
    jp.fill("#nick", "маша"); jp.click("#go")
    expect(jp.locator("#hint.err")).to_contain_text("уже в комнате")
    jp.fill("#nick", "Тимур"); jp.locator("#grid .pick").nth(1).click(); jp.click("#go"); jp.wait_for_url(f"{BASE}/room/{code}")
    p2 = jp
    expect(hp.locator('#people .p:not(.wait)')).to_have_count(2, timeout=5000)
    check("аватарки появились на проекторе без перезагрузки", hp.locator('#people .p:not(.wait)').count() == 2)
    expect(p1.locator("#people .p")).to_have_count(2, timeout=5000)
    check("первый телефон видит второго без перезагрузки", p1.locator("#people .p").count() == 2)
    expect(hp.locator("#start")).to_be_enabled()

    # хомяк: тапы со второго телефона долетают до первого и до проектора
    for _ in range(8):
        p2.locator("#arena").dispatch_event("pointerdown")
        p2.wait_for_timeout(60)
    p2.wait_for_timeout(900)
    all1 = int(p1.locator("#all").inner_text().replace(" ", "").replace(" ", ""))
    allh = int(hp.locator("#all").inner_text().replace(" ", "").replace(" ", ""))
    check(f"хомяк вылезает у всех: телефон 1 видит {all1}, проектор {allh}", all1 == 8 and allh == 8)
    check("тапы сохранены в tap_stat", psql(f"select sum(taps) from tap_stat t join room r on r.id=t.room_id where r.code='{code}'") == "8")
    # лимит 15 тапов/с: автокликер шлёт 200 тапов разом
    p1.evaluate("()=>{for(let i=0;i<200;i++)document.getElementById('arena').dispatchEvent(new Event('pointerdown'))}")
    p1.wait_for_timeout(1200)
    mine1 = int(psql(f"select t.taps from tap_stat t join participant p on p.id=t.participant_id join room r on r.id=t.room_id where r.code='{code}' and p.nickname='Маша'") or 0)
    check(f"rate limit: из 200 тапов за ~1 с сервер принял {mine1} (≤ 35)", 0 < mine1 <= 35)
    hp.wait_for_timeout(300)
    hp.screenshot(path=f"{SHOTS}/host-lobby.png")

    # закреплённый аватар: гость занял лиса, зарегистрированный с лисом заходит — гостя пересаживает
    fox_idx = 2  # cat, dog, fox …
    cg, pgst, _ = join(browser, code, "Гость", pick_index=fox_idx)
    regctx = browser.new_context(**PHONE)
    rp = regctx.new_page()
    em2 = f"fox{uuid.uuid4().hex[:6]}@mail.ru"
    rp.goto(BASE + "/auth?m=register"); rp.fill("#email", em2); rp.fill("#pass", "popcorn123"); rp.fill("#nick", "Андрей"); rp.click("#go")
    rp.wait_for_url(BASE + "/me")
    check("новый пользователь получил лиса (avatar_id=3)", psql(f"select avatar_id from users where email='{em2}'") == "3")
    rp.goto(f"{BASE}/j/{code}")
    check("у зарегистрированного блок «закреплён за тобой»", rp.locator("main.reg .mine").is_visible())
    rp.screenshot(path=f"{SHOTS}/join-registered.png")
    rp.click("#go"); rp.wait_for_url(f"{BASE}/room/{code}")
    expect(pgst.locator("#bump.on")).to_be_visible(timeout=5000)
    pgst.screenshot(path=f"{SHOTS}/lobby-bumped.png")
    av = psql(f"select string_agg(p.nickname||':'||p.avatar_id, ',' order by p.id) from participant p join room r on r.id=p.room_id where r.code='{code}' and p.nickname in ('Гость','Андрей')")
    check(f"гость пересажен, у Андрея лис ({av})", "Андрей:3" in av and "Гость:3" not in av)

    # старт: только хост
    res = p1.evaluate("async()=>{const c=new signalR.HubConnectionBuilder().withUrl('/hubs/room').build();await c.start();await c.invoke('WatchRoom','%s');return await c.invoke('StartGame')}" % code)
    check("игрок не может нажать «Старт»", res["ok"] is False)
    hp.click("#start")
    phones = [p1, p2, pgst]
    for phone in phones:
        expect(phone.frame_locator("iframe.room-screen").locator("#card")).to_be_visible(timeout=7000)
    expect(hp.frame_locator("iframe.room-screen").locator("#podium")).to_be_visible()
    # Запускаем отправку до ожидания ответов, чтобы три соединения писали параллельно.
    for phone in phones:
        phone.evaluate("""() => {
            window.swipeTest = (async () => {
                const state = (await KMRound.invoke('NextCard')).state;
                return await Promise.all([
                    KMRound.invoke('Swipe', state.movie.id, 'Like', 800),
                    KMRound.invoke('Swipe', state.movie.id, 'Like', 810)
                ]);
            })();
        }""")
    for phone in phones:
        results = phone.evaluate("() => window.swipeTest")
        check("повторный свайп безопасен", sum(r["ok"] for r in results) == 1)
    check("три свайпа без дублей", psql(f"""select count(*)=3 and count(distinct (s.participant_id,s.movie_id))=3
                                           from swipe s join room r on r.id=s.room_id where r.code='{code}'""") == "t")
    expect(hp.frame_locator("iframe.room-screen").locator("#thv")).not_to_have_text("0%")
    p2.reload()
    swipe = p2.frame_locator("iframe.room-screen")
    expect(swipe.locator("#card")).to_be_visible()
    swipe.locator("#open").click()
    expect(swipe.locator("#card")).to_have_class(re.compile("open"))
    swipe.locator("#close").click()
    swipe.locator(".actions [data-act='super']").click()
    expect(swipe.locator("#supN")).to_have_text("2/3")
    check("SwipingStarted дошёл до телефонов", True)
    check("статус комнаты Swiping", psql(f"select status from room where code='{code}'") == "Swiping")
    p2.screenshot(path=f"{SHOTS}/lobby-started.png")
    hp.screenshot(path=f"{SHOTS}/host-started.png")

    # ---------- Этап 5: три телефона, ставка и ничья в финале ----------
    finctx, finhost, fincode, finerrors = create_room(browser)
    final_phones = [join(browser, fincode, nick, pick_index=i)[1]
                    for i, nick in enumerate(("Рита", "Саша", "Дима"))]
    finhost.click("#start")
    for phone in final_phones:
        expect(phone.frame_locator("iframe.room-screen").locator("#card")).to_be_visible(timeout=7000)
    # Каждый игрок ставит «да» другому фильму. Проверяем переход таймера и финал,
    # не тратя на ожидание полной продолжительности тестового вечера две минуты.
    films = [int(value) for value in psql(
        f"select rm.movie_id from room_movie rm join room r on r.id=rm.room_id where r.code='{fincode}' order by rm.position limit 3"
    ).splitlines()]
    for i, phone in enumerate(final_phones):
        phone.evaluate("""async preferred => {
            let state = (await KMRound.invoke('NextCard')).state;
            while (state.movie) {
                const vote = state.movie.id === preferred ? 'Like' : 'Dislike';
                const result = await KMRound.invoke('Swipe', state.movie.id, vote, 700);
                if (!result.ok) throw new Error(result.error);
                state = result.state;
            }
        }""", films[i])
    psql(f"update room set ends_at=now() where code='{fincode}' and status='Swiping'")
    for phone in final_phones:
        expect(phone.frame_locator("iframe[title='Ставка']").locator(".opt")).to_have_count(3, timeout=8000)
    for phone in final_phones:
        bets = phone.frame_locator("iframe[title='Ставка']")
        bets.locator(".opt").first.click()
        bets.locator("#go").click()
        expect(bets.locator(".placed")).to_be_visible()
    psql(f"update room set ends_at=now() where code='{fincode}' and status='Betting'")
    for i, phone in enumerate(final_phones):
        vote = phone.frame_locator("iframe[title='Голосование']")
        expect(vote.locator(".opt")).to_have_count(3, timeout=8000)
        vote.locator(".opt").nth(i).click()
        vote.locator("#go").click()
    expect(finhost.frame_locator("iframe[title='Финал']").locator("#s-spin.on")).to_be_visible(timeout=5000)
    for phone in final_phones:
        story = phone.frame_locator("iframe[title='Итоги вечера']")
        expect(story.locator(".s1.on .h")).to_be_visible(timeout=12000)
        check("итоги без навигации комнаты", phone.url.endswith(f"/room/{fincode}"))
        story.locator("#next").click()
        story.locator("#next").click()
        expect(story.locator(".s3.on .st")).to_be_visible()
    expect(finhost.frame_locator("iframe[title='Итоги вечера']").locator(".s1.on .h")).to_be_visible(timeout=20000)
    check("итоги открылись и на проекторе", True)
    check("один финальный голос от каждого телефона",
          psql(f"select count(*)=3 from revote_ballot v join room r on r.id=v.room_id where r.code='{fincode}'") == "t")
    check("результат рулетки записан",
          psql(f"select m.type from match_result m join room r on r.id=m.room_id where r.code='{fincode}'") == "roulette")
    finhost.screenshot(path=f"{SHOTS}/final.png")
    final_phones[0].screenshot(path=f"{SHOTS}/results.png")

    # гость, игравший в комнате, регистрируется — игра переходит в аккаунт
    pgst.goto(BASE + "/auth?m=after")
    pgst.screenshot(path=f"{SHOTS}/auth-after.png")
    em3 = f"guest{uuid.uuid4().hex[:6]}@mail.ru"
    pgst.fill("#email", em3); pgst.fill("#pass", "popcorn123"); pgst.click("#go")
    pgst.wait_for_url(BASE + "/me")
    check("гостевой вечер виден в кабинете после регистрации", code in pgst.content())

    # комната заполнена 16/16
    h3, hp3, code3, _ = create_room(browser)
    psql(f"""insert into participant (room_id, guest_token, nickname, avatar_id, avatar_color)
             select r.id, gen_random_uuid(), 'Игрок '||a.id, a.id, 'sky' from room r, avatar a where r.code='{code3}'""")
    c17 = browser.new_context(**PHONE); p17 = c17.new_page()
    p17.goto(f"{BASE}/j/{code3}")
    check("17-й видит «Комната заполнена 16/16»", p17.locator("main.isfull .full").is_visible())
    p17.screenshot(path=f"{SHOTS}/join-full.png")

    # ---------- Этап 6: реальные данные каталога и правка в админке ----------
    ap = browser.new_page(**DESK)
    ap.goto(BASE + "/auth"); ap.fill("#email", "admin@kinomatch.local"); ap.fill("#pass", "admin12345"); ap.click("#go")
    ap.wait_for_url(BASE + "/me")
    ap.goto(BASE + "/admin")
    marker = "Тестовый фильм " + uuid.uuid4().hex[:8]
    ap.click("#add")
    ap.fill("#ft", marker)
    ap.fill('input[name="year"]', "2022")
    ap.fill('input[name="imdb"]', "8.0")
    ap.click("#save")
    expect(ap.locator("#toast")).to_have_text("Фильм сохранён")
    ap.fill("#query", marker)
    row = ap.locator("#tb tr")
    expect(row).to_have_count(1)
    film_id = int(row.get_attribute("data-id"))
    row.locator(".ed").click()
    edited = marker + " изменён"
    ap.fill("#ft", edited)
    ap.click("#save")
    expect(ap.locator("#toast")).to_have_text("Фильм сохранён")
    check("правка админа сохранена в БД", psql(f"select title from movie where id={film_id}") == edited)

    pgst.goto(BASE + "/catalog?edit=1")
    pgst.fill("#q", edited)
    expect(pgst.locator("#grid .card")).to_have_count(1)
    pgst.locator(f'[data-add="{film_id}"]').click()
    expect(pgst.locator("#go")).to_have_attribute("href", re.compile(fr"picks={film_id}"))
    pgst.locator(f'[data-save="{film_id}"]').click()
    expect(pgst.locator(f'[data-save="{film_id}"]')).to_have_attribute("aria-pressed", "true")
    pgst.locator("#go").click()
    expect(pgst.locator("#picks")).to_have_value(str(film_id))
    pgst.goto(f"{BASE}/movie/{film_id}")
    pgst.locator('#ten [data-value="8"]').click()
    expect(pgst.locator("#sp")).to_contain_text("8 из 10")
    pgst.goto(BASE + "/me")
    expect(pgst.locator(f'#want [data-movie="{film_id}"]')).to_be_visible()
    expect(pgst.locator(f'#seen a[href="/movie/{film_id}"] .score')).to_have_text("8")
    pgst.locator(f'#want [data-movie="{film_id}"] .rm').click()
    expect(pgst.locator(f'#want [data-movie="{film_id}"]')).to_have_count(0)
    pgst.reload()
    expect(pgst.locator(f'#want [data-movie="{film_id}"]')).to_have_count(0)

    ap.fill("#query", marker)
    ap.locator("#tb .del").click()
    expect(ap.locator("#confirm.on")).to_be_visible()
    ap.click("#yes")
    expect(ap.locator("#toast")).to_have_text("Фильм удалён из каталога")
    response = pgst.goto(f"{BASE}/movie/{film_id}")
    check("удалённый фильм отдаёт 404", response.status == 404 and "Плёнка оборвалась" in pgst.content())
    check("архивная запись фильма сохранена", psql(f"select deleted_at is not null from movie where id={film_id}") == "t")

    for name, bag in [("проектор", herr), ("телефон 1", e1), ("телефон 2", e2)]:
        bad = [x for x in bag if "fonts" not in x]
        check(f"нет JS-ошибок: {name} {bad[:2]}", not bad)

    browser.close()

print(f"\n{sum(ok)}/{len(ok)} проверок прошло")
sys.exit(0 if all(ok) else 1)
