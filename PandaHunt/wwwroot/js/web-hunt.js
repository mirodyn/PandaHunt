// Helpers of the web hunt task pages (Components/Shared/WebHunt*.razor).
(() => {
    // The answer inputs are not bound to Blazor (that would send an event per keystroke): the form reads them when submitted.
    window.pandaHuntReadInputs = holder =>
        holder ? [...holder.querySelectorAll("input")].map(input => input.value) : [];

    window.pandaHuntFocusFirstInput = holder => {
        holder?.querySelector("input")?.focus({ preventScroll: true });
    };

    // Elapsed-time display: <span data-elapsed-ms="1234"> shows 0:01 and keeps counting in the browser, from the
    // server's figure at the time of rendering (so a wrong clock in the player's device doesn't matter).
    const started = new WeakMap(); // element -> { base: ms the server said, t0: performance.now() then }

    const format = ms => {
        const total = Math.max(0, Math.floor(ms / 1000));
        const h = Math.floor(total / 3600), m = Math.floor(total % 3600 / 60), s = total % 60;
        return h > 0 ? `${h}:${String(m).padStart(2, "0")}:${String(s).padStart(2, "0")}` : `${m}:${String(s).padStart(2, "0")}`;
    };

    setInterval(() => {
        for (const el of document.querySelectorAll("[data-elapsed-ms]")) {
            const base = Number(el.dataset.elapsedMs);
            let entry = started.get(el);
            if (!entry || entry.base !== base) {
                entry = { base, t0: performance.now() };
                started.set(el, entry);
            }
            const text = format(base + performance.now() - entry.t0);
            if (el.textContent !== text) el.textContent = text;
        }
    }, 500);
})();
