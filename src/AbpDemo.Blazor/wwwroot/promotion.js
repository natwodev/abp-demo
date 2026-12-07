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
