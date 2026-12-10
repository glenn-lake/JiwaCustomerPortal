// Keyboard behaviour for PortalDialog (Components/PortalDialog.razor).
// activate() remembers what had focus, moves focus into the dialog, keeps Tab inside it and calls back to .NET on Escape.
// It returns a handle whose deactivate() removes the listener and puts focus back where it was before the dialog opened.
// (A handle rather than a second call taking the element, because by the time .NET disposes the dialog its element may
// already be gone from the page.)

const focusableSelector = [
    "a[href]", "button", "input", "select", "textarea", "[tabindex]",
    "fluent-button", "fluent-text-input", "fluent-textarea", "fluent-checkbox", "fluent-switch", "fluent-dropdown", "fluent-anchor-button"
].join(",");

function focusables(dialog) {
    return Array.from(dialog.querySelectorAll(focusableSelector)).filter(el =>
        !el.hasAttribute("disabled") &&
        el.getAttribute("tabindex") !== "-1" &&
        !(el instanceof HTMLInputElement && el.type === "hidden") &&
        el.getClientRects().length > 0);
}

export function activate(dialog, dotNetRef) {
    const previous = document.activeElement;

    const onKeyDown = event => {
        if (event.key === "Escape") {
            event.stopPropagation();
            dotNetRef?.invokeMethodAsync("DismissFromKeyboard");
            return;
        }

        if (event.key !== "Tab") {
            return;
        }

        const items = focusables(dialog);
        if (items.length === 0) {
            event.preventDefault();
            dialog.focus();
            return;
        }

        const first = items[0];
        const last = items[items.length - 1];
        const active = document.activeElement;
        if (event.shiftKey && (active === first || active === dialog)) {
            event.preventDefault();
            last.focus();
        } else if (!event.shiftKey && active === last) {
            event.preventDefault();
            first.focus();
        }
    };

    if (dialog) {
        dialog.addEventListener("keydown", onKeyDown);
        // Focus the dialog itself, so screen readers announce its title (aria-labelledby) before its contents.
        dialog.focus();
    }

    return {
        deactivate() {
            dialog?.removeEventListener("keydown", onKeyDown);
            if (previous && previous !== document.body && previous.isConnected && typeof previous.focus === "function") {
                previous.focus();
            }
        }
    };
}
