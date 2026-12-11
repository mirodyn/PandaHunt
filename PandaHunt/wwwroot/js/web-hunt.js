// Helpers of the web hunt task pages (Components/Shared/WebHunt*.razor).
(() => {
    // The answer inputs are not bound to Blazor (that would send an event per keystroke): the form reads them when submitted.
    window.pandaHuntReadInputs = holder =>
        holder ? [...holder.querySelectorAll("input")].map(input => input.value) : [];

    window.pandaHuntFocusFirstInput = holder => {
        holder?.querySelector("input")?.focus({ preventScroll: true });
    };

    // Elapsed-time display: <span data-elapsed-ms="1234"> shows a vague "Méně než hodina" / "Méně než den" / "Asi 3 dny"
    // (no race feeling) and keeps going in the browser, from the server's figure at the time of rendering
    // (so a wrong clock in the player's device doesn't matter). Same wording as WebHunt.FormatRoughElapsed.
    const started = new WeakMap(); // element -> { base: ms the server said, t0: performance.now() then }

    const HOUR = 3600e3, DAY = 24 * HOUR;
    const format = ms => {
        if (ms < HOUR) return "Méně než hodina";
        if (ms < DAY) return "Méně než den";
        const days = Math.floor(ms / DAY);
        return `Asi ${days} ${days === 1 ? "den" : days <= 4 ? "dny" : "dní"}`;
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
    }, 30000); // the wording only changes now and then, no need to tick every second
})();
