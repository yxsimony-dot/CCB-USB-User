(request) => {
    const key = '__usbWebLauncherPsbcExportNavigationV1';
    let stage = 'page';
    const reply = status => ({ status, stage });
    const homeRoute = '#/index';
    const detailsRoute = '#/eBank/AccManage/AccQ/DetailedQ';
    const receiptsRoute = '#/eBank/AccManage/ElectReceipt/ERetOrderPrint';
    const normalize = text => (text || '').replace(/\s/g, '');
    const visible = element => {
        if (!element?.isConnected || !element.getClientRects().length) return false;
        for (let node = element; node; node = node.parentElement) {
            const style = getComputedStyle(node);
            if (node.hidden || style.display === 'none' || ['hidden', 'collapse'].includes(style.visibility))
                return false;
        }
        return true;
    };
    const enabled = element => !element.disabled && !element.closest('[aria-disabled="true"],.is-disabled,[inert]');
    const title = element => {
        const span = Array.from(element.children).find(e => e.tagName === 'SPAN');
        // Recommendation badges remain in the DOM even when v-show hides them.
        return normalize(span
            ? Array.from(span.childNodes).filter(n => n.nodeType === 3).map(n => n.textContent).join('')
            : element.textContent);
    };
    const find = (root, selector, label) => Array.from(root.querySelectorAll(selector))
        .filter(e => visible(e) && title(e) === label);
    const inNavigationViewport = element => {
        const rect = element.getBoundingClientRect();
        let left = Math.max(0, rect.left), top = Math.max(0, rect.top);
        let right = Math.min(document.documentElement.clientWidth || window.innerWidth, rect.right);
        let bottom = Math.min(document.documentElement.clientHeight || window.innerHeight, rect.bottom);
        // Paginated menus keep off-page copies laid out, but clipped by their scroll container.
        for (let node = element.parentElement; node; node = node.parentElement) {
            const style = getComputedStyle(node);
            const clips = value => ['hidden', 'clip', 'scroll', 'auto'].includes(value);
            const clipX = clips(style.overflowX || style.overflow);
            const clipY = clips(style.overflowY || style.overflow);
            if (!clipX && !clipY) continue;
            const bounds = node.getBoundingClientRect();
            if (clipX) {
                left = Math.max(left, bounds.left);
                right = Math.min(right, bounds.right);
            }
            if (clipY) {
                top = Math.max(top, bounds.top);
                bottom = Math.min(bottom, bounds.bottom);
            }
        }
        return right > left && bottom > top;
    };
    const navItems = label => find(document, '.menu-header-div-new .ui-menu-item', label)
        .filter(inNavigationViewport);
    const contentReady = () => Array.from(document.querySelectorAll('.d2-theme-container-main')).some(visible) &&
        !Array.from(document.querySelectorAll('.el-loading-mask')).some(visible);
    try {
        const url = new URL(location.href);
        if (window !== window.top || url.origin !== 'https://corpebank.psbc.com' ||
            url.username || url.password || url.pathname !== '/' || url.search)
            return reply('unsupported');
        let state = document[key];
        if (request.operation === 'dispose') {
            if (state?.runId === request.runId) delete document[key];
            return reply('disposed');
        }
        if (!request.runId || !Number.isFinite(request.expiresAt) || request.expiresAt < Date.now())
            return reply('failed');
        if (!url.hash.startsWith('#/') || /^#\/login(?:[/?]|$)/i.test(url.hash) ||
            Array.from(document.querySelectorAll('#pane-ukeyLogin')).some(visible))
            return reply('unsupported');
        if (state && state.runId !== request.runId) return reply('failed');
        if (!state) {
            if (request.operation !== 'ensure-home') return reply('failed');
            state = document[key] = { runId: request.runId };
        }
        if (request.operation === 'ensure-home') {
            stage = 'home-menu';
            if (!state.homeClicked) {
                const homes = navItems('\u9996\u9875');
                if (homes.length > 1) return reply('ambiguous');
                if (!homes.length) return reply('waiting');
                if (!enabled(homes[0])) return reply('failed');
                // Consume before the bank handler runs, including when already on the home page.
                state.homeClicked = true;
                homes[0].click();
                return reply('waiting');
            }
            const homes = navItems('\u9996\u9875');
            if (homes.length > 1) return reply('ambiguous');
            if (location.hash !== homeRoute || homes.length !== 1 ||
                !homes[0].classList.contains('is-active') || !contentReady()) return reply('waiting');
            state.homeReady = true;
            return reply('home-ready');
        }
        const receipts = request.operation === 'open-receipts';
        if (!['open-details', 'open-receipts'].includes(request.operation) || !state.homeReady)
            return reply('failed');
        if (state.target && state.target !== request.operation) return reply('failed');
        state.target = request.operation;
        stage = 'target-page';
        if (state.detailsClicked)
            return reply(location.hash === (receipts ? receiptsRoute : detailsRoute) && contentReady()
                ? (receipts ? 'receipts-ready' : 'details-ready') : 'waiting');
        if (location.hash !== homeRoute) return reply('failed');
        stage = 'account-menu';
        const accounts = navItems('\u8d26\u6237\u7ba1\u7406');
        if (accounts.length > 1) return reply('ambiguous');
        if (!accounts.length) return reply('waiting');
        if (!enabled(accounts[0])) return reply('failed');
        if (!state.menuOpened || state.accountMenu !== accounts[0]) {
            state.menuOpened = true;
            state.accountMenu = accounts[0];
            // The bank opens this mega-menu on mouseenter; clicking its heading navigates elsewhere.
            accounts[0].dispatchEvent(new MouseEvent('mouseenter', { bubbles: false }));
            return reply('waiting');
        }
        stage = 'submenu';
        const panels = Array.from(document.querySelectorAll('.ui-submenu-popover-new.visible')).filter(visible);
        if (panels.length > 1) return reply('ambiguous');
        if (!panels.length) return reply('waiting');
        stage = 'query-group';
        const groups = find(panels[0], '.ui-submenu-up',
            receipts ? '\u7535\u5b50\u56de\u5355' : '\u8d26\u6237\u67e5\u8be2');
        if (groups.length > 1) return reply('ambiguous');
        if (!groups.length) return reply('waiting');
        stage = 'query-entry';
        const details = find(groups[0].parentElement, '.ui-submenu-item:not(.ui-submenu-up)',
            receipts ? '\u7535\u5b50\u56de\u5355\u6253\u5370' : '\u660e\u7ec6\u67e5\u8be2');
        if (details.length > 1) return reply('ambiguous');
        if (!details.length) return reply('waiting');
        if (!enabled(details[0])) return reply('failed');
        state.detailsClicked = true;
        details[0].click();
        return reply('waiting');
    } catch {
        return reply('failed');
    }
}
