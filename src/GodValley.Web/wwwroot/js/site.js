// Movement on the public website: sliding rows, the fading top picture, sections that rise into view and the full-screen
// photo viewer. It works from data- attributes in the pages and never waits for the server, so stepping through photos is
// instant. Visitors who asked their device for less motion get the same functions without the movement.
(() => {
    const calm = matchMedia('(prefers-reduced-motion: reduce)');
    const inPreview = window.self !== window.top; // the page shown inside the Website CMS
    const icon = (name) => { const i = document.createElement('i'); i.className = 'bi bi-' + name; i.ariaHidden = 'true'; return i; };
    const make = (tag, className, parent) => { const el = document.createElement(tag); if (className) el.className = className; parent?.append(el); return el; };

    /* What moves by itself ------------------------------------------------ */

    // Calls next() every so often, except while someone looks closer, has paused it, or can't see it.
    const keepMoving = (area, ms, next) => {
        const timer = setInterval(() => {
            if (!area.isConnected) { clearInterval(timer); return; }
            const box = area.getBoundingClientRect();
            const seen = box.bottom > 0 && box.top < innerHeight;
            if (calm.matches || document.hidden || !seen || 'paused' in area.dataset || viewer?.open || area.matches(':hover, :focus-within')) return;
            next();
        }, ms);
    };

    /* Sliding rows -------------------------------------------------------- */

    const rows = new Map();

    const startRow = (root) => {
        const track = root.querySelector('.car-track');
        const dots = root.querySelector('.car-dots');
        let pages = 0;
        let aim = null; // the page being slid to, so quick clicks add up
        let settle;

        const measure = () => {
            const items = [...track.children];
            const step = items.length > 1 ? items[1].offsetLeft - items[0].offsetLeft : 0;
            const style = getComputedStyle(track);
            const room = track.clientWidth - parseFloat(style.paddingLeft) - parseFloat(style.paddingRight);
            const perPage = step > 0 ? Math.max(1, Math.round((room + step - items[0].offsetWidth) / step)) : 1;
            return { items, step, perPage };
        };
        const current = () => {
            if (aim !== null) return aim;
            const { step, perPage } = measure();
            if (!step) return 0;
            if (track.scrollLeft >= track.scrollWidth - track.clientWidth - 2) return pages - 1;
            return Math.min(pages - 1, Math.round(track.scrollLeft / step / perPage));
        };
        const mark = () => {
            const at = current();
            [...dots.children].forEach((dot, i) => {
                dot.classList.toggle('on', i === at);
                if (i === at) dot.setAttribute('aria-current', 'true'); else dot.removeAttribute('aria-current');
            });
        };
        const go = (page) => {
            const { items, perPage } = measure();
            if (pages < 2) return;
            aim = (page + pages) % pages;
            track.scrollTo({ left: items[aim * perPage].offsetLeft - items[0].offsetLeft, behavior: calm.matches ? 'auto' : 'smooth' });
            clearTimeout(settle);
            settle = setTimeout(() => { aim = null; mark(); }, 700);
            mark();
        };
        const layout = () => {
            const { items, perPage } = measure();
            const count = Math.ceil(items.length / perPage);
            if (count !== pages) {
                pages = count;
                root.dataset.pages = count;
                dots.replaceChildren(...Array.from({ length: count > 1 ? count : 0 }, (_, i) => {
                    const dot = make('button');
                    dot.type = 'button';
                    dot.ariaLabel = `Show ${i + 1} of ${count}`;
                    dot.onclick = () => go(i);
                    return dot;
                }));
            }
            mark();
        };

        track.addEventListener('scroll', () => { if (aim === null) mark(); }, { passive: true });
        const sizes = new ResizeObserver(layout);
        sizes.observe(track);
        rows.set(root, { layout, step: (by) => go(current() + by), stop: () => sizes.disconnect() });
        layout();
        if (root.dataset.auto) keepMoving(root, +root.dataset.auto, () => go(current() + 1));
    };

    /* The top picture of the home page ------------------------------------ */

    const startFade = (layer) => {
        // The first picture is the background of the section, so showing none of the others shows that one.
        const slides = [null, ...layer.children];
        let at = 0;
        const load = (img) => { if (img && !img.src) img.src = img.dataset.src; };
        load(slides[1]);
        const hero = layer.parentElement;
        keepMoving(layer, +layer.dataset.fade, () => {
            if ('paused' in hero.dataset) return;
            const next = (at + 1) % slides.length;
            load(slides[next]);
            if (slides[next] && !(slides[next].complete && slides[next].naturalWidth)) return; // wait for the next turn
            slides[at]?.classList.remove('on');
            slides[next]?.classList.add('on');
            at = next;
            load(slides[(at + 1) % slides.length]);
        });
    };

    /* Sections that rise into view ---------------------------------------- */

    // Nothing is hidden in the page itself: an element only gets its short animation when it is scrolled into view, so the
    // pages stay complete for printing, search engines and browsers where this script doesn't run.
    const rising = ['.feature', '.heritage-text', '.service', '.deal', '.deal-side', '.reviews', '.masonry-col', '.room-card', '.package', '.offer',
        '.amenity', '.feature-list', '.special-cards', '.rest-dining', '.rest-story', '.highlight', '.dish', '.more-cards article', '.promo-text',
        '.branch-contact', '.curiosity', '.guest-box', '.explore-tiles > div'].map((s) => '.site-main ' + s).join(',');
    const known = new WeakSet();
    const waiting = new WeakSet();
    const watcher = new IntersectionObserver((entries) => {
        for (const { target, isIntersecting, boundingClientRect: box } of entries) {
            if (!waiting.has(target)) {
                // First look. What is already on the screen, or above it, stays still.
                if (isIntersecting || (box.bottom < 0 && box.height > 0)) watcher.unobserve(target); else waiting.add(target);
            } else if (isIntersecting) {
                watcher.unobserve(target);
                if (calm.matches) continue;
                const place = [...target.parentElement.children].indexOf(target) % 4;
                target.animate([{ opacity: 0, transform: 'translateY(28px)' }, { opacity: 1, transform: 'none' }],
                    { duration: 650, delay: place * 90, easing: 'cubic-bezier(.2,.7,.3,1)', fill: 'backwards' });
            }
        }
    });

    /* Start what Blazor puts on the page ----------------------------------- */

    const scan = () => {
        for (const [root, row] of rows) if (!root.isConnected) { row.stop(); rows.delete(root); } else row.layout();
        for (const root of document.querySelectorAll('.site [data-carousel]')) if (!rows.has(root)) startRow(root);
        for (const layer of document.querySelectorAll('.site [data-fade]')) if (!known.has(layer)) { known.add(layer); startFade(layer); }
        if (!inPreview) for (const el of document.querySelectorAll(rising)) if (!known.has(el)) { known.add(el); watcher.observe(el); }
    };
    let planned = false;
    new MutationObserver((changes) => {
        // The dots of a row are made here and are no reason to look again.
        if (planned || changes.every((c) => c.target.className === 'car-dots')) return;
        planned = true;
        requestAnimationFrame(() => { planned = false; scan(); });
    }).observe(document.body, { childList: true, subtree: true });

    /* Photo viewer --------------------------------------------------------- */

    let viewer;
    let photos = [];
    let index = 0;
    let turn = 0;
    let playing = null;
    let ui;

    const build = () => {
        viewer = make('dialog', 'viewer', document.body);
        viewer.ariaLabel = 'Photos';
        const button = (className, label, iconName, action, parent) => {
            const b = make('button', className, parent);
            b.type = 'button';
            b.ariaLabel = b.title = label;
            b.append(icon(iconName));
            b.onclick = action;
            return b;
        };
        const bar = make('div', 'viewer-bar', viewer);
        const count = make('span', 'viewer-count', bar);
        const play = button('viewer-play', 'Play as a slide show', 'play-fill', () => setPlaying(!playing), bar);
        button('viewer-close', 'Close', 'x-lg', () => viewer.close(), bar);
        const stage = make('div', 'viewer-stage', viewer);
        const holder = make('div', 'viewer-photos', stage);
        const prev = button('car-arrow prev', 'Previous photo', 'chevron-left', () => turnTo(-1), stage);
        const next = button('car-arrow next', 'Next photo', 'chevron-right', () => turnTo(1), stage);
        const text = make('div', 'viewer-text', viewer);
        text.setAttribute('aria-live', 'polite');
        const strip = make('div', 'viewer-strip', viewer);
        ui = { count, play, stage, holder, prev, next, text, strip };

        viewer.addEventListener('close', () => {
            setPlaying(false);
            turn++;
            holder.replaceChildren();
            strip.replaceChildren();
            document.documentElement.style.overflow = document.documentElement.style.paddingRight = '';
        });
        viewer.addEventListener('keydown', (e) => {
            if (e.key === 'ArrowLeft') turnTo(-1);
            else if (e.key === 'ArrowRight') turnTo(1);
            else return;
            e.preventDefault();
        });
        // A click next to the photo closes the viewer; a sideways swipe turns to the next one.
        let from = null;
        let swiped = false;
        stage.addEventListener('pointerdown', (e) => { swiped = false; from = e.target.closest('button') ? null : { x: e.clientX, y: e.clientY }; });
        stage.addEventListener('pointerup', (e) => {
            if (!from) return;
            const [x, y] = [e.clientX - from.x, e.clientY - from.y];
            from = null;
            if (Math.abs(x) < 45 || Math.abs(x) < Math.abs(y)) return;
            swiped = true;
            turnTo(x < 0 ? 1 : -1);
        });
        stage.addEventListener('pointercancel', () => { from = null; });
        stage.addEventListener('click', (e) => { if (!swiped && !e.target.closest('img, button')) viewer.close(); });
    };

    const setPlaying = (on) => {
        clearInterval(playing);
        playing = on ? setInterval(() => show((index + 1) % photos.length, 1), 4000) : null;
        ui.play.replaceChildren(icon(on ? 'pause-fill' : 'play-fill'));
        ui.play.ariaLabel = ui.play.title = on ? 'Stop the slide show' : 'Play as a slide show';
    };

    const turnTo = (by) => {
        if (photos.length < 2) return;
        if (playing) setPlaying(true); // starts the wait again
        show((index + by + photos.length) % photos.length, by);
    };

    const show = async (to, direction) => {
        index = to;
        const mine = ++turn;
        const photo = photos[to];
        ui.count.textContent = photos.length > 1 ? `${to + 1} / ${photos.length}` : '';
        ui.text.replaceChildren();
        if (photo.title) make('strong', '', ui.text).textContent = photo.title;
        if (photo.text) make('p', '', ui.text).textContent = photo.text;
        if (photo.note) make('span', 'viewer-note', ui.text).textContent = photo.note;
        if (photo.href) {
            const link = make('a', 'viewer-link', ui.text);
            link.href = photo.href;
            link.textContent = photo.linkText;
            link.addEventListener('click', () => viewer.close());
        }
        [...ui.strip.children].forEach((thumb, i) => {
            thumb.classList.toggle('on', i === to);
            if (i === to) ui.strip.scrollTo({ left: thumb.offsetLeft - (ui.strip.clientWidth - thumb.clientWidth) / 2, behavior: calm.matches ? 'auto' : 'smooth' });
        });

        const img = new Image();
        img.alt = photo.title ?? `Photo ${to + 1}`;
        img.draggable = false;
        img.src = photo.src;
        ui.stage.classList.add('loading');
        try { await img.decode(); } catch { /* a missing photo shows its name */ }
        if (mine !== turn) return; // the visitor went on in the meantime
        ui.stage.classList.remove('loading');
        const old = ui.holder.lastElementChild;
        ui.holder.replaceChildren(...(old && !calm.matches ? [old, img] : [img]));
        if (!calm.matches) {
            const [start, end] = direction ? [`translateX(${direction * 14}%)`, `translateX(${direction * -14}%)`] : ['scale(.94)', 'none'];
            img.animate([{ opacity: 0, transform: start }, { opacity: 1, transform: 'none' }], { duration: 380, easing: 'cubic-bezier(.2,.7,.3,1)' });
            old?.animate([{ opacity: 1, transform: 'none' }, { opacity: 0, transform: end }], { duration: 300, easing: 'ease-out', fill: 'forwards' })
                .finished.then(() => old.remove(), () => { });
        }
        for (const near of [to + 1, to - 1]) new Image().src = photos[(near + photos.length) % photos.length].src;
    };

    const openViewer = (list, at) => {
        if (!viewer?.isConnected) build();
        photos = list;
        const several = photos.length > 1;
        for (const el of [ui.prev, ui.next, ui.play, ui.strip]) el.hidden = !several;
        ui.strip.replaceChildren(...(several ? photos.map((photo, i) => {
            const thumb = make('button');
            thumb.type = 'button';
            thumb.ariaLabel = photo.title ? `${i + 1}: ${photo.title}` : `Photo ${i + 1}`;
            const img = make('img', '', thumb);
            img.loading = 'lazy';
            img.alt = '';
            img.src = photo.src;
            thumb.onclick = () => { if (i !== index) { if (playing) setPlaying(true); show(i, i > index ? 1 : -1); } };
            return thumb;
        }) : []));
        // Keeps the page still behind the viewer, also where the scrollbar takes up room.
        document.documentElement.style.paddingRight = innerWidth - document.documentElement.clientWidth + 'px';
        document.documentElement.style.overflow = 'hidden';
        viewer.showModal();
        show(Math.min(Math.max(at, 0), photos.length - 1), 0);
    };

    /* Clicks ---------------------------------------------------------------- */

    document.addEventListener('click', (e) => {
        const step = e.target.closest?.('.site [data-step]');
        if (step) { rows.get(step.closest('[data-carousel]'))?.step(+step.dataset.step); return; }
        const pause = e.target.closest?.('.site [data-pause]');
        if (pause) {
            const area = pause.closest('[data-carousel]') ?? pause.parentElement;
            const stop = !('paused' in area.dataset);
            if (stop) area.dataset.paused = ''; else delete area.dataset.paused;
            pause.setAttribute('aria-pressed', stop);
            return;
        }
        const view = e.target.closest?.('.site [data-view]');
        const group = view?.closest('[data-viewer]');
        if (!group) return;
        const list = JSON.parse(group.dataset.viewer);
        if (list.length) openViewer(list, +view.dataset.view);
    });
    // The back button leaves the page, so the viewer goes with it.
    window.addEventListener('popstate', () => viewer?.close());

    scan();
})();
