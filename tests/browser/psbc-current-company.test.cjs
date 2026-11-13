const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { JSDOM } = require('jsdom');
const source = fs.readFileSync(path.join(__dirname,
    '../../src/UsbWebLauncher.App/Browser/PsbcCurrentCompany.js'), 'utf8');
const origin = 'https://corpebank.psbc.com';
const account = '1234567890007';
const company = 'Synthetic Company';

function page(t, receipt = false) {
    const dom = new JSDOM(`<div class="d2-theme-container-main"><section>
        <div class="account-xyy"><div class="el-select ${receipt ? 'account-xyy-select' : 'zh-searchinpNew'}"></div></div>
        </section></div>`, { url: origin + (receipt
        ? '/#/eBank/AccManage/ElectReceipt/ERetOrderPrint' : '/#/eBank/AccManage/AccQ/DetailedQ'),
        runScripts: 'outside-only' });
    t.after(() => dom.window.close());
    const w = dom.window, d = w.document;
    w.HTMLElement.prototype.getClientRects = () => [{ width: 100, height: 20 }];
    const accounts = [{ AccountNo: account, AccountName: company }];
    const vm = {
        $el: d.querySelector('section'), accountList: accounts, AccountListAll: accounts,
        AccountNo: account, form: { AcNo: account, selectedAccNoArray: [account] },
        info: { AcNo: account, AcName: company }
    };
    const select = d.querySelector('.el-select').__vue__ = {
        $options: { name: 'ElSelect' }, $parent: vm, value: receipt ? [account] : account
    };
    const run = (request = { origin }) => JSON.parse(JSON.stringify(w.eval(`(${source})`)(request)));
    return { dom, w, d, vm, select, run };
}

for (const receipt of [false, true]) {
    test(`reads selected ${receipt ? 'receipt' : 'detail'} identity without exporting`, t => {
        const p = page(t, receipt);
        const before = p.d.documentElement.outerHTML;
        const forbidden = () => { throw new Error('unexpected page operation'); };
        p.select.$emit = p.vm.search = p.vm.changeAccno = forbidden;
        p.w.HTMLElement.prototype.click = p.w.fetch = forbidden;
        assert.deepEqual(p.run(), { status: 'ready', companyName: company, accountLast4: '0007' });
        assert.equal(p.d.documentElement.outerHTML, before);
        assert.equal(JSON.stringify(p.run()).includes(account), false);
        assert.equal(p.d.__usbWebLauncherPsbcDetailQueryV1, undefined);
    });

    test(`refreshes ${receipt ? 'receipt' : 'detail'} identity after asynchronous loading`, t => {
        const p = page(t, receipt);
        p.vm.info = {};
        assert.equal(p.run().status, 'waiting');
        p.vm.info = { AcNo: account, AcName: company };
        assert.equal(p.run().status, 'ready');
        p.vm.accountList[0] = { AccountNo: '9876543210012', AccountName: 'Next Company' };
        p.vm.AccountNo = p.vm.form.AcNo = '9876543210012';
        p.vm.form.selectedAccNoArray = ['9876543210012'];
        p.select.value = receipt ? ['9876543210012'] : '9876543210012';
        assert.equal(p.run().status, 'waiting');
        p.vm.info = { AcNo: '9876543210012', AcName: 'Next Company' };
        assert.deepEqual(p.run(), { status: 'ready', companyName: 'Next Company', accountLast4: '0012' });
    });
}

test('rejects untrusted locations and requests', t => {
    const p = page(t);
    for (const request of [null, {}, { origin: 'https://example.com' }])
        assert.equal(p.run(request).status, 'unsupported');
    for (const url of ['http://corpebank.psbc.com/', 'https://corpebank.psbc.com:8443/',
        'https://example.com/', origin + '/other', origin + '/?other=1',
        'https://user@corpebank.psbc.com/']) {
        p.dom.reconfigure({ url });
        assert.equal(p.run({ origin: new URL(url).origin }).status, 'unsupported');
    }
});

test('clears stale identity on login, route change, loading, and hidden page', t => {
    for (const markup of ['<div id="pane-ukeyLogin"></div>', '<input type="password">',
        '<div class="el-loading-mask"></div>']) {
        const p = page(t);
        p.d.body.insertAdjacentHTML('beforeend', markup);
        assert.equal(p.run().status, 'waiting');
    }
    const p = page(t);
    p.vm.$el.hidden = true;
    assert.equal(p.run().status, 'waiting');
    p.vm.$el.hidden = false;
    p.w.location.hash = '#/login';
    assert.equal(p.run().status, 'waiting');
});

test('rejects mismatched, masked, truncated, or ambiguous identities', t => {
    for (const mutate of [
        p => p.vm.info.AcName = 'Other',
        p => p.vm.info.AcNo = '0000000000',
        p => p.select.value = '0000000000',
        p => p.vm.form.AcNo = '0000000000',
        p => p.vm.AccountNo = '123***0007',
        p => p.vm.accountList.push({ ...p.vm.accountList[0] }),
        p => p.vm.accountList[0].AccountName = p.vm.info.AcName = 'Truncated...',
        p => p.vm.accountList[0].AccountName = p.vm.info.AcName = 'Control\u202e',
        p => p.select.$parent = p.select
    ]) {
        const p = page(t);
        mutate(p);
        assert.notEqual(p.run().status, 'ready');
        assert.equal(p.run().accountLast4, undefined);
    }
    const p = page(t, true);
    p.vm.form.selectedAccNoArray.push('9876543210007');
    p.select.value = p.vm.form.selectedAccNoArray;
    assert.equal(p.run().status, 'ambiguous');
});
