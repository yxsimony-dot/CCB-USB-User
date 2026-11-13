(request) => {
    'use strict';
    const reply = status => ({ status });
    try {
        const url = new URL(location.href);
        if (!request || request.origin !== url.origin || window !== window.top ||
            url.origin !== 'https://corpebank.psbc.com' || url.username || url.password ||
            url.pathname !== '/' || url.search) return reply('unsupported');
        const visible = element => {
            if (!element?.isConnected || !element.getClientRects().length) return false;
            for (let node = element; node; node = node.parentElement) {
                const style = getComputedStyle(node);
                if (node.hidden || style.display === 'none' || style.opacity === '0' ||
                    ['hidden', 'collapse'].includes(style.visibility)) return false;
            }
            return true;
        };
        const all = selector => Array.from(document.querySelectorAll(selector)).filter(visible);
        if (all('#pane-ukeyLogin,input[type="password"],.el-loading-mask').length)
            return reply('waiting');
        const receipt = url.hash === '#/eBank/AccManage/ElectReceipt/ERetOrderPrint';
        if (!receipt && url.hash !== '#/eBank/AccManage/AccQ/DetailedQ') return reply('waiting');
        const elements = all(receipt
            ? '.d2-theme-container-main .account-xyy .account-xyy-select'
            : '.d2-theme-container-main .account-xyy .el-select.zh-searchinpNew');
        if (elements.length !== 1) return reply(elements.length ? 'ambiguous' : 'waiting');
        const select = elements[0].__vue__;
        if (select?.$options?.name !== 'ElSelect') return reply('waiting');
        const seen = new Set();
        let vm = select;
        while (vm && !seen.has(vm) && seen.size < 32) {
            seen.add(vm);
            if (Array.isArray(receipt ? vm.AccountListAll : vm.accountList) && vm.form) break;
            vm = vm.$parent;
        }
        if (!vm || !visible(vm.$el) || !vm.$el.contains(elements[0])) return reply('waiting');
        const accounts = receipt ? vm.AccountListAll : vm.accountList;
        if (!Array.isArray(accounts)) return reply('waiting');
        const selected = receipt ? vm.form.selectedAccNoArray : [vm.AccountNo];
        if (!Array.isArray(selected) || selected.length !== 1) return reply('ambiguous');
        const account = selected[0];
        if (typeof account !== 'string' || !/^\d{4,}$/.test(account)) return reply('waiting');
        if (receipt ? !Array.isArray(select.value) || select.value.length !== 1 || select.value[0] !== account
            : select.value !== account || vm.form.AcNo !== account) return reply('waiting');
        const matches = accounts.filter(item => item?.AccountNo === account);
        if (matches.length !== 1) return reply('ambiguous');
        const company = matches[0].AccountName;
        if (typeof company !== 'string' || !company.trim() ||
            /[\u0000-\u001f\u007f-\u009f\u200b-\u200f\u202a-\u202e\u2060-\u206f\ufeff]|\u2026|\.{3}/u.test(company) ||
            vm.info?.AcNo !== account || vm.info?.AcName !== company) return reply('waiting');
        return { status: 'ready', companyName: company.trim(), accountLast4: account.slice(-4) };
    } catch (_) {
        return reply('waiting');
    }
}
