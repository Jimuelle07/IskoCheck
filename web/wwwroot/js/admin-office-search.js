(() => {
    const search = document.getElementById('office-search');
    if (!search) return;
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
})();
