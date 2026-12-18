// Press "/" anywhere outside a form field to jump to the quick-add box.
document.addEventListener('keydown', function (event) {
    if (event.key !== '/' || event.ctrlKey || event.metaKey || event.altKey) {
        return;
    }
    const tag = event.target.tagName;
    if (tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT' || event.target.isContentEditable) {
        return;
    }
    const quickTitle = document.getElementById('quick-title');
    if (quickTitle) {
        event.preventDefault();
        quickTitle.focus();
    }
});

// While a time entry is running, keep every time figure on the page current without reloading
// it, so nothing being typed is lost. The server says how often (0 means the clock is not running).
(function () {
    const bar = document.getElementById('capture-bar');
    const seconds = bar ? parseInt(bar.dataset.timeRefreshSeconds, 10) : 0;
    if (!seconds || seconds <= 0) {
        return;
    }

    const timer = setInterval(function () {
        fetch('/api/time/today', { headers: { 'Accept': 'application/json' } })
            .then(function (response) { return response.ok ? response.json() : null; })
            .then(function (time) {
                if (!time) {
                    return;
                }
                document.querySelectorAll('[data-live-time="today"]').forEach(function (el) { el.textContent = time.todayHours; });
                document.querySelectorAll('[data-live-time="week"]').forEach(function (el) { el.textContent = time.weekHours; });
                if (!time.running) {
                    clearInterval(timer);
                }
            })
            .catch(function () { /* The app may be restarting; try again next time. */ });
    }, seconds * 1000);
})();

// Buttons post their form in the background, then the window loads the resulting page the ordinary way.
// In Edge's installed-app window a navigating form post opens a new blank window; this avoids it everywhere.
// The server answers a background post with "204 + X-Redirect-To" instead of a redirect (BackgroundSubmit.cs).
(function () {
    // One click at a time: while a post is on its way and the page reloads, further clicks would be
    // lost in the reload, so the page shows it is busy and ignores them instead.
    let pending = false;

    document.addEventListener('submit', function (event) {
        const form = event.target;
        const submitter = event.submitter;
        const method = ((submitter && submitter.getAttribute('formmethod')) || form.getAttribute('method') || 'get').toLowerCase();
        if (method !== 'post' || form.hasAttribute('data-native-submit') || !window.fetch) {
            return;
        }

        event.preventDefault();
        if (pending) {
            return;
        }
        pending = true;
        document.body.classList.add('submitting');

        const action = submitter && submitter.hasAttribute('formaction') ? submitter.formAction : form.action;
        fetch(action, {
            method: 'POST',
            body: new FormData(form, submitter),
            credentials: 'same-origin',
            headers: { 'X-Fetch-Submit': '1' }
        }).then(function (response) {
            const target = response.headers.get('X-Redirect-To');
            if (target) {
                window.location.assign(target);
                return;
            }
            // The server answered with a page (for example a rejected edit shown again as typed): show it here.
            return response.text().then(function (html) {
                window.history.replaceState(null, '', response.url);
                document.open();
                document.write(html);
                document.close();
            });
        }).catch(function () {
            // Network trouble: fall back to an ordinary submit so the click is not lost.
            pending = false;
            document.body.classList.remove('submitting');
            form.setAttribute('data-native-submit', '');
            form.requestSubmit(submitter || undefined);
        });
    });
})();

// Appearance panel: theme, accent colour and compact density, remembered in this browser. The page
// head applies them on every load (window.taskOrganizerAppearance in _Layout); this only saves a
// change and applies it again.
(function () {
    const appearance = window.taskOrganizerAppearance;
    const panel = document.getElementById('appearance');
    if (!appearance || !panel) {
        return;
    }

    const keys = appearance.keys;
    const picker = document.getElementById('theme-picker');
    const accent = document.getElementById('accent-picker');
    const accentReset = document.getElementById('accent-reset');
    const compact = document.getElementById('compact-toggle');

    function save(key, value) {
        try {
            if (value === null) {
                localStorage.removeItem(key);
            } else {
                localStorage.setItem(key, value);
            }
        } catch (e) { }
        appearance.apply();
        showAccent();
    }

    // With no accent chosen, the colour box shows the theme's own main colour as a starting point.
    function showAccent() {
        const chosen = appearance.read(keys.accent);
        if (chosen) {
            accent.value = chosen;
            return;
        }
        const rgb = getComputedStyle(document.documentElement).getPropertyValue('--bs-primary-rgb').split(',').map(function (part) { return parseInt(part, 10); });
        if (rgb.length === 3 && rgb.every(function (part) { return !isNaN(part); })) {
            accent.value = '#' + rgb.map(function (part) { return part.toString(16).padStart(2, '0'); }).join('');
        }
    }

    picker.value = appearance.read(keys.theme) || 'classic';
    compact.checked = appearance.read(keys.density) === 'compact';
    showAccent();

    picker.addEventListener('change', function () { save(keys.theme, picker.value); });
    accent.addEventListener('input', function () { save(keys.accent, accent.value); });
    accentReset.addEventListener('click', function () { save(keys.accent, null); });
    compact.addEventListener('change', function () { save(keys.density, compact.checked ? 'compact' : null); });

    window.matchMedia('(prefers-color-scheme: dark)').addEventListener('change', function () { appearance.apply(); });

    // The panel closes when you click anywhere else, like a menu.
    document.addEventListener('click', function (event) {
        if (panel.open && !panel.contains(event.target)) {
            panel.open = false;
        }
    });
})();
