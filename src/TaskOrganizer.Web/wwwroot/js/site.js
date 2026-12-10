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
