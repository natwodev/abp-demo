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

// Đang gõ dở: ô chữ/số đang focus đã nhận phím gõ từ lúc vào ô. Đơn hàng bán tính lại theo từng phím, nên hộp chọn quà
// chỉ tự bật khi không gõ dở (vừa Tab sang ô mới mà chưa gõ thì vẫn bật); rời ô đó là hết «gõ dở».
(() => {
    const notTyped = ["button", "checkbox", "color", "file", "hidden", "image", "radio", "range", "reset", "submit"];
    const typable = field => (field instanceof HTMLTextAreaElement ||
        (field instanceof HTMLInputElement && !notTyped.includes(field.type))) && !field.closest(".modal");
    let typed = null;
    document.addEventListener("input", event => {
        if (typable(event.target)) {
            typed = event.target;
        }
    }, true);
    document.addEventListener("focusout", event => {
        if (event.target === typed) {
            typed = null;
        }
    }, true);
    window.promotionUi.isTyping = () => typed !== null && document.activeElement === typed && typed.isConnected;
})();

// Khung giải thích (PromoHint.razor): mỗi lần chuột / focus đi vào một ô, đặt khung phía dưới; phía dưới không đủ
// chỗ trong màn hình mà phía trên đủ thì lật lên trên. Esc ẩn khung đang hiện cho tới khi rời ô rồi vào lại.
(() => {
    const place = event => {
        const host = event.target instanceof Element ? event.target.closest(".promo-hint-host") : null;
        const hint = host?.querySelector(":scope > .promo-hint");
        if (!hint || host.contains(event.relatedTarget)) {
            return;
        }
        host.classList.remove("promo-hint-up", "promo-hint-dismissed");
        const below = hint.getBoundingClientRect();
        const above = host.getBoundingClientRect().top - below.height - 8;
        if (below.bottom > window.innerHeight - 8 && above > 0) {
            host.classList.add("promo-hint-up");
        }
    };
    document.addEventListener("mouseover", place);
    document.addEventListener("focusin", place);
    document.addEventListener("keydown", event => {
        if (event.key === "Escape") {
            document.querySelectorAll(".promo-hint-host:hover, .promo-hint-host:focus-within")
                .forEach(host => host.classList.add("promo-hint-dismissed"));
        }
    });
})();
