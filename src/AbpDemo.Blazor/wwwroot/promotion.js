document.addEventListener("keydown", event => {
    if (!event.ctrlKey || event.altKey || event.shiftKey || event.key.toLowerCase() !== "s") {
        return;
    }

    const saveButton = document.getElementById("promotion-save");
    if (saveButton) {
        event.preventDefault();
        if (!event.repeat && !saveButton.disabled && !document.querySelector(".modal.show")) {
            saveButton.click();
        }
    }
});

window.promotionUi = {
    async copyText(text) {
        if (navigator.clipboard?.writeText) {
            try {
                await navigator.clipboard.writeText(text);
                return true;
            } catch {
                // The fallback also works on insecure intranet origins.
            }
        }

        const active = document.activeElement;
        const field = document.createElement("textarea");
        field.value = text;
        field.readOnly = true;
        field.tabIndex = -1;
        field.className = "promo-clipboard-field";
        document.body.appendChild(field);
        field.select();
        try {
            return document.execCommand("copy");
        } catch {
            return false;
        } finally {
            field.remove();
            active?.focus({ preventScroll: true });
        }
    }
};
