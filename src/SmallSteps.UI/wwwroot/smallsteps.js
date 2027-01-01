// Small browser helpers used from C# through IJSRuntime.

export function load(key) {
    return localStorage.getItem(key);
}

export function save(key, value) {
    localStorage.setItem(key, value);
}

export function setTheme(theme) {
    const root = document.documentElement;
    if (theme === 'light' || theme === 'dark') root.setAttribute('data-theme', theme);
    else root.removeAttribute('data-theme');
    localStorage.setItem('ss-theme', theme);
    paintBars(theme);
}

// The browser's status bar (and an installed web app's top bar) takes the theme-color: match the app's own
// Light/Dark choice, not only the phone's, so the bar is white over a light page and black over a dark one.
export function paintBars(theme) {
    document.querySelectorAll('meta[name="theme-color"]').forEach(meta => {
        const dark = theme === 'dark' || (theme !== 'light' && meta.media.includes('dark'));
        meta.content = dark ? '#000000' : '#ffffff';
    });
}

export function download(fileName, text, mime) {
    const url = URL.createObjectURL(new Blob([text], { type: mime }));
    const a = document.createElement('a');
    a.href = url;
    a.download = fileName;
    document.body.appendChild(a);
    a.click();
    a.remove();
    setTimeout(() => URL.revokeObjectURL(url), 1000);
}

// ---------- tap sounds (synthesised, no audio files) ----------

let ctx;

function audio() {
    if (!ctx) {
        const Ctx = window.AudioContext || window.webkitAudioContext;
        if (!Ctx) return null;
        ctx = new Ctx();
    }
    if (ctx.state === 'suspended') ctx.resume();
    return ctx;
}

function tone(a, { type = 'sine', from, to = from, start = 0, length = 0.12, volume = 0.18 }) {
    const t = a.currentTime + start;
    const osc = a.createOscillator();
    const gain = a.createGain();
    osc.type = type;
    osc.frequency.setValueAtTime(from, t);
    osc.frequency.exponentialRampToValueAtTime(to, t + length);
    gain.gain.setValueAtTime(0.0001, t);
    gain.gain.exponentialRampToValueAtTime(volume, t + 0.008);
    gain.gain.exponentialRampToValueAtTime(0.0001, t + length);
    osc.connect(gain).connect(a.destination);
    osc.start(t);
    osc.stop(t + length + 0.02);
}

const sounds = {
    // water drop: a quick rising "bloop"
    drop: a => tone(a, { from: 420, to: 1250, length: 0.14, volume: 0.22 }),
    // soft click for one step of a counted habit or a plain check
    tick: a => tone(a, { type: 'triangle', from: 1500, to: 900, length: 0.05, volume: 0.12 }),
    // goal reached: two-note chime
    done: a => {
        tone(a, { from: 880, length: 0.16, volume: 0.14 });
        tone(a, { from: 1318.5, start: 0.09, length: 0.28, volume: 0.14 });
    },
    // undo: a short falling note
    undo: a => tone(a, { type: 'triangle', from: 600, to: 300, length: 0.12, volume: 0.1 }),
};

export function play(kind) {
    // the time wheel: one short click per value going past ("click3" = three, a little apart), like a clock's dial
    const turned = /^click(\d*)$/.exec(kind);
    if (turned) {
        try {
            const a = audio();
            const n = Math.min(8, Math.max(1, +turned[1] || 1));
            for (let i = 0; i < n; i++)
                if (a) tone(a, { type: 'square', from: 2300, to: 1700, start: i * 0.035, length: 0.016, volume: 0.045 });
            if (navigator.vibrate) navigator.vibrate(4);
        } catch { /* sound is a nicety */ }
        return;
    }
    try {
        const a = audio();
        if (a && sounds[kind]) sounds[kind](a);
        if (navigator.vibrate) navigator.vibrate(kind === 'done' ? [25, 60, 40] : 20); // shorter ones can't be felt on many phones
    } catch { /* sound is a nicety; never break a tap */ }
}

// ---------- drag to reorder (Today list) ----------
// Drag a row by its grip. Arrow keys on a focused grip move it one place.
// Calls dotnet.invokeMethodAsync('OnReorder', habitId, newIndex) when a row lands somewhere new.

export function enableReorder(list, dotnet) {
    if (!list) return;
    list.__dotnet = dotnet;
    if (list.__reorder) return;
    list.__reorder = true;

    const rows = () => [...list.querySelectorAll(':scope > .row')];
    let drag = null;

    list.addEventListener('pointerdown', e => {
        const grip = e.target.closest('.grip');
        if (!grip) return;
        const row = grip.closest('.row');
        const all = rows();
        e.preventDefault();
        grip.setPointerCapture(e.pointerId);
        drag = {
            grip, row, all,
            from: all.indexOf(row),
            to: all.indexOf(row),
            startY: e.clientY,
            mids: all.map(r => { const b = r.getBoundingClientRect(); return b.top + b.height / 2; }),
            height: row.getBoundingClientRect().height,
        };
        row.classList.add('dragging');
    });

    list.addEventListener('pointermove', e => {
        if (!drag) return;
        const dy = e.clientY - drag.startY;
        drag.row.style.transform = `translateY(${dy}px)`;
        const center = drag.mids[drag.from] + dy;
        let to = drag.from;
        drag.mids.forEach((m, i) => {
            if (i < drag.from && center < m) to = Math.min(to, i);
            if (i > drag.from && center > m) to = Math.max(to, i);
        });
        drag.to = to;
        drag.all.forEach((r, i) => {
            if (r === drag.row) return;
            let shift = 0;
            if (drag.from < to && i > drag.from && i <= to) shift = -drag.height;
            if (drag.from > to && i < drag.from && i >= to) shift = drag.height;
            r.style.transform = shift ? `translateY(${shift}px)` : '';
        });
    });

    const end = () => {
        if (!drag) return;
        const { row, all, from, to } = drag;
        all.forEach(r => { r.style.transform = ''; });
        row.classList.remove('dragging');
        drag = null;
        if (to !== from) {
            if (navigator.vibrate) navigator.vibrate(8);
            list.__dotnet.invokeMethodAsync('OnReorder', row.dataset.id, to);
        }
    };
    list.addEventListener('pointerup', end);
    list.addEventListener('pointercancel', end);

    list.addEventListener('keydown', e => {
        const grip = e.target.closest('.grip');
        if (!grip || (e.key !== 'ArrowUp' && e.key !== 'ArrowDown')) return;
        e.preventDefault();
        const row = grip.closest('.row');
        const i = rows().indexOf(row);
        const to = e.key === 'ArrowUp' ? i - 1 : i + 1;
        if (to < 0 || to >= rows().length) return;
        list.__dotnet.invokeMethodAsync('OnReorder', row.dataset.id, to);
    });
}

// The phone's Back button asks window.ensoBack() first (MainPage.cs): true means the page took it, such as closing
// the picking of several habits, so the app neither leaves nor goes back a page.
export function setBack(dotnet) {
    window.ensoBack = dotnet ? () => { dotnet.invokeMethodAsync('OnBack'); return true; } : null;
}

// Leaves a page the way it was opened: one step back. False when it was opened from a link, with no page of Ensō before
// it (Blazor numbers its own steps in the history). A double tap is one step.
let left = 0;
export function leave() {
    if (!(history.state?._index > 0)) return false;
    if (Date.now() - left > 600) {
        left = Date.now();
        history.back();
    }
    return true;
}

// Back on screen after being in the background: the page may be a day old. And Ensō open in two tabs: what the other one
// saved ('storage' comes only to the other tabs). One that's gone is dropped at the next call.
const wakes = new Set();
export function watchWake(dotnet) {
    if (!wakes.size) {
        document.addEventListener('visibilitychange', woke);
        window.addEventListener('storage', savedElsewhere);
    }
    wakes.add(dotnet);
}
function woke() {
    if (document.visibilityState !== 'hidden') tellAll('OnWake');
}
function savedElsewhere(e) {
    if (e.key === 'smallsteps.v1' && e.newValue) tellAll('OnSaved', e.newValue);
}
function tellAll(what, ...args) {
    for (const w of [...wakes]) w.invokeMethodAsync(what, ...args).catch(() => {
        wakes.delete(w);
        if (wakes.size) return;
        document.removeEventListener('visibilitychange', woke);
        window.removeEventListener('storage', savedElsewhere);
    });
}

// ---------- the glass look ----------

// Sets the look ("classic" or "glass") on <html> and keeps it for the next start (index.html reads it before
// anything paints). The glass tab bar bends what passes under its edges, as real glass does.
export function setSkin(skin) {
    const glass = skin === 'glass';
    if (glass) document.documentElement.setAttribute('data-skin', 'glass');
    else document.documentElement.removeAttribute('data-skin');
    localStorage.setItem('ss-skin', glass ? 'glass' : 'classic');
    refraction(glass);
    scrollWatch(glass);
}

// The glass tab bar: + shows only at the top of a page; scrolled down, it slips away. While the page moves, the bar's
// bend (an SVG filter the CPU redraws every frame) gives way to a plain blur, and comes back once the page is still.
let gScrollOn = false, gScrollRaf = 0, gStill = 0;
function gScroll() {
    const root = document.documentElement;
    if (!root.classList.contains('g-moving')) root.classList.add('g-moving');
    clearTimeout(gStill);
    gStill = setTimeout(() => root.classList.remove('g-moving'), 180);
    if (gScrollRaf) return;
    gScrollRaf = requestAnimationFrame(() => {
        gScrollRaf = 0;
        const y = window.scrollY || root.scrollTop || 0;
        root.classList.toggle('g-scrolled', y > 40);
    });
}
function scrollWatch(on) {
    if (on && !gScrollOn) { window.addEventListener('scroll', gScroll, { passive: true }); gScrollOn = true; gScroll(); }
    else if (!on && gScrollOn) { window.removeEventListener('scroll', gScroll); gScrollOn = false; document.documentElement.classList.remove('g-scrolled', 'g-moving'); }
}

// A Glass card's name takes more lines when it's long, but one word wider than the card (large text on the phone, a
// narrow screen) would be broken in two: that name gets just small enough for its longest word. Never under 65%.
export function fitNames() {
    const fit = () => document.querySelectorAll('.gc .nm').forEach(el => {
        const s = el.style;
        s.removeProperty('--fit');
        s.overflowWrap = 'normal';
        s.hyphens = 'none';
        if (el.scrollWidth > el.clientWidth) s.setProperty('--fit', Math.max(.65, el.clientWidth / el.scrollWidth * .985).toFixed(3));
        s.removeProperty('overflow-wrap');
        s.removeProperty('hyphens');
    });
    fit();
    if (document.fonts && document.fonts.status !== 'loaded') document.fonts.ready.then(fit);
}

// A new habit lands on Today: scroll to its card and let it glow once. Today may still be drawing it (straight after
// a reminder was set up, say), so it looks again for up to two seconds; and if the phone is showing something else
// (the alarm permission screen), it waits until Ensō is back in front, so the glow isn't missed.
export function land(id) {
    if (document.visibilityState === 'hidden') {
        document.addEventListener('visibilitychange', () => land(id), { once: true });
        return;
    }
    const key = CSS.escape(id);
    let tries = 0;
    const go = () => {
        const el = document.querySelector(`[data-land="${key}"]`) || document.querySelector(`.row[data-id="${key}"]`);
        if (!el) { if (++tries < 40) setTimeout(go, 50); return; }
        // Blazor puts the page back at the top after a navigation, once its next render is done; scroll after that,
        // and look again a moment later in case a late render moved it back
        const show = () => el.isConnected && el.scrollIntoView({ block: 'center', behavior: 'smooth' });
        requestAnimationFrame(() => requestAnimationFrame(show));
        setTimeout(() => {
            if (!el.isConnected) return;
            const r = el.getBoundingClientRect();
            if (r.top < 0 || r.bottom > window.innerHeight - 90) show();
        }, 600);
        el.classList.remove('landed');
        void el.offsetWidth;
        el.classList.add('landed');
        setTimeout(() => el.classList.remove('landed'), 3200);
    };
    go();
}

// A sheet from the bottom follows a finger dragged down from its top strip (the grab line and title), and closes past
// a third of its height or on a quick flick, as a tap outside would; otherwise it springs back.
(function sheetDrag() {
    const sheets = '.g-sheet, .tw-sheet';
    let sheet = null, y0 = 0, dy = 0, t0 = 0;
    document.addEventListener('pointerdown', e => {
        const s = e.target.closest && e.target.closest(sheets);
        if (!s || e.button > 0 || e.target.closest('button, input, label, a, .wheel')) return;
        if (e.clientY - s.getBoundingClientRect().top > 64) return; // only the top strip; chips and wheels keep working
        sheet = s; y0 = e.clientY; dy = 0; t0 = performance.now();
        s.classList.remove('settle');
        s.classList.add('dragging');
    }, { passive: true });
    document.addEventListener('pointermove', e => {
        if (!sheet) return;
        dy = Math.max(0, e.clientY - y0);
        sheet.style.translate = `0 ${dy}px`;
    }, { passive: true });
    const end = () => {
        if (!sheet) return;
        const s = sheet;
        sheet = null;
        s.classList.remove('dragging');
        s.classList.add('settle');
        const flick = dy > 30 && dy / Math.max(1, performance.now() - t0) > 0.5;
        const bg = s.previousElementSibling;
        if ((dy > s.offsetHeight / 3 || flick) && bg && /bg|backdrop/.test(bg.className)) {
            s.style.translate = `0 ${s.offsetHeight}px`;
            setTimeout(() => bg.click(), 180);
        } else {
            s.style.translate = '';
        }
    };
    document.addEventListener('pointerup', end);
    document.addEventListener('pointercancel', end);
})();

// Refraction: an SVG displacement map, built for the bar's size and corner radius, pushes the backdrop inward
// near the edges. Only Chromium (the Android app's WebView) applies url() in backdrop-filter; elsewhere the CSS
// blur stays as it is.
const lgMade = new Set();
let lgObserver, lgResize, lgTimer;

function lgMap(w, h, r, band) {
    const c = document.createElement('canvas');
    c.width = w; c.height = h;
    const x = c.getContext('2d'), im = x.createImageData(w, h), d = im.data, hw = w / 2, hh = h / 2;
    for (let j = 0; j < h; j++) for (let i = 0; i < w; i++) {
        const px = i + .5 - hw, py = j + .5 - hh, qx = Math.abs(px) - (hw - r), qy = Math.abs(py) - (hh - r);
        let dist, nx, ny;
        if (qx > 0 && qy > 0) { const L = Math.hypot(qx, qy) || 1; dist = r - L; nx = qx / L * Math.sign(px); ny = qy / L * Math.sign(py); }
        else if (qx > qy) { dist = r - qx; nx = Math.sign(px); ny = 0; }
        else { dist = r - qy; nx = 0; ny = Math.sign(py); }
        const t = Math.min(1, Math.max(0, 1 - dist / band)), m = t * t, o = (j * w + i) * 4;
        d[o] = 128 - nx * m * 127; d[o + 1] = 128 - ny * m * 127; d[o + 2] = 128; d[o + 3] = 255;
    }
    x.putImageData(im, 0, 0);
    return c.toDataURL();
}

function lgFilter(w, h, r) {
    const id = `lg${w}x${h}r${r}`;
    if (!lgMade.has(id)) {
        lgMade.add(id);
        let defs = document.getElementById('lg-defs');
        if (!defs) {
            const svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
            svg.setAttribute('width', '0'); svg.setAttribute('height', '0'); svg.setAttribute('aria-hidden', 'true');
            svg.style.position = 'absolute';
            svg.innerHTML = '<defs id="lg-defs"></defs>';
            document.body.appendChild(svg);
            defs = document.getElementById('lg-defs');
        }
        defs.insertAdjacentHTML('beforeend', `<filter id="${id}" x="0" y="0" width="${w}" height="${h}" filterUnits="userSpaceOnUse" primitiveUnits="userSpaceOnUse" color-interpolation-filters="sRGB"><feImage href="${lgMap(w, h, r, Math.min(22, r, h / 2))}" x="0" y="0" width="${w}" height="${h}" preserveAspectRatio="none" result="m"/><feDisplacementMap in="SourceGraphic" in2="m" scale="40" xChannelSelector="R" yChannelSelector="G"/></filter>`);
    }
    return id;
}

function lgApply() {
    if (document.documentElement.getAttribute('data-skin') !== 'glass') return;
    document.querySelectorAll('.lg-bend').forEach(el => {
        if (!el.dataset.lgSeen) { el.dataset.lgSeen = '1'; lgResize.observe(el); }
        const w = el.offsetWidth, h = el.offsetHeight;
        if (w < 16 || h < 16) return;
        const r = Math.round(Math.min(h / 2, w / 2, parseFloat(getComputedStyle(el).borderTopLeftRadius) || 0));
        const f = `url(#${lgFilter(w, h, r)}) blur(5px) saturate(170%) brightness(1.06)`;
        if (el.style.backdropFilter !== f) { el.style.backdropFilter = f; el.style.webkitBackdropFilter = f; }
    });
}

function lgSoon() { clearTimeout(lgTimer); lgTimer = setTimeout(lgApply, 120); }

// The page changed (every tap re-renders part of it): only a bar that wasn't bent yet needs work. This reads no
// sizes, so a tap never makes the phone lay the page out again; sizes are the ResizeObserver's job.
let lgLook = 0;
function lgNew() {
    if (lgLook) return;
    lgLook = requestAnimationFrame(() => {
        lgLook = 0;
        for (const el of document.querySelectorAll('.lg-bend'))
            if (!el.dataset.lgSeen) { lgSoon(); return; }
    });
}

function refraction(on) {
    if (!on) {
        lgObserver?.disconnect();
        lgResize?.disconnect();
        lgObserver = lgResize = null;
        document.querySelectorAll('.lg-bend').forEach(el => {
            el.style.backdropFilter = el.style.webkitBackdropFilter = '';
            delete el.dataset.lgSeen;
        });
        return;
    }
    if (lgObserver || typeof ResizeObserver === 'undefined') { lgSoon(); return; }
    lgResize = new ResizeObserver(lgSoon);
    // the tab bar comes and goes with the page: bend each new one
    lgObserver = new MutationObserver(lgNew);
    lgObserver.observe(document.getElementById('app') || document.body, { childList: true, subtree: true });
    lgSoon();
}

if (document.documentElement.getAttribute('data-skin') === 'glass') { refraction(true); scrollWatch(true); }
