(() => {
    const search = document.getElementById('office-search');
    if (search) {
        const rows = document.querySelectorAll('[data-office-search]');
        const empty = document.getElementById('office-empty');
        search.addEventListener('input', () => {
            const query = search.value.trim().toLocaleLowerCase();
            let visible = 0;
            for (const row of rows) {
                row.hidden = !row.dataset.officeSearch.toLocaleLowerCase().includes(query);
                if (!row.hidden) visible++;
            }
            empty.hidden = visible !== 0;
        });
    }

    document.querySelectorAll('[data-character-count-for]').forEach(counter => {
        const input = document.getElementById(counter.dataset.characterCountFor);
        const warning = document.querySelector(`[data-character-warning-for="${counter.dataset.characterCountFor}"]`);
        const limit = Number(input.maxLength);
        const update = () => {
            const length = input.value.length;
            counter.textContent = `${length}/${limit}`;
            warning.textContent = length >= limit - 20
                ? 'You are near the 140-character limit.'
                : '';
        };
        input.addEventListener('input', update);
        update();
    });

    document.querySelectorAll('[data-bulk-status-form="true"]').forEach(form => {
        form.addEventListener('submit', event => {
            const count = Number(form.dataset.confirmWindowCount);
            const noun = count === 1 ? 'window' : 'windows';
            if (!window.confirm(`Post the same status to all ${count} ${noun} in ${form.dataset.confirmOffice}?`)) {
                event.preventDefault();
            }
        });
    });
})();
