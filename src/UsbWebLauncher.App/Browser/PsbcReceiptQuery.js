(request) => {
    const key = '__usbWebLauncherPsbcReceiptQueryV1';
    let state = document[key];
    let checkpoint = 'request';
    const reply = status => {
        const downloadOwned = request.operation === 'validate-pdf-download' &&
            state?.runId === request.runId && state?.start === request.startDate &&
            state?.end === request.endDate && state?.next === request.accountIndex &&
            !!state?.pdfUri && state.pdfUri === request.downloadUri;
        return { status, accountCount: state?.accounts?.length || 0, downloadOwned,
            downloadStage: ['download-pdf', 'validate-pdf-permission'].includes(request.operation) ? checkpoint : null,
            failureReason: downloadOwned && !['waiting', 'pdf-verified'].includes(status) ? checkpoint : null };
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
    const all = (root, selector) => Array.from(root.querySelectorAll(selector)).filter(visible);
    const enabled = element => !element.disabled && !element.closest('[aria-disabled="true"],.is-disabled,[inert]');
    const text = element => element.textContent.replace(/\s/g, '');
    const format = value => value.slice(0, 4) + '-' + value.slice(4, 6) + '-' + value.slice(6, 8);
    const detach = () => {
        if (state?.axios && state.axios.post === state.observer) state.axios.post = state.originalPost;
        if (state?.downloadObserver) document.removeEventListener('click', state.downloadObserver, true);
        if (state) state.downloadObserver = null;
    };
    try {
        const url = new URL(location.href);
        if (window !== window.top || url.origin !== 'https://corpebank.psbc.com' ||
            url.username || url.password || url.pathname !== '/' || url.search) return reply('unsupported');
        if (request.operation === 'dispose') {
            if (state?.runId === request.runId) { detach(); delete document[key]; }
            return { status: 'disposed', accountCount: 0 };
        }
        if (!request.runId || !Number.isFinite(request.expiresAt) || request.expiresAt < Date.now() ||
            (state && (state.runId !== request.runId || state.start !== request.startDate ||
                state.end !== request.endDate))) return reply('failed');
        if (request.operation === 'prepare') {
            if (state) return reply('accounts-ready');
            const source = document.__usbWebLauncherPsbcDetailQueryV1;
            if (!source || source.runId !== request.runId || source.start !== request.startDate ||
                source.end !== request.endDate || source.next !== source.accounts?.length ||
                !Array.isArray(source.savedAccounts) || !source.savedAccounts.length ||
                source.savedAccounts.some(entry => !source.accounts.includes(entry.account) ||
                    typeof entry.companyName !== 'string' || !entry.companyName.trim()) ||
                new Set(source.savedAccounts.map(entry => entry.account)).size !== source.savedAccounts.length)
                return reply('failed');
            // Full account numbers stay inside this document, never in host messages or filenames.
            state = document[key] = { runId: request.runId, start: source.start, end: source.end,
                accounts: source.savedAccounts.map(entry => ({ ...entry })), next: 0, phase: 'select' };
            return reply('accounts-ready');
        }
        if (!state || !Number.isInteger(request.accountIndex) || request.accountIndex < 0 ||
            request.accountIndex >= state.accounts.length) return reply('failed');
        checkpoint = 'page';
        if (url.hash !== '#/eBank/AccManage/ElectReceipt/ERetOrderPrint' ||
            all(document, '#pane-ukeyLogin').length) return reply('unsupported');
        if (!['query-account', 'empty-skipped', 'download-pdf', 'validate-pdf-download',
            'validate-pdf-permission', 'pdf-saved'].includes(request.operation)) return reply('failed');
        if (request.accountIndex === state.next - 1) return reply('query-complete');
        if (request.accountIndex !== state.next) return reply('failed');
        const dialogs = all(document, '.el-dialog__wrapper');
        if (all(document, '.el-message--error,.el-message-box__wrapper').length || dialogs.length > 1 ||
            dialogs.some(dialog => !['pdf-menu', 'pdf-confirm', 'pdf-download'].includes(state.phase) ||
                !state.vm?.$el.contains(dialog) || !dialog.querySelector('.download-dialog')))
            return reply('bank-error');
        checkpoint = 'loading';
        if (all(document, '.el-loading-mask').length) return reply('waiting');
        checkpoint = 'account-control';
        const selects = all(document, '.d2-theme-container-main .account-xyy .account-xyy-select');
        if (selects.length !== 1) return reply(selects.length ? 'failed' : 'waiting');
        const select = selects[0].__vue__;
        if (select?.$options?.name !== 'ElSelect' || !select.multiple ||
            typeof select.$emit !== 'function' || !enabled(selects[0])) return reply('failed');
        let vm = select;
        while (vm && !(Array.isArray(vm.AccountListAll) && vm.form &&
            typeof vm.itemCheckboxClick === 'function')) vm = vm.$parent;
        if (!vm || !visible(vm.$el) || !vm.$el.contains(selects[0]) ||
            typeof vm.search !== 'function' || typeof vm.handleCurrentChangeSelect !== 'function')
            return reply('failed');
        if (state.vm && (state.vm !== vm || state.select !== select)) return reply('failed');
        state.vm = vm;
        state.select = select;
        checkpoint = 'account';
        const { account, companyName } = state.accounts[state.next];
        const matches = vm.AccountListAll.filter(item => item.AccountNo === account);
        if (!vm.AccountListAll.length) return reply('waiting');
        if (matches.length !== 1 || matches[0].AccountName !== companyName) return reply('account-missing');
        const entry = matches[0];
        const identity = { companyName, accountLast4: account.slice(-4) };
        if (!/^\d{4}$/.test(identity.accountLast4)) return reply('failed');
        const selected = () => vm.form.selectedAccNoArray?.length === 1 &&
            vm.form.selectedAccNoArray[0] === account && select.value?.length === 1 &&
            select.value[0] === account && vm.info?.AcNo === account && vm.info.AcName === companyName &&
            vm.Currency && vm.Currency === entry.Currency && vm.selectedRelCustNo === entry.RelCustNo;
        const owner = (element, predicate) => {
            const seen = new Set();
            for (let component = element.__vue__; component && component !== vm &&
                !seen.has(component) && seen.size < 32; component = component.$parent) {
                seen.add(component);
                if (component.$el === element && predicate(component)) return component;
            }
            return null;
        };
        const belongsTo = (component, ancestor) => {
            const seen = new Set();
            for (; component && component !== vm && !seen.has(component) && seen.size < 32;
                component = component.$parent) {
                if (component === ancestor) return true;
                seen.add(component);
            }
            return false;
        };
        const ranges = all(vm.$el, '.date-type-xyy .dataControl-xyy');
        checkpoint = 'date-control';
        if (ranges.length !== 1) return reply(ranges.length ? 'failed' : 'waiting');
        const dates = owner(ranges[0], c => c.$options?.name === 'dateControl' &&
            c.form && typeof c.changeDate === 'function');
        if (!dates) return reply('failed');
        if (state.dates && state.dates !== dates) return reply('failed');
        state.dates = dates;
        const pickers = all(ranges[0], '.el-date-editor').map(element =>
            owner(element, c => c.$options?.name === 'ElDatePicker' && c.type === 'date' &&
                typeof c.$emit === 'function' && belongsTo(c, dates)));
        if (pickers.length !== 2 || pickers.some(picker => !picker)) return reply('failed');
        const start = format(state.start), end = format(state.end);
        // Quick-date radio buttons also contain inputs; only inspect each date picker.
        const inputs = pickers.map(picker => all(picker.$el, 'input'));
        const datesMatch = () => vm.time?.[0] === state.start && vm.time?.[1] === state.end &&
            dates.form.startTime === start && dates.form.endTime === end &&
            pickers[0].value === start && pickers[1].value === end &&
            inputs.every(group => group.length === 1) &&
            inputs[0][0].value === start && inputs[1][0].value === end &&
            vm.currentdata === end;
        const buttons = all(vm.$el, '.zh-btnarr button').filter(button => text(button) === '\u67e5\u8be2');
        if (buttons.length !== 1) return reply('failed');
        const button = buttons[0];
        // Never silently export only a pre-existing filtered/selected subset.
        const unfiltered = () => vm.form.dateType === '1' && vm.form.activeName === '0' &&
            !vm.mustfill && !vm.checked1 && !vm.checked2 && String(vm.fileterRadio) === '0' &&
            ['PrintVchrTpCd', 'PayCollectDest', 'OpsAcctNo', 'Summary', 'PaymentUse',
                'PartnerAccName', 'StartAmount', 'EndAmount'].every(name => !vm.form[name]);
        const filters = () => JSON.stringify([vm.Currency, vm.selectedRelCustNo, vm.damigFlagCd,
            vm.form.byOrder, vm.pagination.pageSize, vm.pagination.currentPage]);
        const advance = () => {
            detach();
            state.next++;
            state.phase = 'select';
            state.response = null;
            state.pdfUri = null;
            state.pdfVerified = false;
            state.downloadFailed = false;
            state.confirmAttempts = 0;
            state.sortAttempts = 0;
            state.confirmAccepted = false;
            state.ticket = null;
            return reply('query-complete');
        };
        if (state.phase === 'select') {
            if (!dates.form.serverTime || (String(vm.damigFlagCd) === '1' && !(Number(dates.YearDays) > 0)))
                return reply('waiting');
            if (!unfiltered()) return reply('failed');
            state.phase = 'clear';
            select.$emit('input', []);
            return reply('waiting');
        }
        if (state.phase === 'clear') {
            if (vm.form.selectedAccNoArray.length || select.value.length || vm.Currency || vm.selectedRelCustNo)
                return reply('waiting');
            const size = Number(vm.paginationSelect?.pageSize);
            if (!Number.isInteger(size) || size < 1) return reply('failed');
            vm.handleCurrentChangeSelect(Math.floor(vm.AccountListAll.indexOf(entry) / size) + 1);
            state.phase = 'account-click';
            return reply('waiting');
        }
        if (state.phase === 'account-click') {
            if (!vm.accountList.includes(entry) || vm.form.selectedAccNoArray.length) return reply('failed');
            state.phase = 'account-loading';
            // Bank's checkbox handler enforces account status and currency before selecting.
            vm.itemCheckboxClick(entry);
            return reply('waiting');
        }
        if (state.phase === 'account-loading') {
            if (!selected()) return reply('waiting');
            state.phase = 'start-input';
        }
        checkpoint = 'account-filters';
        if (!selected() || !unfiltered()) return reply('failed');
        if (state.phase === 'start-input' || state.phase === 'end-input') {
            const index = state.phase === 'start-input' ? 0 : 1, value = index ? end : start;
            if (!enabled(pickers[index].$el) ||
                pickers[index].pickerOptions?.disabledDate?.(new Date(value + 'T12:00:00')))
                return reply('date-rejected');
            pickers[index].$emit('input', value);
            state.phase = index ? 'end-change' : 'start-change';
            return reply('waiting');
        }
        if (state.phase === 'start-change' || state.phase === 'end-change') {
            const index = state.phase === 'start-change' ? 0 : 1;
            if (pickers[index].value !== (index ? end : start)) return reply('date-rejected');
            state.dateLoaded = false;
            state.dateFailed = false;
            state.phase = index ? 'end-loading' : 'start-loading';
            const active = state, pending = dates.changeDate(index + 1);
            if (!pending || typeof pending.then !== 'function') return reply('failed');
            pending.then(() => { active.dateLoaded = true; }, () => { active.dateFailed = true; });
            return reply('waiting');
        }
        if (state.phase === 'start-loading' || state.phase === 'end-loading') {
            if (state.dateFailed) return reply('bank-error');
            if (!state.dateLoaded) return reply('waiting');
            state.phase = state.phase === 'start-loading' ? 'end-input' : 'submit';
            return reply('waiting');
        }
        checkpoint = 'dates';
        if (!datesMatch()) return reply('date-rejected');
        if (all(vm.$el, '.el-form-item__error').length) return reply('bank-error');
        if (state.phase === 'submit') {
            if (!enabled(button) || !vm.validate || !dates.form.validate) return reply('waiting');
            if (typeof vm.$axios?.post !== 'function') return reply('failed');
            state.phase = 'result';
            state.previousRows = vm.tableData;
            state.response = null;
            state.requestSeen = false;
            state.axios = vm.$axios;
            state.originalPost = state.axios.post;
            const active = state, ticket = state.ticket = {};
            state.observer = function (url, data, ...rest) {
                const query = typeof url === 'string' && /^\/eweb\/ErcptPrintOutl(?:Macc)?\.do$/.test(url);
                const matches = query && data?.AcctNos?.length === 1 && data.AcctNos[0] === account &&
                    data.AcNo === account && data.BeginDate === active.start && data.EndDate === active.end &&
                    String(data.CurrentPage) === '1';
                if (query && (!matches || active.requestSeen)) active.response = 'error';
                if (matches) active.requestSeen = true;
                const pending = active.originalPost.call(this, url, data, ...rest);
                if (matches) pending.then(result => {
                    if (document[key] !== active || active.ticket !== ticket || active.response === 'error') return;
                    const code = result?._RejCode, total = Number(result?.Total);
                    active.total = total;
                    active.response = typeof code === 'string' && code.includes('Y1400199DC000007') ? 'empty' :
                        code !== '00000000' ? 'error' :
                        (result.Total === 0 || result.Total === '0') &&
                            (result.List == null || (Array.isArray(result.List) && !result.List.length))
                            ? 'empty' : Number.isInteger(total) && total > 0 &&
                                Array.isArray(result.List) && result.List.length > 0 ? 'data' : 'error';
                }, () => {
                    if (document[key] === active && active.ticket === ticket) active.response = 'error';
                });
                return pending;
            };
            state.axios.post = state.observer;
            button.click();
            state.filters = filters();
            return reply('waiting');
        }
        checkpoint = 'query-result';
        if (state.response === 'error') return reply('bank-error');
        if (filters() !== state.filters) return reply('failed');
        if (state.phase === 'result' || state.phase === 'empty') {
            if (!state.response || vm.tableData === state.previousRows || !vm.clickSearchBtn)
                return reply('waiting');
            if (state.response === 'empty') {
                if (Number(vm.tableDataStatus) !== 0 || !Array.isArray(vm.tableData) || vm.tableData.length ||
                    all(vm.$el, '.nodata').length !== 1) return reply('waiting');
                state.phase = 'empty';
                if (request.operation === 'empty-skipped') return advance();
                return { ...reply('query-empty'), ...identity };
            }
            if (request.operation !== 'query-account') return reply('failed');
            if (Number(vm.tableDataStatus) !== 1 || !Array.isArray(vm.tableData) || !vm.tableData.length)
                return reply('waiting');
            state.rows = vm.tableData;
            state.phase = 'data';
        }
        if (!['data', 'pdf-menu', 'pdf-confirm', 'pdf-download'].includes(state.phase) ||
            state.response !== 'data' || state.downloadFailed || vm.tableData !== state.rows ||
            Number(vm.tableDataStatus) !== 1 || Number(vm.pagination.Total) !== state.total ||
            vm.tableData.some(row => row.AcNo != null && row.AcNo !== account) ||
            !Array.isArray(vm.multipleSelection) || vm.multipleSelection.length) return reply('failed');
        if (state.total > 2000) return reply('pdf-limit');
        if (request.operation === 'query-account') return { ...reply('query-data'), ...identity };
        if (['validate-pdf-download', 'validate-pdf-permission', 'pdf-saved'].includes(request.operation)) {
            checkpoint = 'download-result';
            if (state.phase !== 'pdf-download' || vm.showDownloadDialog || !state.pdfUri || vm.typedownload !== 'PDF' ||
                vm.list !== state.downloadRows || vm.list.length !== state.total ||
                vm.list.some(row => row.AcNo != null && row.AcNo !== account) ||
                String(vm.sortFlag) !== '1' || String(vm.DownFlag) !== '2' ||
                (request.operation === 'validate-pdf-download' && request.downloadUri !== state.pdfUri) ||
                (request.operation === 'pdf-saved' && !state.pdfVerified)) return reply('failed');
            if (request.operation === 'validate-pdf-permission')
                return { ...reply('pdf-permission-ready'), ...identity };
            state.pdfVerified = true;
            return request.operation === 'pdf-saved' ? advance() : { ...reply('pdf-verified'), ...identity };
        }
        if (request.operation !== 'download-pdf') return reply('failed');
        if (state.phase === 'data') {
            checkpoint = 'download-menu';
            // downloadAll is throttled by the bank for ten seconds across accounts.
            if (Date.now() - (state.lastDownloadAt || 0) < 10500) return reply('waiting');
            const menus = all(vm.$el, '.zh-btnarr .print').filter(element =>
                all(element, 'button').some(button => text(button) === '\u4e0b\u8f7d' && enabled(button)));
            if (menus.length !== 1) return reply('failed');
            const items = Array.from(menus[0].querySelectorAll('ol.downdiv > li'))
                .filter(item => text(item) === 'PDF' && enabled(item));
            if (items.length !== 1 || vm.showDownloadDialog) return reply('failed');
            state.previousList = vm.list;
            state.phase = 'pdf-menu';
            state.lastDownloadAt = Date.now();
            items[0].click();
            return reply('waiting');
        }
        if (state.phase === 'pdf-menu' || state.phase === 'pdf-confirm') {
            checkpoint = 'download-dialog';
            if (!dialogs.length) return reply('waiting');
            if (!vm.showDownloadDialog || vm.typedownload !== 'PDF' || vm.list === state.previousList ||
                !Array.isArray(vm.list) || vm.list.length !== state.total ||
                vm.list.some(row => row.AcNo != null && row.AcNo !== account)) return reply('failed');
            if (String(vm.sortFlag) !== '1') {
                checkpoint = 'download-order';
                const radios = all(dialogs[0], '.download-dialog .el-radio').filter(element =>
                    text(element) === '\u6b63\u5e8f');
                if (radios.length !== 1 || !enabled(radios[0])) return reply('failed');
                if (Date.now() - (state.sortClickedAt || 0) < 1250) return reply('waiting');
                if ((state.sortAttempts || 0) >= 3) return reply('failed');
                const input = radios[0].querySelector('input[type="radio"]');
                if (input && !enabled(input)) return reply('failed');
                state.sortAttempts = (state.sortAttempts || 0) + 1;
                state.sortClickedAt = Date.now();
                state.phase = 'pdf-confirm';
                // Activate the native radio, then wait for Vue's model to acknowledge it.
                (input || radios[0]).click();
                return reply('waiting');
            }
            if (String(vm.DownFlag) !== '2') return reply('failed');
            state.downloadRows = vm.list;
            const active = state, ticket = state.ticket;
            state.downloadObserver = event => {
                if (document[key] !== active || active.ticket !== ticket) return;
                const anchor = event.target?.closest?.('a[download]');
                if (!anchor) return;
                // Ordinary page clicks do not change download ownership. Account,
                // date, filter and result checks still run before publication.
                if (event.isTrusted || active.pdfUri || anchor.download !== '\u7535\u5b50\u56de\u5355' + end + '.pdf' ||
                    !/^blob:https:\/\/corpebank\.psbc\.com\/[0-9a-f-]{36}$/i.test(anchor.href)) {
                    active.downloadFailed = true;
                    return;
                }
                active.pdfUri = anchor.href;
            };
            document.addEventListener('click', state.downloadObserver, true);
            state.phase = 'pdf-download';
        }
        checkpoint = 'download-confirm';
        if (vm.typedownload !== 'PDF' || vm.list !== state.downloadRows ||
            vm.list.length !== state.total || vm.list.some(row => row.AcNo != null && row.AcNo !== account) ||
            String(vm.sortFlag) !== '1' || String(vm.DownFlag) !== '2') return reply('failed');
        if (vm.showDownloadDialog) {
            if (state.confirmAccepted || state.pdfUri) return reply('failed');
            if (!dialogs.length) return reply('waiting');
            if (Date.now() - (state.confirmClickedAt || 0) < 1250) return reply('waiting');
            if ((state.confirmAttempts || 0) >= 3) return reply('failed');
            const confirms = all(dialogs[0], '.text-align-center button').filter(button =>
                text(button) === '\u786e\u5b9a');
            if (confirms.length !== 1 || !enabled(confirms[0])) return reply('failed');
            state.confirmAttempts = (state.confirmAttempts || 0) + 1;
            state.confirmClickedAt = Date.now();
            // The bank's debounced handler closes the dialog synchronously on acceptance.
            // Retry only while it remains open; never resubmit after acceptance.
            confirms[0].click();
            if (!vm.showDownloadDialog) state.confirmAccepted = true;
            return reply('waiting');
        }
        state.confirmAccepted = true;
        checkpoint = 'download-file';
        return reply(state.pdfUri && !dialogs.length ? 'pdf-started' : 'waiting');
    } catch {
        return reply('failed');
    }
}
