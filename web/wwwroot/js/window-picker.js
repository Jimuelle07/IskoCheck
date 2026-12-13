(() => {
    const initializePicker = (picker) => {
        const offices = Array.from(picker.querySelectorAll("[data-picker-office]"));
        if (offices.length === 0) return;
        const removeGlyph = picker.querySelector("template[data-picker-remove]").content;

        const officeSelect = document.createElement("select");
        officeSelect.className = "form-select";
        officeSelect.style.minHeight = "44px";
        officeSelect.setAttribute("aria-label", "Office");

        const officeOptions = offices.map((office, index) => {
            const option = document.createElement("option");
            option.value = String(index);
            option.textContent = office.dataset.officeName;
            officeSelect.append(option);
            return option;
        });

        const officeLabel = document.createElement("label");
        officeLabel.className = "form-label";
        officeLabel.textContent = "Office";
        const selectId = `window-picker-office-${Math.random().toString(36).slice(2)}`;
        officeSelect.id = selectId;
        officeLabel.htmlFor = selectId;

        const controls = document.createElement("div");
        controls.className = "mb-3";
        controls.append(officeLabel, officeSelect);

        const summary = document.createElement("div");
        summary.className = "mb-3";
        const summaryHeading = document.createElement("div");
        summaryHeading.className = "fw-semibold small mb-2";
        summaryHeading.setAttribute("aria-live", "polite");
        summary.append(summaryHeading);
        const chips = document.createElement("div");
        chips.className = "d-flex flex-wrap gap-2";
        summary.append(chips);

        picker.insertBefore(summary, picker.querySelector("[data-picker-office]"));
        picker.insertBefore(controls, summary);

        const checkedBoxes = () => offices.flatMap((office) =>
            Array.from(office.querySelectorAll('input[type="checkbox"][name="WindowIds"]'))
                .filter((checkbox) => checkbox.checked)
                .map((checkbox) => ({ office, checkbox })));

        const update = () => {
            const selected = checkedBoxes();
            offices.forEach((office, index) => {
                office.hidden = index !== Number(officeSelect.value);
                const count = office.querySelectorAll('input[type="checkbox"][name="WindowIds"]:checked').length;
                officeOptions[index].textContent = `${office.dataset.officeName}${count ? ` (${count} selected)` : ""}`;
            });
            summaryHeading.textContent = `Selected windows (${selected.length})`;
            chips.replaceChildren();
            if (selected.length === 0) {
                const empty = document.createElement("span");
                empty.className = "text-muted small";
                empty.textContent = "None selected yet";
                chips.append(empty);
                return;
            }
            selected.forEach(({ office, checkbox }) => {
                const label = checkbox.closest("label");
                const name = label.querySelector(".text-break");
                const windowName = Array.from(name.childNodes)
                    .filter((node) => node.nodeType === Node.TEXT_NODE)
                    .map((node) => node.textContent.trim())
                    .filter(Boolean)
                    .join(" ");
                const inactive = name.querySelector(".badge");
                const button = document.createElement("button");
                button.type = "button";
                button.className = "btn btn-outline-brand btn-sm d-inline-flex align-items-center gap-1";
                button.style.minHeight = "44px";
                button.setAttribute("aria-label", `Remove ${windowName} (${office.dataset.officeName})`);
                button.append(document.createTextNode(`${office.dataset.officeName} — ${windowName}`));
                if (inactive) {
                    const badge = document.createElement("span");
                    badge.className = inactive.className;
                    badge.textContent = inactive.textContent;
                    button.append(" ", badge);
                }
                button.append(removeGlyph.cloneNode(true));
                // Rebuilding the chips removes this button, so hand focus to its neighbour.
                button.addEventListener("click", () => {
                    const position = Array.from(chips.children).indexOf(button);
                    checkbox.checked = false;
                    update();
                    const remaining = chips.querySelectorAll("button");
                    (remaining[Math.min(position, remaining.length - 1)] ?? officeSelect).focus();
                });
                chips.append(button);
            });
        };

        const initial = offices.findIndex((office) =>
            office.querySelector('input[type="checkbox"][name="WindowIds"]:checked'));
        officeSelect.value = String(initial < 0 ? 0 : initial);
        officeSelect.addEventListener("change", update);
        picker.addEventListener("change", (event) => {
            if (event.target.matches('input[type="checkbox"][name="WindowIds"]')) update();
        });
        update();
    };

    document.addEventListener("DOMContentLoaded", () => {
        document.querySelectorAll("[data-window-picker]").forEach(initializePicker);
    });
})();
