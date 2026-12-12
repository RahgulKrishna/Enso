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
    try {
        const a = audio();
        if (a && sounds[kind]) sounds[kind](a);
        if (navigator.vibrate) navigator.vibrate(kind === 'done' ? [12, 40, 18] : 8);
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
