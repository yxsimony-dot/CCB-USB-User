(request) => {
    const key = '__usbWebLauncherPsbcDetailQueryV1';
    let state = document[key];
    const reply = status => ({ status, accountCount: state?.accounts?.length || 0 });
    const restoreScroll = () => {
        for (const entry of state?.scroll || []) {
            if (entry.element.isConnected) {
                entry.element.scrollTop = entry.top;
                entry.element.scrollLeft = entry.left;
            }
        }
        if (state) state.scroll = null;
    };
    const detach = () => {
        if (state?.axios && state.axios.post === state.observer) state.axios.post = state.originalPost;
    };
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
    const all = (root, selector) => Array.from(root.querySelectorAll(selector)).filter(visible);
    const format = value => value.slice(0, 4) + '-' + value.slice(4, 6) + '-' + value.slice(6, 8);
    const validDate = value => {
        if (!/^\d{8}$/.test(value || '')) return false;
        const date = new Date(format(value) + 'T12:00:00');
        return Number.isFinite(date.getTime()) &&
            date.getFullYear() === Number(value.slice(0, 4)) &&
            date.getMonth() + 1 === Number(value.slice(4, 6)) &&
            date.getDate() === Number(value.slice(6, 8));
    };
    try {
        const url = new URL(location.href);
        if (window !== window.top || url.origin !== 'https://corpebank.psbc.com' ||
            url.username || url.password || url.pathname !== '/' || url.search)
            return reply('unsupported');
        if (request.operation === 'dispose') {
            if (state?.runId === request.runId) {
                detach();
                restoreScroll();
                delete document[key];
            }
            return { status: 'disposed', accountCount: 0 };
        }
        if (!request.runId || !Number.isFinite(request.expiresAt) || request.expiresAt < Date.now() ||
            (state && state.runId !== request.runId)) return reply('failed');
        if (url.hash !== '#/eBank/AccManage/AccQ/DetailedQ' ||
            all(document, '#pane-ukeyLogin').length) return reply('unsupported');
        if (!validDate(request.startDate) || !validDate(request.endDate) ||
            request.startDate > request.endDate) return reply('date-rejected');
        if (state && (state.start !== request.startDate || state.end !== request.endDate))
            return reply('failed');
        if (all(document, '.el-message--error,.el-message-box__wrapper,.el-dialog__wrapper').length)
            return reply('bank-error');
        if (all(document, '.el-loading-mask').length) return reply('waiting');

        const selects = all(document, '.d2-theme-container-main .account-xyy .el-select.zh-searchinpNew');
        if (selects.length !== 1) return reply(selects.length ? 'failed' : 'waiting');
        const select = selects[0].__vue__;
        if (select?.$options?.name !== 'ElSelect' || typeof select.$emit !== 'function')
            return reply('failed');
        let vm = select;
        while (vm && !(Array.isArray(vm.accountList) && vm.form && typeof vm.changeAccno === 'function'))
            vm = vm.$parent;
        if (!vm || !visible(vm.$el) || !vm.$el.contains(selects[0]) ||
            typeof vm.search !== 'function') return reply('failed');
        if (state && (vm !== state.vm || select !== state.select)) return reply('failed');
        const accounts = vm.accountList.map(item => item?.AccountNo);
        if (accounts.some(value => typeof value !== 'string' || !value) ||
            new Set(accounts).size !== accounts.length) return reply('failed');
        if (state && (accounts.length !== state.accounts.length ||
            accounts.some((value, index) => value !== state.accounts[index]))) return reply('failed');
        // Vue child updates can replace a shared root's __vue__ with ElFormItem/ElInput.
        // Resolve only ancestors owning that same DOM root, within this detail page.
        const owner = (element, matches) => {
            const seen = new Set();
            for (let component = element.__vue__; component && component !== vm &&
                !seen.has(component) && seen.size < 32; component = component.$parent) {
                seen.add(component);
                if (component.$el === element && matches(component)) return component;
            }
            return null;
        };
        const belongsTo = (component, ancestor) => {
            const seen = new Set();
            for (; component && component !== vm && !seen.has(component) &&
                seen.size < 32; component = component.$parent) {
                if (component === ancestor) return true;
                seen.add(component);
            }
            return false;
        };
        const ranges = all(vm.$el, '.date-type-xyy .dataControl-xyy.daterange-xyy');
        if (ranges.length !== 1)
            return reply(ranges.length ? 'date-container-ambiguous' :
                vm.fastDateInitHandled ? 'date-container-missing' : 'waiting');
        const dateControl = owner(ranges[0], component => component.$options?.name === 'dateControl' &&
            component.form && typeof component.changeDate === 'function');
        if (!dateControl) return reply('date-owner-unavailable');
        const pickerElements = all(ranges[0], '.el-date-editor');
        if (pickerElements.length !== 2) return reply('date-picker-count');
        const pickers = pickerElements.map(element => owner(element, component =>
            component.$options?.name === 'ElDatePicker' && component.type === 'date' &&
            typeof component.$emit === 'function' && belongsTo(component, dateControl)));
        if (pickers.some(picker => !picker)) return reply('date-picker-owner-unavailable');
        if (state && dateControl !== state.dateControl) return reply('date-control-changed');
        const buttons = all(vm.$el, '.zh-btnarr button')
            .filter(button => button.textContent.replace(/\s/g, '') === '\u67e5\u8be2');
        if (buttons.length !== 1 || !enabled(selects[0])) return reply('failed');
        const button = buttons[0];

        if (request.operation === 'prepare') {
            if (state) return reply('accounts-ready');
            if (!accounts.length) return reply(Array.isArray(vm.AccountList) ? 'no-accounts' : 'waiting');
            // The rendered dateControlRange also loads the allowed year range asynchronously.
            if (!vm.AccountNo || vm.form.AcNo !== vm.info?.AcNo || !vm.fastDateInitHandled ||
                !dateControl.form.serverTime ||
                (String(vm.damigFlagCd) === '1' && !(Number(dateControl.YearDays) > 0)) ||
                !enabled(button) || !vm.form.CurrCode)
                return reply('waiting');
            state = document[key] = { runId: request.runId, vm, select, dateControl, accounts,
                start: request.startDate, end: request.endDate, next: 0, phase: 'select' };
            return reply('accounts-ready');
        }
        if (!['query-account', 'prepare-empty-screenshot', 'validate-empty-screenshot', 'empty-saved']
            .includes(request.operation) || !state || !Number.isInteger(request.accountIndex))
            return reply('failed');
        const index = request.accountIndex;
        if (index < 0 || index >= state.accounts.length) return reply('failed');
        if (index === state.next - 1) return reply('query-complete');
        if (index !== state.next) return reply('failed');
        const account = state.accounts[index];
        const start = format(state.start), end = format(state.end);
        const inputs = all(ranges[0], 'input');
        const selected = () => vm.AccountNo === account && vm.form.AcNo === account && select.value === account;
        const datesMatch = () => vm.form.time?.[0] === state.start && vm.form.time?.[1] === state.end &&
            dateControl.form.startTime === start && dateControl.form.endTime === end &&
            pickers[0].value === start && pickers[1].value === end &&
            inputs.length === 2 && inputs[0].value === start && inputs[1].value === end;
        const advance = () => {
            detach();
            restoreScroll();
            state.next++;
            state.phase = 'select';
            state.accountLoaded = false;
            state.accountFailed = false;
            state.previousResult = null;
            state.response = null;
            state.identity = null;
            state.ticket = null;
            return reply('query-complete');
        };
        const emitDate = (index, value) => {
            const picker = pickers[index];
            if (!enabled(picker.$el) || picker.pickerOptions?.disabledDate?.(new Date(value + 'T12:00:00')))
                return false;
            picker.$emit('input', value);
            return true;
        };
        const changeDate = index => {
            state.dateLoaded = false;
            state.dateFailed = false;
            // $emit does not return the listener's promise. Await the actual bank handler,
            // which calculates the month range and may clamp the end date before emitting.
            const pending = dateControl.changeDate(index);
            if (!pending || typeof pending.then !== 'function') return reply('date-handler-unavailable');
            pending.then(() => { state.dateLoaded = true; }, () => { state.dateFailed = true; });
            return reply('waiting');
        };
        if (state.phase === 'select') {
            state.phase = 'account-change';
            // Use the rendered select's v-model and the bank's change handler exactly once.
            // Its promise includes account migration/currency loading, unlike a DOM paint.
            select.$emit('input', account);
            return reply('waiting');
        }
        if (state.phase === 'account-change') {
            if (!selected()) return reply('waiting');
            state.phase = 'account-loading';
            const pending = vm.changeAccno();
            if (!pending || typeof pending.then !== 'function') return reply('failed');
            pending.then(() => { state.accountLoaded = true; }, () => { state.accountFailed = true; });
            return reply('waiting');
        }
        if (!selected()) return reply('failed');
        if (state.phase === 'account-loading') {
            if (state.accountFailed) return reply('bank-error');
            if (!state.accountLoaded) return reply('waiting');
            if (String(vm.damigFlagCd) === '1' && !vm.form.CurrCode) {
                // The bank clears currency after switching accounts. Only choose an unambiguous currency.
                const currencies = vm.CurrCodeList;
                if (!Array.isArray(currencies) || currencies.length !== 1) return reply('currency-required');
                const currencySelects = all(vm.$el, '.el-form-item').filter(item =>
                    item.querySelector('.el-form-item__label')?.textContent.replace(/[\s:\uff1a*]/g, '') === '\u5e01\u79cd')
                    .flatMap(item => all(item, '.el-select'));
                if (currencySelects.length !== 1 || !enabled(currencySelects[0]) ||
                    currencySelects[0].__vue__?.$options?.name !== 'ElSelect') return reply('failed');
                currencySelects[0].__vue__.$emit('input', currencies[0].value);
            }
            state.phase = 'start-input';
            return reply('waiting');
        }
        if (state.phase === 'start-input') {
            state.phase = 'start-change';
            return reply(emitDate(0, start) ? 'waiting' : 'date-rejected');
        }
        if (state.phase === 'start-change') {
            if (pickers[0].value !== start) return reply('date-rejected');
            state.phase = 'start-loading';
            return changeDate(1);
        }
        if (state.phase === 'start-loading') {
            if (state.dateFailed) return reply('bank-error');
            if (!state.dateLoaded) return reply('waiting');
            state.phase = 'end-input';
            return reply('waiting');
        }
        if (state.phase === 'end-input') {
            state.phase = 'end-change';
            return reply(emitDate(1, end) ? 'waiting' : 'date-rejected');
        }
        if (state.phase === 'end-change') {
            if (pickers[1].value !== end) return reply('date-rejected');
            state.phase = 'end-loading';
            return changeDate(2);
        }
        if (state.phase === 'end-loading') {
            if (state.dateFailed) return reply('bank-error');
            if (!state.dateLoaded) return reply('waiting');
            state.phase = 'submit';
            return reply('waiting');
        }
        if (!datesMatch()) return reply('date-rejected');
        if (vm.form.QueryType !== '1' || vm.form.dateType !== '1' || !vm.form.CurrCode)
            return reply('failed');
        if (all(vm.$el, '.el-form-item__error').length) return reply('bank-error');
        if (state.phase === 'submit') {
            if (!enabled(button) || !vm.validate || !dateControl.form.validate) return reply('waiting');
            if (typeof vm.$axios?.post !== 'function') return reply('failed');
            state.phase = 'result';
            state.previousResult = vm.tableData1;
            state.response = null;
            state.requestSeen = false;
            state.axios = vm.$axios;
            state.originalPost = state.axios.post;
            const active = state;
            const ticket = state.ticket = {};
            // Observe the bank's own request without issuing requests or changing its promise.
            state.observer = function (url, data, ...rest) {
                const detail = typeof url === 'string' &&
                    /^\/eweb\/(AMSortDetailQry|XAccTxDtlOutlQry)\.do$/.test(url);
                const matches = detail && data &&
                    (data.AcNo ?? data.AcctNo) === account &&
                    (data.BeginDate ?? data.BgnDate) === active.start && data.EndDate === active.end &&
                    String(data.CurrentPage ?? data.Current ?? '1') === '1';
                if (detail && (!matches || active.requestSeen)) active.response = 'error';
                if (matches) active.requestSeen = true;
                const pending = active.originalPost.call(this, url, data, ...rest);
                if (matches) pending.then(result => {
                    if (document[key] !== active || active.ticket !== ticket || active.response === 'error') return;
                    const code = result?._RejCode;
                    const total = result?.TotCount ?? result?.Total;
                    const zero = (total === 0 || total === '0') &&
                        (result.List == null || (Array.isArray(result.List) && result.List.length === 0));
                    active.response = (typeof code === 'string' && code.includes('Y1400199DC000007')) ||
                        (code === '00000000' && zero) ? 'empty' :
                        code === '00000000' ? 'data' : 'error';
                }, () => {
                    if (document[key] === active && active.ticket === ticket) active.response = 'error';
                });
                return pending;
            };
            state.axios.post = state.observer;
            button.click();
            return reply('waiting');
        }
        if (state.response === 'error') return reply('bank-error');
        if (state.phase === 'result' || state.phase === 'empty') {
            if (state.response === 'empty') {
                const panels = all(vm.$el, '.nodata').filter(element =>
                    element.textContent.replace(/\s/g, '').includes('\u67e5\u8be2\u8303\u56f4\u5185\uff0c\u65e0\u7b26\u5408\u6761\u4ef6\u7684\u8bb0\u5f55'));
                if (!vm.clickSearchBtn || Number(vm.flag) !== 0 || panels.length !== 1)
                    return reply(state.phase === 'empty' ? 'failed' : 'waiting');
                if (vm.loadBgnDate !== state.start || vm.loadEndDate !== state.end)
                    return reply('failed');
                const company = vm.accountList[index]?.AccountName;
                if (typeof company !== 'string' || !company.trim() || !/^\d{4}$/.test(account.slice(-4)) ||
                    vm.info?.AcNo !== account || vm.info?.AcName !== company) return reply('failed');
                if (state.identity && state.identity.companyName !== company) return reply('failed');
                state.identity = { companyName: company, accountLast4: account.slice(-4) };
                state.phase = 'empty';
                if (request.operation === 'empty-saved') return advance();
                if (request.operation === 'prepare-empty-screenshot') {
                    if (!state.scroll) {
                        state.scroll = [];
                        for (let element = selects[0]; element; element = element.parentElement)
                            state.scroll.push({ element, top: element.scrollTop, left: element.scrollLeft });
                    }
                    for (const entry of state.scroll) {
                        entry.element.scrollTop = 0;
                        entry.element.scrollLeft = 0;
                    }
                    return reply('screenshot-positioned');
                }
                if (request.operation === 'validate-empty-screenshot') {
                    const fits = element => {
                        const rect = element.getBoundingClientRect();
                        if (rect.width <= 0 || rect.height <= 0 || rect.left < 0 || rect.top < 0 ||
                            rect.right > innerWidth || rect.bottom > innerHeight) return false;
                        for (let parent = element.parentElement; parent; parent = parent.parentElement) {
                            const style = getComputedStyle(parent), bounds = parent.getBoundingClientRect();
                            if (/(auto|scroll|hidden|clip)/.test(style.overflowY) &&
                                (rect.top < bounds.top || rect.bottom > bounds.bottom)) return false;
                            if (/(auto|scroll|hidden|clip)/.test(style.overflowX) &&
                                (rect.left < bounds.left || rect.right > bounds.right)) return false;
                        }
                        return [0.15, 0.5, 0.85].every(ratio => {
                            const top = document.elementFromPoint(rect.left + rect.width * ratio,
                                rect.top + rect.height * 0.5);
                            return top && (element.contains(top) || top.contains(element));
                        });
                    };
                    if (![selects[0], ranges[0], panels[0]].every(fits)) return reply('screenshot-too-large');
                    return { ...reply('screenshot-ready'), ...state.identity };
                }
                return { ...reply('query-empty'), ...state.identity };
            }
            if (request.operation !== 'query-account') return reply('failed');
            // Only a successful response replaces tableData1, including an empty result.
            // Old rows and the "no data" message also survive errors, so they are not proof.
            if (vm.tableData1 === state.previousResult || !vm.clickSearchBtn) return reply('waiting');
            if (vm.downAccountNo !== account || vm.loadBgnDate !== state.start || vm.loadEndDate !== state.end)
                return reply('failed');
            return advance();
        }
        return reply('failed');
    } catch {
        return reply('failed');
    }
}
