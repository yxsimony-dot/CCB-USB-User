const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { JSDOM } = require('jsdom');
const script = fs.readFileSync(path.join(__dirname,
    '../../src/UsbWebLauncher.App/Browser/PsbcReceiptQuery.js'), 'utf8');
const key = '__usbWebLauncherPsbcReceiptQueryV1';

function page() {
    const dom = new JSDOM(`<div class="d2-theme-container-main"><section id="receipt">
      <div class="account-xyy"><div class="el-select account-xyy-select"></div></div>
      <div class="date-type-xyy"><div class="dataControl-xyy">
        <div class="el-date-editor"><input></div><div class="el-date-editor"><input></div>
      </div></div>
      <div class="zh-btnarr"><button id="query">查询</button></div>
      <div class="nodata" hidden>查询范围内，无符合条件的记录</div>
      <div class="zh-btnarr"><span class="print"><button>下载</button>
        <ol class="downdiv" style="display:none"><li id="pdf">PDF</li><li>JPG</li></ol></span>
        <span class="print"><button>打印</button><ol class="printdiv"><li>PDF</li></ol></span></div>
      <div class="el-dialog__wrapper" hidden><div class="download-dialog">
        <label class="el-radio" id="sort">正序</label><label class="el-radio">倒序</label></div>
        <div class="text-align-center"><button>取消</button><button id="confirm">确定</button></div>
      </div></section></div>`,
    { url: 'https://corpebank.psbc.com/#/eBank/AccManage/ElectReceipt/ERetOrderPrint', runScripts: 'outside-only' });
    const w = dom.window, d = w.document, log = [], pending = [];
    w.HTMLElement.prototype.getClientRects = () => [{ width: 100, height: 30 }];
    const accounts = ['synthetic-0001', 'synthetic-0002', 'other-0001'];
    d.__usbWebLauncherPsbcDetailQueryV1 = {
        runId: 'run', start: '20261001', end: '20261031', accounts, next: 3,
        savedAccounts: accounts.slice(0, 2).map(account => ({ account, companyName: 'Synthetic Company' }))
    };
    const vm = {
        $el: d.querySelector('#receipt'),
        AccountListAll: [...accounts].reverse().map(AccountNo => ({
            AccountNo, AccountName: 'Synthetic Company', Currency: '156', RelCustNo: 'synthetic-customer'
        })),
        form: { selectedAccNoArray: [], dateType: '1', activeName: '0', byOrder: '0' },
        paginationSelect: { pageSize: 1 }, pagination: { Total: 0, pageSize: 20, currentPage: 1 },
        tableData: [], list: [], info: {}, Currency: '', selectedRelCustNo: '',
        fileterRadio: '0', damigFlagCd: '1', validate: true, time: [], multipleSelection: [],
        search() {},
        handleCurrentChangeSelect(page) {
            log.push('page:' + page);
            this.accountList = this.AccountListAll.slice(page - 1, page);
        },
        itemCheckboxClick(entry) {
            log.push('status:' + entry.AccountNo);
            select.$emit('input', [entry.AccountNo]);
        },
        $axios: { post(url, data) {
            return new Promise((resolve, reject) => pending.push({ url, data, resolve, reject }));
        } }
    };
    const select = d.querySelector('.account-xyy-select').__vue__ = {
        $options: { name: 'ElSelect' }, $parent: vm, multiple: true, value: [],
        $emit(event, value) {
            assert.equal(event, 'input');
            this.value = vm.form.selectedAccNoArray = value;
            const entry = vm.AccountListAll.find(entry => entry.AccountNo === value[0]);
            vm.info = { AcNo: entry?.AccountNo, AcName: entry?.AccountName };
            vm.Currency = entry?.Currency || '';
            vm.selectedRelCustNo = entry?.RelCustNo || '';
        }
    };
    const dates = d.querySelector('.dataControl-xyy').__vue__ = {
        $options: { name: 'dateControl' }, $parent: vm, $el: d.querySelector('.dataControl-xyy'),
        YearDays: 3652, form: { serverTime: 1, validate: true },
        async changeDate(index) {
            log.push('date:' + index);
            await Promise.resolve();
            vm.time = [this.form.startTime, this.form.endTime].map(date => date?.replaceAll('-', ''));
            vm.currentdata = this.form.endTime;
        }
    };
    const pickers = [...d.querySelectorAll('.el-date-editor')].map((el, index) => el.__vue__ = {
        $options: { name: 'ElDatePicker' }, $parent: dates, $el: el, type: 'date', value: '',
        $emit(event, value) {
            assert.equal(event, 'input');
            dates.form[index ? 'endTime' : 'startTime'] = this.value = el.querySelector('input').value = value;
        }
    });
    d.querySelector('#query').onclick = () => {
        log.push('query:' + vm.info.AcNo);
        vm.$axios.post('/eweb/ErcptPrintOutl.do', {
            AcctNos: [...vm.form.selectedAccNoArray], AcNo: vm.info.AcNo,
            BeginDate: vm.time[0], EndDate: vm.time[1], CurrentPage: 1
        }).catch(() => {});
    };
    d.querySelector('#pdf').onclick = () => {
        log.push('pdf');
        vm.list = Array.from({ length: vm.pagination.Total }, () => ({ synthetic: true }));
        vm.typedownload = 'PDF';
        vm.sortFlag = '0';
        vm.DownFlag = '2';
        vm.showDownloadDialog = true;
        d.querySelector('.el-dialog__wrapper').hidden = false;
    };
    d.querySelector('#sort').onclick = () => { vm.sortFlag = '1'; log.push('sort'); };
    d.querySelector('#confirm').onclick = () => {
        log.push('confirm');
        vm.showDownloadDialog = false;
        d.querySelector('.el-dialog__wrapper').hidden = true;
    };
    const run = w.eval(`(${script})`);
    const call = (operation, extra = {}) => run({ operation, runId: 'run', startDate: '20261001',
        endDate: '20261031', accountIndex: 0, expiresAt: Date.now() + 3000, ...extra });
    const submit = async (index = 0) => {
        const count = pending.length;
        for (let i = 0; i < 30; i++) {
            const result = call('query-account', { accountIndex: index });
            await Promise.resolve();
            if (pending.length > count || result.status !== 'waiting') return result;
        }
        throw new Error('synthetic query not submitted');
    };
    const complete = async (response = { _RejCode: '00000000', Total: 1, List: [{ synthetic: true }] }) => {
        pending.at(-1).resolve(response);
        vm.tableData = response.List || [];
        vm.pagination.Total = response.Total || 0;
        vm.tableDataStatus = vm.tableData.length ? '1' : '0';
        vm.clickSearchBtn = true;
        d.querySelector('.nodata').hidden = !!vm.tableData.length;
        await Promise.resolve();
    };
    const blob = 'blob:https://corpebank.psbc.com/12345678-1234-1234-1234-123456789abc';
    const anchor = (filename = '电子回单2026-10-31.pdf', uri = blob) => {
        const a = d.createElement('a');
        a.download = filename;
        a.href = uri;
        a.onclick = e => e.preventDefault();
        d.body.append(a); a.click(); a.remove();
    };
    const download = (index = 0) => {
        const extra = { accountIndex: index };
        assert.equal(call('download-pdf', extra).status, 'waiting');
        assert.equal(call('download-pdf', extra).status, 'waiting');
        assert.equal(call('download-pdf', extra).status, 'waiting');
    };
    return { w, d, vm, select, dates, pickers, log, pending, call, submit, complete, anchor, blob, download };
}

async function dataPage() {
    const p = page();
    assert.equal(p.call('prepare').status, 'accounts-ready');
    await p.submit();
    await p.complete();
    assert.equal(p.call('query-account').status, 'query-data');
    return p;
}

test('download permission waits for loading to disappear and retains exact ownership checks', async t => {
    const p = await dataPage();
    t.after(() => p.w.close());
    p.download();
    p.d.body.insertAdjacentHTML('beforeend', '<div class="el-loading-mask"></div>');
    p.anchor();
    const waiting = p.call('validate-pdf-permission');
    assert.equal(waiting.status, 'waiting');
    assert.equal(waiting.downloadStage, 'loading');
    p.d.querySelector('.el-loading-mask').remove();
    const ready = p.call('validate-pdf-permission');
    assert.equal(ready.status, 'pdf-permission-ready');
    assert.equal(ready.companyName, 'Synthetic Company');
    assert.equal(ready.accountLast4, '0001');
    assert.notEqual(p.call('pdf-saved').status, 'query-complete');
    assert.equal(p.call('validate-pdf-download', { downloadUri: p.blob }).status, 'pdf-verified');
});

test('download permission rejects an account changed while the loading overlay was present', async t => {
    const p = await dataPage();
    t.after(() => p.w.close());
    p.download();
    p.d.body.insertAdjacentHTML('beforeend', '<div class="el-loading-mask"></div>');
    p.anchor();
    assert.equal(p.call('validate-pdf-permission').status, 'waiting');
    p.select.$emit('input', ['synthetic-0002']);
    p.d.querySelector('.el-loading-mask').remove();
    assert.equal(p.call('validate-pdf-permission').status, 'failed');
});

test('confirmation is not download completion; wait for dialog closure and an owned PDF', async () => {
    const p = await dataPage();
    p.download();
    const waiting = p.call('download-pdf');
    assert.equal(waiting.status, 'waiting');
    assert.equal(waiting.downloadStage, 'download-file');
    assert.equal(p.log.filter(item => item === 'confirm').length, 1);
    p.anchor();
    assert.equal(p.call('download-pdf').status, 'pdf-started');
    assert.equal(p.call('validate-pdf-download', { downloadUri: p.blob }).status, 'pdf-verified');
    assert.equal(p.call('pdf-saved').status, 'query-complete');
});

test('ignored confirmation is retried after debounce interval, never after acceptance', async () => {
    const p = await dataPage(), button = p.d.querySelector('#confirm'), confirm = button.onclick;
    let clicks = 0;
    button.onclick = () => { if (++clicks > 1) confirm(); };
    p.download();
    assert.equal(p.vm.showDownloadDialog, true);
    assert.equal(p.call('download-pdf').downloadStage, 'download-confirm');
    assert.equal(clicks, 1);
    p.d[key].confirmClickedAt -= 1300;
    assert.equal(p.call('download-pdf').status, 'waiting');
    assert.equal(p.vm.showDownloadDialog, false);
    for (let i = 0; i < 5; i++) {
        p.d[key].confirmClickedAt -= 1300;
        assert.equal(p.call('download-pdf').status, 'waiting');
    }
    assert.equal(clicks, 2);
    p.anchor();
    assert.equal(p.call('download-pdf').status, 'pdf-started');
});

test('unresponsive confirmation has bounded retries and never claims a download', async () => {
    const p = await dataPage();
    let clicks = 0;
    p.d.querySelector('#confirm').onclick = () => clicks++;
    p.download();
    for (let i = 0; i < 2; i++) {
        p.d[key].confirmClickedAt -= 1300;
        assert.equal(p.call('download-pdf').status, 'waiting');
    }
    p.d[key].confirmClickedAt -= 1300;
    const result = p.call('download-pdf');
    assert.equal(result.status, 'failed');
    assert.equal(result.downloadStage, 'download-confirm');
    assert.equal(clicks, 3);
    assert.equal(p.call('pdf-saved').status, 'failed');
});

test('delayed confirmation acknowledgment and closing transition do not cause duplicate requests', async () => {
    const p = await dataPage(), confirm = p.d.querySelector('#confirm').onclick;
    let clicks = 0;
    p.d.querySelector('#confirm').onclick = () => clicks++;
    p.download();
    assert.equal(p.call('download-pdf').status, 'waiting');
    confirm();
    p.d.querySelector('.el-dialog__wrapper').hidden = false;
    p.anchor();
    assert.equal(p.call('download-pdf').status, 'waiting');
    p.d.querySelector('.el-dialog__wrapper').hidden = true;
    assert.equal(p.call('download-pdf').status, 'pdf-started');
    assert.equal(clicks, 1);
});

test('radio activation targets the native input and waits for model acknowledgment', async () => {
    const p = await dataPage(), radio = p.d.querySelector('#sort');
    radio.onclick = null;
    radio.insertAdjacentHTML('afterbegin', '<input type="radio">');
    let clicks = 0;
    radio.querySelector('input').onclick = () => { if (++clicks > 1) p.vm.sortFlag = '1'; };
    p.call('download-pdf');
    assert.equal(p.call('download-pdf').downloadStage, 'download-order');
    assert.equal(p.call('download-pdf').status, 'waiting');
    assert.equal(clicks, 1);
    p.d[key].sortClickedAt -= 1300;
    assert.equal(p.call('download-pdf').status, 'waiting');
    assert.equal(p.vm.sortFlag, '1');
    assert.equal(p.call('download-pdf').status, 'waiting');
    assert.equal(p.vm.showDownloadDialog, false);
    p.anchor();
    assert.equal(p.call('download-pdf').status, 'pdf-started');
});

test('a reopened dialog or changed list never causes a second confirmation', async () => {
    for (const mode of ['reopen', 'list']) {
        const p = await dataPage();
        p.download();
        if (mode === 'reopen') {
            p.vm.showDownloadDialog = true;
            p.d.querySelector('.el-dialog__wrapper').hidden = false;
        } else p.vm.list = [...p.vm.list];
        p.d[key].confirmClickedAt -= 1300;
        assert.equal(p.call('download-pdf').status, 'failed');
        assert.equal(p.log.filter(item => item === 'confirm').length, 1);
    }
});

test('loading guard reports a fixed stage without account or transaction data', async () => {
    const p = await dataPage();
    p.d.body.insertAdjacentHTML('beforeend', '<div class="el-loading-mask"></div>');
    const result = p.call('download-pdf');
    assert.equal(result.status, 'waiting');
    assert.equal(result.downloadStage, 'loading');
    assert.ok(!JSON.stringify(result).includes('synthetic-'));
    assert.ok(!p.log.includes('pdf'));
});

test('handoff uses only saved PDFs and requires all statements completed', () => {
    const p = page(), source = p.d.__usbWebLauncherPsbcDetailQueryV1;
    source.next = 2;
    assert.equal(p.call('prepare').status, 'failed');
    source.next = 3;
    source.savedAccounts = [];
    assert.equal(p.call('prepare').status, 'failed');
    source.savedAccounts = [{ account: 'unknown', companyName: 'Synthetic Company' }];
    assert.equal(p.call('prepare').status, 'failed');
    source.savedAccounts = [{ account: 'synthetic-0001', companyName: 'Synthetic Company' }];
    assert.equal(p.call('prepare').accountCount, 1);
    source.savedAccounts[0].account = 'tampered';
    assert.equal(p.d[key].accounts[0].account, 'synthetic-0001');
});

test('full account match across reordered dropdown pages, exact month and download confirmation', async () => {
    const p = await dataPage();
    assert.deepEqual(p.log, ['page:3', 'status:synthetic-0001', 'date:1', 'date:2', 'query:synthetic-0001']);
    const result = p.call('query-account');
    assert.equal(result.companyName, 'Synthetic Company');
    assert.equal(result.accountLast4, '0001');
    assert.ok(!JSON.stringify(result).includes('synthetic-'));
    p.download();
    assert.equal(p.call('pdf-saved').status, 'failed');
    p.anchor();
    assert.equal(p.call('validate-pdf-permission').status, 'pdf-permission-ready');
    assert.equal(p.call('validate-pdf-download', { downloadUri: p.blob }).status, 'pdf-verified');
    assert.equal(p.call('query-account', { accountIndex: 1 }).status, 'failed');
    assert.equal(p.call('pdf-saved').status, 'query-complete');
    await p.submit(1);
    assert.equal(p.pending[1].data.AcNo, 'synthetic-0002');
    await p.complete({ _RejCode: 'Y1400199DC000007' });
    assert.equal(p.call('query-account', { accountIndex: 1 }).status, 'query-empty');
    assert.equal(p.call('empty-skipped', { accountIndex: 1 }).status, 'query-complete');
    assert.equal(p.log.filter(item => item === 'pdf').length, 1);
    assert.equal(p.call('dispose').status, 'disposed');
    assert.equal(p.d[key], undefined);
});

for (const response of [
    { _RejCode: '00000000', Total: 0, List: [] },
    { _RejCode: 'PSBC:Y1400199DC000007' }
]) test('fresh empty receipt skips without any download: ' + response._RejCode, async () => {
    const p = page();
    const original = p.vm.$axios.post;
    p.call('prepare'); await p.submit(); await p.complete(response);
    assert.equal(p.call('query-account').status, 'query-empty');
    assert.equal(p.call('empty-skipped').status, 'query-complete');
    assert.equal(p.vm.$axios.post, original);
    assert.ok(!p.log.includes('pdf'));
});

test('stale empty panel, failed response and network errors never count as empty', async () => {
    for (const mode of ['stale', 'error', 'network']) {
        const p = page();
        p.call('prepare'); await p.submit();
        p.vm.clickSearchBtn = true; p.vm.tableData = []; p.vm.tableDataStatus = '0';
        p.d.querySelector('.nodata').hidden = false;
        if (mode === 'error') await p.complete({ _RejCode: 'failed' });
        if (mode === 'network') { p.pending[0].reject(new Error('synthetic')); await Promise.resolve(); }
        assert.equal(p.call('query-account').status, mode === 'stale' ? 'waiting' : 'bank-error');
    }
});

test('wrong account, dates, page, multi-account and duplicate requests fail closed', async () => {
    for (const patch of [
        { AcNo: 'other-0001' }, { AcctNos: ['other-0001'] }, { AcctNos: ['synthetic-0001', 'synthetic-0002'] },
        { BeginDate: '20260901' }, { EndDate: '20260930' }, { CurrentPage: 2 }, {}
    ]) {
        const p = await dataPage();
        p.vm.$axios.post('/eweb/ErcptPrintOutl.do', { ...p.pending[0].data, ...patch });
        assert.equal(p.call('download-pdf').status, 'bank-error');
    }
});

test('same last four digits cannot substitute a missing full account', async () => {
    const p = page();
    p.call('prepare');
    p.vm.AccountListAll = p.vm.AccountListAll.filter(item => item.AccountNo !== 'synthetic-0001');
    assert.equal((await p.submit()).status, 'account-missing');
    assert.equal(p.pending.length, 0);
});

test('bank account status rejection never proceeds to dates or query', async () => {
    const p = page();
    p.vm.itemCheckboxClick = () => {};
    p.call('prepare');
    for (let i = 0; i < 15; i++) assert.equal(p.call('query-account').status, 'waiting');
    assert.equal(p.pending.length, 0);
    assert.ok(!p.log.includes('date:1'));
});

test('Vue shared-root ownership survives form-item and input rerender', async () => {
    const p = page();
    p.dates.$el.__vue__ = { $el: p.dates.$el, $parent: p.dates, $options: { name: 'ElFormItem' } };
    for (const picker of p.pickers)
        picker.$el.__vue__ = { $el: picker.$el, $parent: picker, $options: { name: 'ElInput' } };
    p.call('prepare'); await p.submit(); await p.complete();
    assert.equal(p.call('query-account').status, 'query-data');
});

test('date picker owned by another controller cannot be used', async () => {
    const p = page(); p.call('prepare');
    p.pickers[0].$parent = p.vm;
    assert.equal(p.call('query-account').status, 'failed');
    assert.equal(p.pending.length, 0);
});

test('quick date radios do not count as date inputs or block query and PDF', async () => {
    const p = page();
    p.dates.$el.insertAdjacentHTML('beforeend', `<div class="chooseData chooseDataOne">
      <div class="el-radio-group chooseMonth">
        ${['0', '1', '2', '6', '29', '89', '182', '365'].map(value =>
            `<label class="el-radio-button"><input class="el-radio-button__orig-radio"
              type="radio" value="${value}"><span>${value}</span></label>`).join('')}
      </div></div>`);
    p.call('prepare');
    await p.submit();
    assert.equal(p.pending.length, 1);
    assert.equal(p.pending[0].data.BeginDate, '20261001');
    assert.equal(p.pending[0].data.EndDate, '20261031');
    await p.complete();
    assert.equal(p.call('query-account').status, 'query-data');
    p.download(); p.anchor();
    assert.equal(p.call('validate-pdf-download', { downloadUri: p.blob }).status, 'pdf-verified');
    assert.equal(p.call('pdf-saved').status, 'query-complete');
});

test('ambiguous or missing date input still prevents query', async () => {
    for (const mode of ['duplicate', 'missing']) {
        const p = page();
        if (mode === 'duplicate') p.pickers[0].$el.append(p.d.createElement('input'));
        else p.pickers[0].$el.querySelector('input').hidden = true;
        p.call('prepare');
        assert.equal((await p.submit()).status, 'date-rejected');
        assert.equal(p.pending.length, 0);
    }
});

test('correct visible dates cannot hide stale submitted dates', async () => {
    const p = page();
    const change = p.dates.changeDate;
    p.dates.changeDate = async function (index) {
        await change.call(this, index);
        if (index === 2) p.vm.time[1] = '20260930';
    };
    p.call('prepare');
    assert.equal((await p.submit()).status, 'date-rejected');
    assert.equal(p.pending.length, 0);
});

test('missing or null total is not evidence of a successful empty query', async () => {
    for (const Total of [null, undefined, '']) {
        const p = page(); p.call('prepare'); await p.submit();
        await p.complete({ _RejCode: '00000000', Total, List: [] });
        assert.equal(p.call('query-account').status, 'bank-error');
    }
});

test('query rows and download rows for another full account are rejected', async () => {
    for (const mode of ['query', 'download']) {
        const p = await dataPage();
        if (mode === 'query') {
            p.vm.tableData[0].AcNo = 'other-0001';
            assert.equal(p.call('download-pdf').status, 'failed');
        } else {
            p.call('download-pdf');
            p.vm.list[0].AcNo = 'other-0001';
            assert.equal(p.call('download-pdf').status, 'failed');
        }
        assert.ok(!p.log.includes('confirm'));
    }
});

for (const mutate of [
    p => { p.vm.form.selectedAccNoArray = ['other-0001']; },
    p => { p.vm.form.StartAmount = '1'; },
    p => { p.vm.form.dateType = '2'; },
    p => { p.vm.form.activeName = '1'; },
    p => { p.vm.fileterRadio = '1'; },
    p => { p.vm.multipleSelection = [{}]; },
    p => { p.vm.tableData = [{}]; },
    p => { p.vm.pagination.currentPage = 2; },
    p => { p.vm.pagination.Total = 2; },
    p => { p.vm.time[0] = '20260101'; }
]) test('changed query state blocks PDF: ' + mutate.toString(), async () => {
    const p = await dataPage(); mutate(p);
    assert.notEqual(p.call('download-pdf').status, 'waiting');
    assert.ok(!p.log.includes('pdf'));
});

test('more than 2000 receipts stops before initiating truncated download', async () => {
    const p = page(); p.call('prepare'); await p.submit();
    await p.complete({ _RejCode: '00000000', Total: 2001, List: [{}] });
    assert.equal(p.call('query-account').status, 'pdf-limit');
    assert.ok(!p.log.includes('pdf'));
});

test('incomplete download list and ambiguous dialog never confirm', async () => {
    for (const mode of ['list', 'dialog', 'layout']) {
        const p = await dataPage();
        p.call('download-pdf');
        if (mode === 'list') p.vm.list = [];
        if (mode === 'layout') p.vm.DownFlag = '1';
        if (mode === 'dialog') p.vm.$el.append(p.d.querySelector('.el-dialog__wrapper').cloneNode(true));
        for (let i = 0; i < 3; i++) p.call('download-pdf');
        assert.ok(!p.log.includes('confirm'));
    }
});

test('only exact own PDF anchor can be verified and cleanup restores observers', async () => {
    for (const mode of ['wrong-name', 'wrong-origin', 'wrong-uri', 'duplicate', 'changed-result']) {
        const p = await dataPage();
        const original = p.d[key].originalPost;
        p.download();
        if (mode === 'wrong-name') p.anchor('unrelated.pdf');
        else if (mode === 'wrong-origin') p.anchor(undefined, 'blob:https://example.com/12345678-1234-1234-1234-123456789abc');
        else p.anchor();
        if (mode === 'duplicate') p.anchor();
        if (mode === 'changed-result') p.vm.tableData = [{}];
        assert.equal(p.call('validate-pdf-download', {
            downloadUri: mode === 'wrong-uri' ? p.blob + '0' : p.blob
        }).status, 'failed');
        assert.equal(p.call('dispose').status, 'disposed');
        assert.equal(p.vm.$axios.post, original);
    }
});

test('ordinary trusted clicks while generating or saving a receipt do not invalidate its PDF', async () => {
    const p = await dataPage();
    p.download();
    const label = p.d.createElement('label');
    label.innerHTML = '<input type="checkbox">Unrelated page control';
    p.d.body.append(label);
    // Label activation generates a trusted input click even after a synthetic label click.
    label.click();
    p.anchor();
    label.click();
    assert.equal(p.call('validate-pdf-download', { downloadUri: p.blob }).status, 'pdf-verified');
    label.click();
    assert.equal(p.call('pdf-saved').status, 'query-complete');
});

test('trusted download anchors and changed query values still reject receipt publication', async () => {
    for (const mode of ['trusted-anchor', 'account', 'dates', 'selection', 'filters']) {
        const p = await dataPage();
        p.download(); p.anchor();
        if (mode === 'trusted-anchor') {
            const a = p.d.createElement('a');
            a.download = 'unrelated.pdf';
            p.d[key].downloadObserver({ isTrusted: true, target: a });
        }
        if (mode === 'account') p.vm.info.AcNo = 'other-0001';
        if (mode === 'dates') p.vm.time[1] = '20260930';
        if (mode === 'selection') p.vm.multipleSelection = [{}];
        if (mode === 'filters') p.vm.form.StartAmount = '1';
        assert.notEqual(p.call('validate-pdf-download', { downloadUri: p.blob }).status, 'pdf-verified');
        assert.notEqual(p.call('pdf-saved').status, 'query-complete');
    }
});

test('owned rejection reports only a fixed checkpoint and unrelated blobs stay unowned', async () => {
    const p = await dataPage();
    p.download(); p.anchor();
    p.vm.time[1] = '20260930';
    const own = p.call('validate-pdf-download', { downloadUri: p.blob });
    assert.equal(own.status, 'date-rejected');
    assert.equal(own.downloadOwned, true);
    assert.equal(own.failureReason, 'dates');
    assert.ok(!JSON.stringify(own).includes('synthetic-'));
    assert.ok(!JSON.stringify(own).includes('blob:'));
    for (const patch of [{ downloadUri: p.blob + '0' }, { runId: 'other' }, { accountIndex: 1 }]) {
        const other = p.call('validate-pdf-download', { downloadUri: p.blob, ...patch });
        assert.equal(other.downloadOwned, false);
        assert.equal(other.failureReason, null);
    }
});

test('new account download waits for bank ten-second throttle', async () => {
    const p = await dataPage();
    p.download(); p.anchor();
    p.call('validate-pdf-download', { downloadUri: p.blob }); p.call('pdf-saved');
    await p.submit(1); await p.complete();
    assert.equal(p.call('query-account', { accountIndex: 1 }).status, 'query-data');
    assert.equal(p.call('download-pdf', { accountIndex: 1 }).status, 'waiting');
    assert.equal(p.log.filter(item => item === 'pdf').length, 1);
    p.d[key].lastDownloadAt -= 11000;
    p.download(1);
    assert.equal(p.log.filter(item => item === 'pdf').length, 2);
});

test('different run, expired request, navigation and document replacement cannot continue', async () => {
    const p = await dataPage();
    assert.equal(p.call('download-pdf', { runId: 'other' }).status, 'failed');
    assert.equal(p.call('download-pdf', { expiresAt: 1 }).status, 'failed');
    p.w.location.hash = '#/index';
    assert.equal(p.call('download-pdf').status, 'unsupported');
    assert.equal(p.call('dispose').status, 'disposed');
    delete p.d.__usbWebLauncherPsbcDetailQueryV1;
    assert.equal(p.call('prepare').status, 'failed');
});
