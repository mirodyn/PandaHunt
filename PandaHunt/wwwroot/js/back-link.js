// "Back" buttons that return to wherever the player came from (PageShell BackToPrevious, e.g. the rules, which are
// reachable from both the main page and the hunt). Without a page of ours to go back to (opened from a bookmark or a
// message) the button keeps its normal address.
(() => {
    // Blazor navigates with history.pushState, so a push means "the player has moved around inside the app".
    let pushed = 0;
    const push = history.pushState;
    history.pushState = function (...args) {
        pushed++;
        return push.apply(this, args);
    };

    const cameFromApp = () => {
        if (pushed > 0)
            return true;
        try {
            return !!document.referrer && new URL(document.referrer).origin === location.origin;
        } catch {
            return false;
        }
    };

    document.addEventListener("click", event => {
        const link = event.target instanceof Element ? event.target.closest("[data-ph-back]") : null;
        if (!link || event.defaultPrevented || event.button !== 0 || event.ctrlKey || event.metaKey || event.shiftKey)
            return;
        if (history.length > 1 && cameFromApp()) {
            event.preventDefault();
            history.back();
        }
    });
})();
