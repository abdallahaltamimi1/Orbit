// Keep the GET form usable without script. Choices are scoped to the visible result page.
(() => {
    const form = document.querySelector('.hire-filters');
    if (!form) return;
    const cards = Array.from(document.querySelectorAll('.hire-post'));
    const choices = {};
    function enhance(input, options) {
        const select = document.createElement('select');
        const label = input.labels[0];
        const back = document.createElement('button');
        const other = '__orbit_custom__';
        select.id = input.id + '-choices';
        select.className = 'o-select';
        select.add(new Option(form.dataset.any, ''));
        back.type = 'button';
        back.className = 'hire-back';
        back.textContent = form.dataset.choices;
        input.after(select, back);
        const add = value => {
            if (!value || value === other || (input.maxLength > 0 && value.length > input.maxLength)) return;
            if (![...select.options].some(o => o.value === value)) {
                select.add(new Option(value, value), select.querySelector('[data-custom]'));
            }
        };
        [...new Set(options)].forEach(add);
        add(input.value);
        const option = new Option(form.dataset.other, other);
        option.dataset.custom = '';
        select.add(option);
        function useText(on) {
            input.hidden = back.hidden = !on;
            select.hidden = on;
            label.htmlFor = on ? input.id : select.id;
            if (!on) { add(input.value); select.value = input.value; }
        }
        select.addEventListener('change', () => {
            if (select.value === other) {
                useText(true);
                input.focus();
                input.select();
            } else input.value = select.value;
        });
        back.addEventListener('click', () => {
            if (!input.reportValidity()) return;
            useText(false);
            select.focus();
        });
        useText(input.value === other);
        return add;
    }
    for (const field of ['subject', 'location', 'grade', 'maxExperience']) {
        const values = field === 'maxExperience'
            ? Array.from({length:61}, (_,n) => String(n))
            : cards.map(card => card.dataset[field]).filter(Boolean).sort((a,b) => a.localeCompare(b));
        choices[field] = enhance(form.elements.namedItem(field), values);
    }
    form.querySelector('[data-help]').hidden = false;

    // Only the authorized detail view has school identity, grades and minimum experience.
    // Limit work to nearby results and never reinsert fetched markup, scripts or form data.
    async function fill(card) {
        const link = card.querySelector('.hire-title');
        const url = new URL(link.href);
        if (url.origin !== location.origin) return;
        const response = await fetch(url, {
            headers: { 'X-Orbit-View': 'vacancy-card' }, redirect: 'error', signal: AbortSignal.timeout?.(10000)
        });
        if (!response.ok) return;
        const doc = new DOMParser().parseFromString(await response.text(), 'text/html');
        const facts = doc.querySelector('[data-vacancy]')?.dataset;
        if (!facts || facts.vacancy !== url.searchParams.get('id')) return;
        const meta = card.querySelector('.hire-meta');
        function append(value) {
            const li = document.createElement('li');
            li.textContent = value;
            meta.append(li);
        }
        if (facts.experience) append(facts.experience);
        if (facts.grades) {
            append(facts.gradeLabel + ' ' + facts.grades);
            choices.grade(facts.grades);
        }
        if (/^\/schools\/[0-9a-f-]{36}\/logo$/i.test(facts.logo)) {
            const image = new Image();
            image.alt = '';
            image.onload = () => card.querySelector('.hire-mark').replaceChildren(image);
            image.src = facts.logo;
        }
        card.dataset.ready = 'true';
    }
    const queue = [];
    let active = 0;
    function run() {
        while (active < 2 && queue.length) {
            const card = queue.shift();
            active++;
            fill(card).catch(() => { card.dataset.ready = 'unavailable'; })
                .finally(() => { active--; run(); });
        }
    }
    if ('IntersectionObserver' in window) {
        const observer = new IntersectionObserver(entries => {
            for (const entry of entries) {
                if (!entry.isIntersecting) continue;
                observer.unobserve(entry.target);
                queue.push(entry.target);
            }
            run();
        }, {rootMargin:'240px'});
        cards.forEach(card => observer.observe(card));
    } else {
        queue.push(...cards);
        run();
    }
})();
