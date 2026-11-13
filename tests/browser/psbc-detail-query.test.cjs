const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { JSDOM } = require('jsdom');
const script = fs.readFileSync(path.join(__dirname,
    '../../src/UsbWebLauncher.App/Browser/PsbcDetailQuery.js'), 'utf8');

function page(accounts = ['test-0002', 'test-0001']) {
    const dom = new JSDOM(`<div class="d2-theme-container-main"><section id="detail">
      <div class="account-xyy"><div class="el-select zh-searchinpNew"></div></div>
      <div class="el-form-item"><label class="el-form-item__label">币种：</label><div class="el-select currency"></div></div>
      <div class="date-type-xyy"><div class="el-form-item daterange-xyy dataControl-xyy">
        <form><div class="el-form-item"><div class="el-date-editor"><input></div></div>
        <span>-</span><div class="el-form-item"><div class="el-date-editor"><input></div></div></form>
      </div></div>
      <div class="zh-btnarr"><button>重置</button><button id="query">查询</button></div>
      <div class="downlownNew">
        <div class="down-icon"><span>下载所选</span><ol class="printdiv"><li>PDF</li></ol></div>
        <div class="down-icon"><span>下载全部</span><ol class="printdiv" style="display:none">
          <li id="download">PDF</li><li>EXCEL</li></ol></div>
      </div>
      <div class="el-dialog__wrapper" hidden><div class="el-dialog sortdialog">
        <span class="el-dialog__title">请选择下载顺序</span><span class="dialogfooter">
          <button id="sort">按交易日期正序下载</button><button>按交易日期倒序下载</button>
        </span></div></div>
      <div class="nodata" hidden>查询范围内，无符合条件的记录，请更换查询条件</div></section></div>`,
    { url: 'https://corpebank.psbc.com/#/eBank/AccManage/AccQ/DetailedQ', runScripts: 'outside-only' });
    const w = dom.window, d = w.document;
    w.HTMLElement.prototype.getClientRects = () => [{ width: 100, height: 30 }];
    const log = [];
    const vm = {
        $el: d.querySelector('#detail'), accountList: accounts.map(AccountNo => ({ AccountNo, AccountName: 'Synthetic Company' })),
        AccountList: accounts, AccountNo: accounts[0], info: { AcNo: accounts[0] },
        form: { AcNo: accounts[0], CurrCode: '156', QueryType: '1', dateType: '1', time: [] },
        tableData1: [], fastDateInitHandled: true, damigFlagCd: '1', CurrCodeList: [{ value: '156' }],
        validate: true, search() {},
        async changeAccno() {
            log.push('load-account');
            vm.form.CurrCode = '';
            vm.info = { AcNo: vm.AccountNo, AcName: 'Synthetic Company' };
        }
    };
    const pending = [];
    vm.$axios = { post(url, data) {
        return new Promise((resolve, reject) => pending.push({ url, data, resolve, reject }));
    } };
    const select = d.querySelector('.zh-searchinpNew').__vue__ = {
        $options: { name: 'ElSelect' }, $parent: vm, value: accounts[0],
        $emit(event, value) {
            assert.equal(event, 'input');
            log.push('select:' + value);
            vm.AccountNo = vm.form.AcNo = this.value = value;
        }
    };
    d.querySelector('.currency').__vue__ = {
        $options: { name: 'ElSelect' },
        $emit(event, value) { assert.equal(event, 'input'); vm.form.CurrCode = value; }
    };
    // fdab is registered as dateControlRange but keeps the internal name dateControl.
    const dates = d.querySelector('.daterange-xyy').__vue__ = {
        $el: d.querySelector('.daterange-xyy'), $parent: vm,
        $options: { name: 'dateControl' }, YearDays: 3652, MonthCountDays: '',
        form: { serverTime: 1, validate: true, startTime: '2026-11-12', endTime: '2026-11-12' },
        async getMonthDays() { return 365; },
        async changeDate(index) {
            log.push('date-change:' + index);
            this.form.chooseDate = '';
            if (index === 1) {
                this.MonthCountDays = await this.getMonthDays();
                const latest = new Date(this.form.startTime + 'T00:00:00Z');
                latest.setUTCDate(latest.getUTCDate() + Number(this.MonthCountDays));
                const end = latest.toISOString().slice(0, 10);
                if (this.form.endTime > end) {
                    this.form.endTime = end;
                    pickers[1].value = d.querySelectorAll('.el-date-editor input')[1].value = end;
                }
            }
            vm.form.time = [this.form.startTime, this.form.endTime].map(value => value.replaceAll('-', ''));
        }
    };
    const pickers = [...d.querySelectorAll('.el-date-editor')].map((el, index) => el.__vue__ = {
        $options: { name: 'ElDatePicker' }, $parent: dates,
        $el: el, type: 'date', value: '', pickerOptions: { disabledDate: () => false },
        $emit(event, value) {
            log.push(`${index}:${event}:${value}`);
            assert.equal(event, 'input');
            dates.form[index === 0 ? 'startTime' : 'endTime'] =
                this.value = el.querySelector('input').value = value;
        }
    });
    d.querySelector('#query').onclick = () => {
        log.push('query:' + vm.AccountNo);
        vm.loadBgnDate = vm.form.time[0];
        vm.loadEndDate = vm.form.time[1];
        vm.$axios.post('/eweb/XAccTxDtlOutlQry.do', {
            AcctNo: vm.AccountNo, BgnDate: vm.loadBgnDate, EndDate: vm.loadEndDate, Current: 1
        }).catch(() => {});
    };
    d.querySelector('#download').onclick = () => {
        log.push('download');
        vm.downLoadType = 4;
        vm.dialogVisible = true;
        d.querySelector('.el-dialog__wrapper').hidden = false;
    };
    d.querySelector('#sort').onclick = () => {
        log.push('sort');
        vm.orderBy = '1';
        vm.dialogVisible = false;
        d.querySelector('.el-dialog__wrapper').hidden = true;
    };
    const run = w.eval(`(${script})`);
    const call = (operation, extra = {}) => run({ operation, runId: 'run', startDate: '20261001',
        endDate: '20261031', accountIndex: 0, expiresAt: Date.now() + 3000, ...extra });
    const complete = async () => {
        vm.tableData1 = [{ synthetic: true }];
        vm.Total = 1;
        vm.flag = 1;
        vm.clickSearchBtn = true;
        vm.downAccountNo = vm.AccountNo;
        pending.at(-1).resolve({ _RejCode: '00000000', Total: 1, List: vm.tableData1 });
        await Promise.resolve();
    };
    const blobUri = 'blob:https://corpebank.psbc.com/12345678-1234-1234-1234-123456789abc';
    const anchor = (uri = blobUri, filename = `明细查询_${vm.loadBgnDate}-${vm.loadEndDate}_共${vm.Total}笔.pdf`) => {
        const a = d.createElement('a');
        a.href = uri;
        a.download = filename;
        a.onclick = event => event.preventDefault();
        d.body.append(a);
        a.click();
        a.remove();
    };
    const save = (index = 0) => {
        const extra = { accountIndex: index };
        assert.equal(call('download-pdf', extra).status, 'waiting');
        assert.equal(call('download-pdf', extra).status, 'pdf-started');
        anchor();
        assert.equal(call('validate-pdf-download', { ...extra, downloadUri: blobUri }).status, 'pdf-verified');
        assert.equal(call('pdf-saved', extra).status, 'query-complete');
    };
    const submit = async (index = 0, extra = {}) => {
        let reply;
        for (let step = 0; step < 20; step++) {
            reply = call('query-account', { accountIndex: index, ...extra });
            await Promise.resolve();
            if (reply.status !== 'waiting' || log.includes('query:' + accounts[index])) break;
        }
        return reply;
    };
    return { w, d, vm, select, dates, pickers, log, call, complete, submit, pending, anchor, blobUri, save };
}

async function emptyPage(response = { _RejCode: 'Y1400199DC000007' }) {
    const p = page(['synthetic-0507', 'synthetic-0001']);
    p.originalPost = p.vm.$axios.post;
    p.call('prepare');
    await p.submit();
    p.pending[0].resolve(response);
    await Promise.resolve();
    p.vm.flag = 0;
    p.vm.clickSearchBtn = true;
    p.d.querySelector('.nodata').hidden = false;
    return p;
}

test('receipt queue records only verified saved PDFs, never empty screenshots', async () => {
    const p = page();
    p.call('prepare');
    await p.submit();
    await p.complete();
    p.call('query-account');
    const state = p.d.__usbWebLauncherPsbcDetailQueryV1;
    assert.equal(state.savedAccounts.length, 0);
    p.save();
    assert.equal(state.savedAccounts.length, 1);
    assert.equal(state.savedAccounts[0].account, 'test-0002');
    p.call('pdf-saved');
    assert.equal(state.savedAccounts.length, 1);
    await p.submit(1);
    p.pending[1].resolve({ _RejCode: 'Y1400199DC000007' });
    await Promise.resolve();
    p.vm.flag = 0;
    p.vm.clickSearchBtn = true;
    p.d.querySelector('.nodata').hidden = false;
    assert.equal(p.call('empty-saved', { accountIndex: 1 }).status, 'query-complete');
    assert.equal(state.savedAccounts.length, 1);
    assert.equal(state.next, 2);
});

function screenshotGeometry(p) {
    const elements = [p.select.$el || p.d.querySelector('.zh-searchinpNew'), p.dates.$el,
        p.d.querySelector('.nodata')];
    elements.forEach((element, index) => {
        element.getBoundingClientRect = () => ({
            left: 20, top: 20 + index * 100, right: 420, bottom: 80 + index * 100, width: 400, height: 60
        });
    });
    p.d.elementFromPoint = (x, y) => elements.find(el => {
        const bounds = el.getBoundingClientRect();
        return y >= bounds.top && y <= bounds.bottom;
    }) || p.d.body;
}

for (const response of [
    { _RejCode: 'Y1400199DC000007' },
    { _RejCode: 'PSBC:Y1400199DC000007' },
    { _RejCode: '00000000', Total: 0, List: [] },
    { _RejCode: '00000000', TotCount: '0', List: [] }
]) test('fresh empty response is held for screenshot and saved acknowledgement: ' + JSON.stringify(response), async () => {
    const p = await emptyPage(response);
    assert.equal(p.call('query-account').status, 'query-empty');
    const result = p.call('query-account');
    assert.equal(result.companyName, 'Synthetic Company');
    assert.equal(result.accountLast4, '0507');
    assert.ok(!JSON.stringify(result).includes('synthetic-0507'));
    assert.equal(p.call('query-account', { accountIndex: 1 }).status, 'failed');
    screenshotGeometry(p);
    assert.equal(p.call('prepare-empty-screenshot').status, 'screenshot-positioned');
    assert.equal(p.call('validate-empty-screenshot').status, 'screenshot-ready');
    assert.equal(p.call('empty-saved').status, 'query-complete');
    assert.equal(p.vm.$axios.post, p.originalPost);
    await p.submit(1);
    assert.ok(p.log.includes('query:synthetic-0001'));
});

test('failed response and network errors never become no-data screenshots', async () => {
    const p = await emptyPage({ _RejCode: 'unexpected-error' });
    assert.equal(p.call('query-account').status, 'bank-error');
    const network = page();
    network.call('prepare');
    await network.submit();
    network.pending[0].reject(new Error('synthetic network failure'));
    await Promise.resolve();
    assert.equal(network.call('query-account').status, 'bank-error');
});

test('stale visible empty panel cannot prove a fresh empty query', async () => {
    const p = page();
    p.call('prepare');
    await p.submit();
    p.vm.flag = 0;
    p.vm.clickSearchBtn = true;
    p.d.querySelector('.nodata').hidden = false;
    assert.equal(p.call('query-account').status, 'waiting');
});

test('wrong request account, dates, page or duplicate request invalidate screenshot evidence', async () => {
    for (const patch of [
        { AcctNo: 'other' }, { BgnDate: '20260101' }, { EndDate: '20260131' }, { Current: 2 }, {}
    ]) {
        const p = await emptyPage();
        p.vm.$axios.post('/eweb/XAccTxDtlOutlQry.do', { ...p.pending[0].data, ...patch });
        assert.equal(p.call('query-account').status, 'bank-error');
    }
});

test('legacy detail request uses the same bound empty response evidence', async () => {
    const p = page(['synthetic-0507']);
    p.d.querySelector('#query').onclick = () => {
        p.log.push('query:synthetic-0507');
        p.vm.loadBgnDate = '20261001';
        p.vm.loadEndDate = '20261031';
        p.vm.$axios.post('/eweb/AMSortDetailQry.do', {
            AcNo: p.vm.AccountNo, BeginDate: '20261001', EndDate: '20261031', CurrentPage: 1
        });
    };
    p.call('prepare');
    await p.submit();
    p.pending[0].resolve({ _RejCode: 'Y1400199DC000007' });
    await Promise.resolve();
    p.vm.flag = 0;
    p.vm.clickSearchBtn = true;
    p.d.querySelector('.nodata').hidden = false;
    assert.equal(p.call('query-account').status, 'query-empty');
});

test('nonzero total or rows cannot be labeled empty', async () => {
    for (const response of [
        { _RejCode: '00000000', Total: 2, List: [] },
        { _RejCode: '00000000', Total: 0, List: [{}] },
        { _RejCode: '00000000', List: [] }
    ]) {
        const p = await emptyPage(response);
        assert.equal(p.call('query-account').status, 'waiting');
    }
});

test('screenshot requires matching identity, dates, panel and unobscured viewport', async () => {
    for (const mutate of [
        p => { p.vm.info.AcName = 'other'; },
        p => { p.vm.info.AcNo = 'other'; },
        p => { p.vm.form.time[0] = '20260101'; },
        p => { p.d.querySelector('.nodata').hidden = true; },
        p => { p.vm.loadEndDate = '20260101'; }
    ]) {
        const p = await emptyPage();
        p.call('query-account');
        screenshotGeometry(p);
        mutate(p);
        assert.notEqual(p.call('validate-empty-screenshot').status, 'screenshot-ready');
    }
    const p = await emptyPage();
    screenshotGeometry(p);
    p.call('prepare-empty-screenshot');
    p.w.innerHeight = 200;
    assert.equal(p.call('validate-empty-screenshot').status, 'screenshot-too-large');
    p.w.innerHeight = 800;
    p.d.elementFromPoint = () => p.d.createElement('div');
    assert.equal(p.call('validate-empty-screenshot').status, 'screenshot-too-large');
});

test('dispose restores scroll and observer, and late replies cannot resume run', async () => {
    const p = await emptyPage();
    p.vm.$el.scrollTop = 230;
    p.call('prepare-empty-screenshot');
    assert.equal(p.vm.$el.scrollTop, 0);
    p.call('dispose');
    assert.equal(p.vm.$el.scrollTop, 230);
    assert.equal(p.vm.$axios.post, p.originalPost);
    assert.equal(p.call('query-account').status, 'failed');
});

test('late response after disposal cannot affect a new run', async () => {
    const p = page(['synthetic-0507']);
    p.call('prepare');
    await p.submit();
    const old = p.pending[0];
    p.call('dispose');
    p.log.length = 0;
    p.call('prepare', { runId: 'new' });
    await p.submit(0, { runId: 'new' });
    old.resolve({ _RejCode: 'Y1400199DC000007' });
    await Promise.resolve();
    p.vm.flag = 0;
    p.vm.clickSearchBtn = true;
    p.d.querySelector('.nodata').hidden = false;
    assert.equal(p.call('query-account', { runId: 'new' }).status, 'waiting');
});

test('unrelated posts preserve their original promise and do not prove empty results', async () => {
    const p = page();
    p.call('prepare');
    await p.submit();
    const pending = p.vm.$axios.post('/eweb/Unrelated.do', {});
    p.pending[1].resolve({ _RejCode: 'Y1400199DC000007' });
    assert.equal((await pending)._RejCode, 'Y1400199DC000007');
    assert.equal(p.call('query-account').status, 'waiting');
});

test('queries every account in displayed order once and waits for PDF save before advancing', async () => {
    const p = page();
    assert.deepEqual(JSON.parse(JSON.stringify(p.call('prepare'))), { status: 'accounts-ready', accountCount: 2 });
    assert.equal((await p.submit()).status, 'waiting');
    assert.deepEqual(p.vm.form.time, ['20261001', '20261031']);
    assert.equal(p.vm.form.CurrCode, '156');
    for (let i = 0; i < 3; i++) assert.equal(p.call('query-account').status, 'waiting');
    assert.equal(p.call('query-account', { accountIndex: 1 }).status, 'failed');
    await p.complete();
    assert.equal(p.call('query-account').status, 'query-data');
    assert.equal(p.call('query-account', { accountIndex: 1 }).status, 'failed');
    p.save();
    assert.equal(p.call('query-account').status, 'query-complete');
    await p.submit(1);
    await p.complete();
    assert.equal(p.call('query-account', { accountIndex: 1 }).status, 'query-data');
    p.save(1);
    assert.deepEqual(p.log.filter(x => x.startsWith('query:')), ['query:test-0002', 'query:test-0001']);
    assert.equal(p.log.filter(x => x === 'download').length, 2);
    assert.equal(p.call('dispose').status, 'disposed');
    assert.equal(p.d.__usbWebLauncherPsbcDetailQueryV1, undefined);
});

test('single already-selected account still initializes it and submits only once', async () => {
    const p = page(['only-0001']);
    p.call('prepare');
    await p.submit();
    await p.complete();
    assert.equal(p.call('query-account').status, 'query-data');
    assert.equal(p.log.filter(x => x === 'load-account').length, 1);
    assert.equal(p.log.filter(x => x === 'query:only-0001').length, 1);
});

test('empty loaded list differs from list still loading', () => {
    const p = page([]);
    p.vm.AccountList = '';
    assert.equal(p.call('prepare').status, 'waiting');
    p.vm.AccountList = [];
    assert.equal(p.call('prepare').status, 'no-accounts');
});

test('initial date/account setup must settle and invalid indices cannot complete', () => {
    const p = page();
    p.vm.fastDateInitHandled = false;
    assert.equal(p.call('prepare').status, 'waiting');
    p.vm.fastDateInitHandled = true;
    p.vm.form.CurrCode = '';
    assert.equal(p.call('prepare').status, 'waiting');
    p.vm.form.CurrCode = '156';
    assert.equal(p.call('prepare').status, 'accounts-ready');
    for (const accountIndex of [-1, 2, 0.5])
        assert.equal(p.call('query-account', { accountIndex }).status, 'failed');
    assert.deepEqual(p.log, []);
});

test('actual dateControlRange markup prepares without the unused daterange-yhh component', () => {
    const p = page();
    assert.equal(p.d.querySelector('.daterange-yhh'), null);
    assert.equal(p.call('prepare').status, 'accounts-ready');
});

function attachInnerComponents(p) {
    p.dates.$el.__vue__ = { $options: { name: 'ElFormItem' }, $el: p.dates.$el, $parent: p.dates };
    for (const picker of p.pickers)
        picker.$el.__vue__ = { $options: { name: 'ElInput' }, $el: picker.$el, $parent: picker, type: 'text' };
}

test('shared DOM roots pointing at inner form/input components still query successfully', async () => {
    const p = page();
    attachInnerComponents(p);
    assert.equal(p.call('prepare').status, 'accounts-ready');
    await p.submit();
    await p.complete();
    assert.equal(p.call('query-account').status, 'query-data');
    assert.deepEqual(p.vm.form.time, ['20261001', '20261031']);
});

test('child rerenders may replace DOM owners without replacing the actual date controller', async () => {
    const p = page();
    p.call('prepare');
    const emit = p.pickers[0].$emit;
    p.pickers[0].$emit = function (...args) {
        emit.apply(this, args);
        attachInnerComponents(p);
    };
    await p.submit();
    await p.complete();
    assert.equal(p.call('query-account').status, 'query-data');
    assert.equal(p.log.filter(x => x === 'query:test-0002').length, 1);
});

test('a similarly named ancestor must own the exact date DOM root', () => {
    const p = page();
    attachInnerComponents(p);
    p.dates.$el = p.vm.$el;
    assert.equal(p.call('prepare').status, 'date-owner-unavailable');
    assert.deepEqual(p.log, []);
});

test('picker must belong to this date controller, not another date field', () => {
    const p = page();
    p.pickers[0].$parent = { ...p.dates };
    assert.equal(p.call('prepare').status, 'date-picker-owner-unavailable');
    assert.deepEqual(p.log, []);
});

test('missing, cyclic or overlong component ownership chains stop without mutation', () => {
    for (const mutate of [
        p => { p.pickers[0].$el.__vue__ = null; },
        p => {
            const inner = { $el: p.pickers[0].$el };
            inner.$parent = inner;
            p.pickers[0].$el.__vue__ = inner;
        },
        p => {
            let parent = p.pickers[0];
            for (let i = 0; i < 40; i++) parent = { $parent: parent };
            p.pickers[0].$el.__vue__ = parent;
        }
    ]) {
        const p = page();
        mutate(p);
        assert.equal(p.call('prepare').status, 'date-picker-owner-unavailable');
        assert.deepEqual(p.log, []);
    }
});

test('container ambiguity and missing date input have distinct bounded diagnostics', () => {
    const ambiguous = page();
    ambiguous.d.querySelector('.date-type-xyy').append(ambiguous.dates.$el.cloneNode(true));
    assert.equal(ambiguous.call('prepare').status, 'date-container-ambiguous');
    const missing = page();
    missing.pickers[1].$el.remove();
    assert.equal(missing.call('prepare').status, 'date-picker-count');
});

test('missing or incompatible date control is diagnosed once the page has initialized', () => {
    for (const [mutate, status] of [
        [p => p.d.querySelector('.daterange-xyy').remove(), 'date-container-missing'],
        [p => { p.d.querySelector('.daterange-xyy').className = 'daterange-yhh'; }, 'date-container-missing'],
        [p => { p.dates.changeDate = undefined; }, 'date-owner-unavailable'],
        [p => { p.dates.form = undefined; }, 'date-owner-unavailable']
    ]) {
        const p = page();
        mutate(p);
        assert.equal(p.call('prepare').status, status);
        assert.deepEqual(p.log, []);
    }
});

test('waits for date component mount and allowed year range', () => {
    const p = page();
    const range = p.d.querySelector('.daterange-xyy');
    range.hidden = true;
    p.vm.fastDateInitHandled = false;
    assert.equal(p.call('prepare').status, 'waiting');
    range.hidden = false;
    p.vm.fastDateInitHandled = true;
    p.dates.YearDays = '';
    assert.equal(p.call('prepare').status, 'waiting');
    p.dates.YearDays = '3652';
    assert.equal(p.call('prepare').status, 'accounts-ready');
});

test('waits for asynchronous start-date calculation before setting end date or querying', async () => {
    const p = page();
    let resolve;
    p.dates.getMonthDays = () => new Promise(r => { resolve = r; });
    p.call('prepare');
    await p.submit();
    assert.equal(p.log.filter(x => x === 'date-change:1').length, 1);
    assert.ok(!p.log.some(x => x.startsWith('1:input:') || x.startsWith('query:')));
    resolve(365);
    await Promise.resolve();
    await p.submit();
    assert.deepEqual(p.vm.form.time, ['20261001', '20261031']);
    assert.ok(p.log.includes('query:test-0002'));
    assert.equal(p.log.filter(x => x === 'date-change:1').length, 1);
});

test('failed date calculation stops without querying', async () => {
    const p = page();
    p.dates.getMonthDays = async () => { throw new Error('synthetic'); };
    p.call('prepare');
    assert.equal((await p.submit()).status, 'bank-error');
    assert.ok(!p.log.some(x => x.startsWith('query:')));
});

test('February query replaces the end date clamped by the bank start-date handler', async () => {
    const p = page();
    p.dates.getMonthDays = async () => 90;
    const dates = { startDate: '20260201', endDate: '20260228' };
    assert.equal(p.call('prepare', dates).status, 'accounts-ready');
    await p.submit(0, dates);
    assert.deepEqual(p.vm.form.time, ['20260201', '20260228']);
    assert.equal(p.dates.form.endTime, '2026-02-28');
    assert.ok(p.log.includes('query:test-0002'));
});

test('replaced date component or non-async handler stops before querying', async () => {
    for (const [mutate, status] of [
        [p => {
            const replacement = { ...p.dates };
            p.d.querySelector('.daterange-xyy').__vue__ = replacement;
            p.pickers.forEach(picker => { picker.$parent = replacement; });
        }, 'date-control-changed'],
        [p => { p.dates.changeDate = () => {}; }, 'date-handler-unavailable']
    ]) {
        const p = page();
        p.call('prepare');
        mutate(p);
        assert.equal((await p.submit()).status, status);
        assert.ok(!p.log.some(x => x.startsWith('query:')));
    }
});

test('disposed date calculation cannot resume automation', async () => {
    const p = page();
    let resolve;
    p.dates.getMonthDays = () => new Promise(r => { resolve = r; });
    p.call('prepare');
    await p.submit();
    p.call('dispose');
    resolve(365);
    await Promise.resolve();
    assert.equal(p.call('query-account').status, 'failed');
    assert.ok(!p.log.some(x => x.startsWith('1:input:') || x.startsWith('query:')));
});

for (const [name, mutate] of [
    ['duplicate accounts', p => { p.vm.accountList[1] = p.vm.accountList[0]; }],
    ['reordered accounts', p => p.vm.accountList.reverse()],
    ['removed account', p => p.vm.accountList.pop()],
    ['replacement component', p => { p.select.$parent = { ...p.vm }; }]
]) test(name + ' stops without a query', () => {
    const p = page();
    p.call('prepare');
    mutate(p);
    assert.equal(p.call('query-account').status, 'failed');
    assert.deepEqual(p.log, []);
});

test('waits for account change promise before editing dates', async () => {
    const p = page();
    let resolve;
    p.vm.changeAccno = () => new Promise(r => { resolve = r; });
    p.call('prepare');
    await p.submit();
    assert.ok(!p.log.some(x => x.includes(':input:')));
    resolve();
    await Promise.resolve();
    await p.submit();
    assert.ok(p.log.includes('query:test-0002'));
});

test('failed account loading does not query', async () => {
    const p = page();
    p.vm.changeAccno = async () => { throw new Error('synthetic'); };
    p.call('prepare');
    assert.equal((await p.submit()).status, 'bank-error');
    assert.ok(!p.log.some(x => x.startsWith('query:')));
});

test('ambiguous currency after account switch stops', async () => {
    const p = page();
    p.vm.CurrCodeList.push({ value: '840' });
    p.call('prepare');
    assert.equal((await p.submit()).status, 'currency-required');
    assert.ok(!p.log.some(x => x.startsWith('query:')));
});

for (const [startDate, endDate] of [
    ['20240201', '20240229'], ['20260201', '20260228'], ['20260101', '20260131'], ['20261201', '20261231']
]) test(`sets exact dates ${startDate}-${endDate}`, async () => {
    const p = page();
    const dates = { startDate, endDate };
    assert.equal(p.call('prepare', dates).status, 'accounts-ready');
    await p.submit(0, dates);
    assert.deepEqual(p.vm.form.time, [startDate, endDate]);
    assert.ok(p.log.includes('query:test-0002'));
});

test('rejected dates or ignored date model updates cannot query', async () => {
    for (const mutation of [
        p => { p.pickers[1].pickerOptions.disabledDate = () => true; },
        p => { p.pickers[0].$emit = () => {}; },
        p => { p.pickers[1].$emit = (event, value) => { p.pickers[1].value = value; }; }
    ]) {
        const p = page();
        mutation(p);
        p.call('prepare');
        assert.equal((await p.submit()).status, 'date-rejected');
        assert.ok(!p.log.some(x => x.startsWith('query:')));
    }
});

test('wrong origin, route, expiry, competing run, or month change cannot act', () => {
    const p = page();
    assert.equal(p.call('prepare', { expiresAt: 0 }).status, 'failed');
    assert.equal(p.call('prepare', { startDate: '20260230' }).status, 'date-rejected');
    p.call('prepare');
    assert.equal(p.call('query-account', { runId: 'other' }).status, 'failed');
    p.call('dispose', { runId: 'other' });
    assert.equal(p.call('query-account', { endDate: '20261030' }).status, 'failed');
    p.w.location.hash = '#/index';
    assert.equal(p.call('query-account').status, 'unsupported');
    assert.deepEqual(p.log, []);
    const foreign = new JSDOM('', { url: 'https://example.com', runScripts: 'outside-only' });
    assert.equal(foreign.window.eval(`(${script})`)({}).status, 'unsupported');
});

test('stale rows and no-data flags are not successful completion', async () => {
    const p = page();
    p.vm.tableData1 = [{ synthetic: true }];
    p.vm.clickSearchBtn = true;
    p.vm.downAccountNo = 'test-0002';
    p.call('prepare');
    await p.submit();
    p.vm.flag = 0;
    assert.equal(p.call('query-account').status, 'waiting');
    assert.equal(p.call('query-account', { accountIndex: 1 }).status, 'failed');
});

test('loading masks prevent completion; visible bank error stops it', async () => {
    const p = page();
    p.call('prepare');
    await p.submit();
    await p.complete();
    const mask = p.d.createElement('div');
    mask.className = 'el-loading-mask';
    p.d.body.append(mask);
    assert.equal(p.call('query-account').status, 'waiting');
    mask.className = 'el-message--error';
    assert.equal(p.call('query-account').status, 'bank-error');
});

test('result account/date mismatch cannot complete', async () => {
    const p = page();
    p.call('prepare');
    await p.submit();
    await p.complete();
    p.vm.downAccountNo = 'other';
    assert.equal(p.call('query-account').status, 'failed');
});

test('manual account or date changes stop; disabled query is never clicked', async () => {
    const p = page();
    p.call('prepare');
    p.d.querySelector('#query').disabled = true;
    await p.submit();
    assert.ok(!p.log.some(x => x.startsWith('query:')));
    p.vm.form.time[0] = '20260901';
    assert.equal(p.call('query-account').status, 'date-rejected');
    p.vm.AccountNo = 'other';
    assert.equal(p.call('query-account').status, 'failed');
});

test('dispose while account loading prevents any subsequent automation', async () => {
    const p = page();
    let finish;
    p.vm.changeAccno = () => new Promise(resolve => { finish = resolve; });
    p.call('prepare');
    await p.submit();
    p.call('dispose');
    finish();
    await Promise.resolve();
    assert.equal(p.call('query-account').status, 'failed');
    assert.ok(!p.log.some(x => x.includes(':input:') || x.startsWith('query:')));
});

test('replies never include account identifiers or transaction content', async () => {
    const p = page();
    const responses = [p.call('prepare'), await p.submit()];
    await p.complete();
    responses.push(p.call('query-account'));
    assert.ok(!JSON.stringify(responses).includes('test-'));
    assert.ok(responses.every(x => Object.keys(x).every(key =>
        ['status', 'accountCount', 'companyName', 'accountLast4'].includes(key))));
});

test('only the top all-PDF menu and ascending sort are clicked once', async () => {
    const p = page();
    p.call('prepare');
    await p.submit();
    await p.complete();
    assert.equal(p.call('query-account').status, 'query-data');
    assert.equal(p.call('download-pdf').status, 'waiting');
    assert.equal(p.call('download-pdf').status, 'pdf-started');
    assert.equal(p.call('download-pdf').status, 'pdf-started');
    assert.equal(p.call('pdf-saved').status, 'failed');
    p.anchor();
    assert.equal(p.call('validate-pdf-download', { downloadUri: p.blobUri }).status, 'pdf-verified');
    assert.equal(p.call('pdf-saved').status, 'query-complete');
    assert.equal(p.log.filter(x => x === 'download').length, 1);
    assert.equal(p.log.filter(x => x === 'sort').length, 1);
    assert.equal(p.d.__usbWebLauncherPsbcDetailQueryV1.downloadObserver, null);
});

test('automatic download permission requires an owned anchor and does not acknowledge saving', async () => {
    const p = page();
    p.call('prepare');
    await p.submit();
    await p.complete();
    p.call('query-account');
    assert.equal(p.call('validate-pdf-permission').status, 'failed');
    p.call('download-pdf');
    p.call('download-pdf');
    assert.equal(p.call('validate-pdf-permission').status, 'failed');
    p.anchor();
    assert.equal(p.call('validate-pdf-permission').status, 'pdf-permission-ready');
    assert.equal(p.call('pdf-saved').status, 'failed');
    p.vm.form.CurrCode = '840';
    assert.equal(p.call('validate-pdf-permission').status, 'failed');
});

test('fresh rows without a successful bound response cannot trigger PDF download', async () => {
    const p = page();
    p.call('prepare');
    await p.submit();
    p.vm.tableData1 = [{}];
    p.vm.Total = 1;
    p.vm.flag = 1;
    p.vm.clickSearchBtn = true;
    p.vm.downAccountNo = p.vm.AccountNo;
    assert.equal(p.call('query-account').status, 'waiting');
    assert.equal(p.call('download-pdf').status, 'failed');
    assert.ok(!p.log.includes('download'));
});

test('ambiguous menus, foreign dialogs and bank row limits stop without a download', async () => {
    for (const [mutate, status] of [
        [p => p.d.querySelector('.downlownNew').append(p.d.querySelector('#download').closest('.down-icon').cloneNode(true)),
            'pdf-menu-unavailable'],
        [p => { p.d.querySelector('.el-dialog__wrapper').hidden = false; }, 'bank-error'],
        [p => { p.vm.Total = p.d.__usbWebLauncherPsbcDetailQueryV1.responseTotal = 1001; }, 'pdf-limit']
    ]) {
        const p = page();
        p.call('prepare');
        await p.submit();
        await p.complete();
        mutate(p);
        const first = p.call('query-account');
        assert.equal(first.status === 'query-data' ? p.call('download-pdf').status : first.status, status);
        assert.ok(!p.log.includes('download'));
    }
});

test('wrong blob origin, filename, duplicate anchor or changed result cannot be saved', async () => {
    for (const mutate of [
        p => p.anchor('blob:https://example.com/12345678-1234-1234-1234-123456789abc'),
        p => p.anchor(p.blobUri, 'other.pdf'),
        p => { p.anchor(); p.anchor(); },
        p => { p.anchor(); p.vm.AccountNo = 'other'; },
        p => { p.anchor(); p.vm.info.AcName = 'Other company'; },
        p => { p.anchor(); p.vm.form.CurrCode = '840'; },
        p => { p.anchor(); p.vm.tableData1 = [{}]; },
        p => { p.anchor(); p.vm.form.PaymentUse = 'changed'; },
        p => { p.anchor(); p.vm.downLoadType = 3; },
        p => { p.anchor(); p.vm.orderBy = '0'; }
    ]) {
        const p = page();
        p.call('prepare');
        await p.submit();
        await p.complete();
        p.call('query-account');
        p.call('download-pdf');
        p.call('download-pdf');
        mutate(p);
        assert.notEqual(p.call('validate-pdf-permission').status, 'pdf-permission-ready');
        assert.notEqual(p.call('validate-pdf-download', { downloadUri: p.blobUri }).status, 'pdf-verified');
        assert.notEqual(p.call('pdf-saved').status, 'query-complete');
        assert.equal(p.call('query-account', { accountIndex: 1 }).status, 'failed');
    }
});

test('unrelated URI is not verified and disposal removes the anchor observer', async () => {
    const p = page();
    p.call('prepare');
    await p.submit();
    await p.complete();
    p.call('query-account');
    p.call('download-pdf');
    p.call('download-pdf');
    p.anchor();
    assert.equal(p.call('validate-pdf-download', { downloadUri: p.blobUri + 'other' }).status, 'failed');
    const state = p.d.__usbWebLauncherPsbcDetailQueryV1;
    p.call('dispose');
    assert.equal(state.downloadObserver, null);
    p.anchor();
    assert.equal(state.downloadFailed, undefined);
});
