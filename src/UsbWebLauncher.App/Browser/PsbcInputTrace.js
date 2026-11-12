function (operation) {
    'use strict';
    const slot = '__usbLauncherPsbcInputTrace';
    function allowed() {
        const u = new URL(location.href);
        return window === window.top && u.protocol === 'https:' &&
            u.hostname === 'corpebank.psbc.com' && (!u.port || u.port === '443') &&
            !u.username && !u.password && u.pathname === '/' && !u.search &&
            (u.hash === '#/login' || u.hash === '#/login?tab=ukeyLogin');
    }
    if (operation === 'stop' || !allowed()) {
        if (window[slot]) window[slot].stop();
        return [];
    }
    if (operation !== 'drain') return [];
    if (!window[slot]) {
        const started = performance.now();
        let closed = false, total = 0, previous = '';
        const bit = value => value === 0 || value === 1 ? value : -1;
        function sample() {
            const targets = document.querySelectorAll('#ukeyLogin_div');
            const masks = document.querySelectorAll('#ukeyLogin_input');
            const target = targets.length === 1 ? targets[0] : null;
            const mask = masks.length === 1 ? masks[0] : null;
            const fieldState = targets.length > 1 || masks.length > 1 ? 'ambiguous' :
                target && mask && target.contains(mask) ? 'present' : 'missing';
            let maskState = 'unavailable';
            if (fieldState === 'present') {
                // Only a category leaves this function, never length or per-key changes.
                const text = mask.textContent || '';
                maskState = text.length > 64 || !/^[\u25cf*]*$/.test(text) ? 'invalid' :
                    text.length === 0 ? 'empty' : 'nonempty';
            }
            const busy = fieldState === 'present' ? target.getAttribute('isbusy') : null;
            return { fieldState, maskState, documentFocused: document.hasFocus(),
                fieldFocused: fieldState === 'present' &&
                    (target === document.activeElement || target.contains(document.activeElement)),
                connected: bit(window.g_input_connectFlag),
                stopped: bit(window.g_stopSendRequest),
                busy: busy === '0' ? 0 : busy === '1' ? 1 : -1 };
        }
        function routeChanged() { if (!allowed()) stop(); }
        function stop() {
            if (closed) return;
            closed = true;
            window.removeEventListener('hashchange', routeChanged);
            window.removeEventListener('pagehide', stop);
            window.clearTimeout(expiry);
        }
        window.addEventListener('hashchange', routeChanged);
        window.addEventListener('pagehide', stop);
        const expiry = window.setTimeout(stop, 600000);
        window[slot] = { stop, drain() {
            if (closed || total >= 1024) return [];
            if (!allowed() || performance.now() - started >= 600000) { stop(); return []; }
            const item = sample();
            const state = JSON.stringify(item);
            if (state === previous) return [];
            previous = state;
            total++;
            return [item];
        } };
    }
    return window[slot].drain();
}
