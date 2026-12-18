(() => {
    document.querySelectorAll('[data-character-count-for]').forEach(counter => {
        const input = document.getElementById(counter.dataset.characterCountFor);
        const warning = document.querySelector(`[data-character-warning-for="${counter.dataset.characterCountFor}"]`);
        const limit = Number(input.maxLength);
        const update = () => {
            const length = input.value.length;
            counter.textContent = `${length}/${limit}`;
            warning.textContent = length >= limit - 20
                ? warning.dataset.warningText
                : '';
        };
        input.addEventListener('input', update);
        update();
    });

    document.querySelectorAll('[data-bulk-status-form="true"]').forEach(form => {
        form.addEventListener('submit', event => {
            if (!window.confirm(form.dataset.confirmMessage)) {
                event.preventDefault();
            }
        });
    });
})();
