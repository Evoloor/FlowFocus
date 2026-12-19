let audioCtx = null;
const MUTE_KEY = "ff_sound_muted";

function getAudioContext() {
    if (audioCtx) return audioCtx;
    const Ctx = window.AudioContext || window.webkitAudioContext;
    if (!Ctx) return null;
    audioCtx = new Ctx();
    return audioCtx;
}

export function getMuted() {
    try {
        return localStorage.getItem(MUTE_KEY) === "true";
    } catch {
        return false;
    }
}

export function setMuted(muted) {
    try {
        localStorage.setItem(MUTE_KEY, muted ? "true" : "false");
    } catch {
        // ignore storage restrictions
    }
}

export function scrollToTop() {
    try {
        window.scrollTo({ top: 0, behavior: "smooth" });
    } catch {
        // ignore in headless
    }
}

export function scrollToTaskCard(elementId) {
    try {
        const el = document.getElementById(elementId);
        if (!el) return false;
        el.scrollIntoView({ behavior: "smooth", block: "center" });
        el.classList.remove("ff-task-card--focus-flash");
        void el.offsetWidth;
        el.classList.add("ff-task-card--focus-flash");
        return true;
    } catch {
        return false;
    }
}

export function shouldOpenUpward(el, requiredHeight) {
    try {
        if (!el) return false;
        const rect = el.getBoundingClientRect();
        let topBound = 0;
        let bottomBound = window.innerHeight;

        let parent = el.parentElement;
        while (parent) {
            const oy = getComputedStyle(parent).overflowY;
            if (oy === "auto" || oy === "scroll" || oy === "clip" || oy === "hidden") {
                const pRect = parent.getBoundingClientRect();
                topBound = Math.max(topBound, pRect.top);
                bottomBound = Math.min(bottomBound, pRect.bottom);
            }
            parent = parent.parentElement;
        }

        const spaceBelow = bottomBound - rect.bottom;
        const spaceAbove = rect.top - topBound;
        return spaceBelow < requiredHeight && spaceAbove > spaceBelow;
    } catch {
        return false;
    }
}

const outsideClickCleanups = new WeakMap();

export function registerOutsideClick(el, dotNetRef) {
    unregisterOutsideClick(el);
    if (!el || !dotNetRef) return;
    const handler = (e) => {
        if (!el.contains(e.target)) {
            dotNetRef.invokeMethodAsync("CloseFromOutsideAsync").catch(() => {});
        }
    };
    document.addEventListener("pointerdown", handler, true);
    outsideClickCleanups.set(el, () => document.removeEventListener("pointerdown", handler, true));
}

export function unregisterOutsideClick(el) {
    if (!el) return;
    const cleanup = outsideClickCleanups.get(el);
    if (cleanup) {
        cleanup();
        outsideClickCleanups.delete(el);
    }
}

export function playToastSound(severity) {
    if (getMuted()) return;
    try {
        const ctx = getAudioContext();
        if (!ctx) return;
        if (ctx.state === "suspended") {
            ctx.resume().catch(() => {});
        }

        const now = ctx.currentTime;
        const notes = severity === "success"
            ? [[587.33, 0.00, 0.08], [880.00, 0.07, 0.14]]
            : severity === "warning"
                ? [[440.00, 0.00, 0.09], [392.00, 0.09, 0.13]]
                : severity === "error"
                    ? [[329.63, 0.00, 0.10], [246.94, 0.10, 0.16]]
                    : [[523.25, 0.00, 0.09]];

        for (const [freq, delay, dur] of notes) {
            const osc = ctx.createOscillator();
            const gain = ctx.createGain();
            osc.type = "sine";
            osc.frequency.setValueAtTime(freq, now + delay);

            gain.gain.setValueAtTime(0.0001, now + delay);
            gain.gain.exponentialRampToValueAtTime(0.055, now + delay + 0.015);
            gain.gain.exponentialRampToValueAtTime(0.0001, now + delay + dur);

            osc.connect(gain);
            gain.connect(ctx.destination);
            osc.start(now + delay);
            osc.stop(now + delay + dur + 0.02);
        }
    } catch {
        // ignore audio errors
    }
}
