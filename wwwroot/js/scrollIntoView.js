// Brings an element into view unless it is already fully visible (eg the chosen customer below the list on a phone).
export function scrollIntoViewIfNeeded(element) {
    if (!element) {
        return;
    }
    const rect = element.getBoundingClientRect();
    if (rect.top >= 0 && rect.bottom <= window.innerHeight) {
        return;
    }
    element.scrollIntoView({ block: "start" });
}
