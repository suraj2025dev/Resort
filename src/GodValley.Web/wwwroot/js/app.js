// Marks the page once only the bottom strip of the website's header is left in view, so the strip can show the small logo.
// The class is on <html>, which Blazor doesn't render, so it survives updates of the header.
{
    const mark = () => {
        const header = document.querySelector('.site-header');
        document.documentElement.classList.toggle('site-scrolled', !!header && window.scrollY > 0 && window.scrollY >= -parseFloat(getComputedStyle(header).top) - 1);
    };
    window.addEventListener('scroll', mark, { passive: true });
    window.addEventListener('resize', mark);
    mark();
}

// The review panel is a <details>, so it opens without Blazor, also on the sign-in pages. A click beside it or Escape closes it.
{
    const close = () => document.querySelector('.review-us[open]')?.removeAttribute('open');
    document.addEventListener('click', (e) => { if (!e.composedPath().some((n) => n.classList?.contains('review-us'))) close(); });
    document.addEventListener('keydown', (e) => { if (e.key === 'Escape') close(); });
}

// Small browser helpers used by the Blazor pages.
window.gv = {
    print: () => window.print(),
    scrollTop: () => window.scrollTo({ top: 0, behavior: 'smooth' }),
    // Prints another page of the site without leaving this one. The page prints itself once it has loaded (?print=1).
    printPage: (url) => {
        const frame = document.createElement('iframe');
        frame.style.cssText = 'position:fixed;width:80mm;height:200mm;left:-9999px;top:0;border:0';
        frame.src = url;
        document.body.appendChild(frame);
        setTimeout(() => frame.remove(), 60000);
    },
    // Chats: keeps the newest message in view, unless the reader has scrolled up, and sends with Enter on a keyboard.
    chat: {
        start: (log, box) => {
            let atEnd = true;
            const settle = () => {
                if (log.gvKeep !== undefined) { log.scrollTop = log.scrollHeight - log.gvKeep; delete log.gvKeep; }
                else if (atEnd) log.scrollTop = log.scrollHeight;
            };
            log.gvToEnd = () => { atEnd = true; settle(); };
            log.addEventListener('scroll', () => { atEnd = log.scrollHeight - log.scrollTop - log.clientHeight < 60; }, { passive: true });
            // Pictures and videos take their room only once they are loaded.
            for (const kind of ['load', 'loadedmetadata']) log.addEventListener(kind, () => { if (atEnd) settle(); }, true);
            new MutationObserver(settle).observe(log, { childList: true, subtree: true });
            settle();
            box.addEventListener('keydown', (e) => {
                if (e.key !== 'Enter' || e.shiftKey || e.isComposing || !matchMedia('(pointer: fine)').matches) return;
                e.preventDefault();
                box.closest('.chat').querySelector('.chat-send').click();
            });
        },
        toEnd: (log) => log.gvToEnd?.(),
        // Before older messages are added on top: stay at the message that is being read.
        keepPlace: (log) => { log.gvKeep = log.scrollHeight - log.scrollTop; },
    },
    // Website CMS: shows a page of the site scaled down, with a pencil on every section that can be edited.
    cmsPreview: {
        start: (box, frame, dotnet) => {
            const pageWidth = 1728;
            const fit = () => {
                const scale = box.clientWidth / pageWidth;
                frame.style.width = pageWidth + 'px';
                frame.style.height = box.clientHeight / scale + 'px';
                frame.style.transform = `scale(${scale})`;
            };
            const sizes = new ResizeObserver(fit);
            sizes.observe(box);
            fit();

            const draw = () => {
                const doc = frame.contentDocument;
                if (!doc?.body) return;
                let layer = doc.getElementById('cms-pencils');
                if (!layer) {
                    layer = doc.createElement('div');
                    layer.id = 'cms-pencils';
                    doc.body.appendChild(layer);
                    // The preview is for choosing sections: links and buttons of the page do nothing.
                    for (const kind of ['click', 'submit']) {
                        doc.addEventListener(kind, (e) => {
                            if (e.target.closest?.('#cms-pencils')) return;
                            e.preventDefault();
                            e.stopPropagation();
                        }, true);
                    }
                }
                const seen = new Set();
                const view = frame.contentWindow;
                for (const el of doc.querySelectorAll('[data-cms]')) {
                    const path = el.dataset.cms;
                    const r = el.getBoundingClientRect();
                    if (!path || seen.has(path) || (r.height === 0 && r.width === 0)) continue;
                    seen.add(path);
                    let pencil = layer.querySelector(`[data-for="${path}"]`);
                    if (!pencil) {
                        pencil = doc.createElement('button');
                        pencil.type = 'button';
                        pencil.dataset.for = path;
                        pencil.title = 'Edit this section';
                        pencil.innerHTML = '<i class="bi bi-pencil-square"></i>';
                        pencil.onclick = () => dotnet.invokeMethodAsync('SelectFromPreview', path);
                        layer.appendChild(pencil);
                    }
                    pencil.style.top = r.top + view.scrollY + 14 + 'px';
                    pencil.style.left = Math.max(r.left, 0) + 14 + 'px';
                    pencil.classList.toggle('on', path === frame.dataset.selected);
                }
                for (const old of layer.querySelectorAll('button')) if (!seen.has(old.dataset.for)) old.remove();
            };
            const timer = setInterval(() => {
                if (!frame.isConnected) { clearInterval(timer); sizes.disconnect(); return; }
                draw();
            }, 400);
        },
        select: (frame, path, scroll) => {
            frame.dataset.selected = path;
            if (scroll) frame.contentDocument?.querySelector(`[data-cms="${path}"]`)?.scrollIntoView({ block: 'center', behavior: 'smooth' });
        },
        // Loads the page again after a change and returns to the same place.
        reload: (frame) => {
            const view = frame.contentWindow;
            const top = view.scrollY;
            frame.addEventListener('load', () => {
                let tries = 0;
                const back = setInterval(() => {
                    frame.contentWindow.scrollTo({ top, behavior: 'instant' });
                    if (++tries > 12 || Math.abs(frame.contentWindow.scrollY - top) < 5) clearInterval(back);
                }, 150);
            }, { once: true });
            view.location.reload();
        },
    },
};
