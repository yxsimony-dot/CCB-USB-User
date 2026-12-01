const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { JSDOM } = require('jsdom');
const script = fs.readFileSync(path.join(__dirname,
    '../../src/UsbWebLauncher.App/Browser/PsbcExportNavigation.js'), 'utf8');
const homeRoute = '#/index';
const detailsRoute = '#/eBank/AccManage/AccQ/DetailedQ';

function page(hash = '#/workbench') {
    const dom = new JSDOM(`
        <div class="menu-header-div-new"><div class="ui-menu-item" id="home"><span>首页</span></div>
        <div class="ui-menu-item" id="accounts"><span>账户管理</span></div></div>
        <div class="ui-submenu-popover-new" style="display:none"><div class="ui-submenu-list"><div>
          <div class="ui-submenu-item ui-submenu-up"><span>账户查询<i style="display:none">热门</i><i>推荐</i></span></div>
          <div><div class="ui-submenu-item" id="details"><span>明细查询<i style="display:none">热门</i></span></div>
          <div class="ui-submenu-item" id="advanced"><span>高级明细查询</span></div></div>
        </div></div></div>
        <div class="d2-theme-container-main"><button id="query">查询</button><button id="download">下载</button></div>
        <div id="bottom-home">首页</div>`,
        { url: 'https://corpebank.psbc.com/' + hash, runScripts: 'outside-only', pretendToBeVisual: true });
    const w = dom.window, d = w.document;
    w.HTMLElement.prototype.getClientRects = function () { return [{ width: 100, height: 30 }]; };
    w.HTMLElement.prototype.getBoundingClientRect = function () {
        return { left: 0, top: 0, right: 100, bottom: 30, width: 100, height: 30 };
    };
    const clicks = [];
    for (const id of ['home', 'accounts', 'details', 'advanced', 'query', 'download', 'bottom-home'])
        d.getElementById(id).addEventListener('click', () => clicks.push(id));
    d.getElementById('accounts').addEventListener('mouseenter', () => {
        clicks.push('hover-accounts');
        const panel = d.querySelector('.ui-submenu-popover-new');
        panel.classList.add('visible');
        panel.style.display = '';
    });
    const run = w.eval(`(${script})`);
    return { w, d, clicks,
        call: (operation, extra = {}) => run({ operation, runId: 'test-run',
            expiresAt: Date.now() + 3000, ...extra }).status,
        homeReady() {
            w.location.hash = homeRoute;
            d.getElementById('home').classList.add('is-active');
        }
    };
}

function bounds(element, left, top, right, bottom) {
    element.getBoundingClientRect = () => ({
        left, top, right, bottom, width: right - left, height: bottom - top
    });
}

function paginatedAccounts(p, overflow = 'hidden') {
    const header = p.d.querySelector('.menu-header-div-new');
    const wrap = p.d.createElement('div');
    wrap.className = 'ui-menu-pages-wrap';
    wrap.style.overflowX = overflow;
    bounds(wrap, 0, 0, 600, 40);
    header.append(wrap);
    const first = p.d.createElement('div');
    const second = p.d.createElement('div');
    first.className = second.className = 'ui-menu-content';
    wrap.append(first, second);
    const account = p.d.getElementById('accounts');
    const duplicate = account.cloneNode(true);
    duplicate.id = 'off-page-accounts';
    duplicate.addEventListener('mouseenter', () => p.clicks.push('hover-off-page'));
    first.append(account);
    second.append(duplicate);
    bounds(account, 180, 10, 260, 30);
    // Still inside the document viewport, but outside the menu's clipping area.
    bounds(duplicate, 610, 10, 690, 30);
    return { wrap, account, duplicate };
}

function openHome(p) {
    assert.equal(p.call('ensure-home'), 'waiting');
    p.homeReady();
    assert.equal(p.call('ensure-home'), 'home-ready');
}

test('receipt navigation uses exact electronic receipt group and entry', () => {
    const p = page(detailsRoute);
    const group = p.d.createElement('div');
    group.innerHTML = '<div class="ui-submenu-item ui-submenu-up"><span>电子回单</span></div>' +
        '<div class="ui-submenu-item" id="receipts"><span>电子回单打印</span></div>' +
        '<div class="ui-submenu-item"><span>电子回单校验</span></div>';
    p.d.querySelector('.ui-submenu-list').append(group);
    p.d.querySelector('#receipts').onclick = () => {
        p.clicks.push('receipts');
        p.w.location.hash = '#/eBank/AccManage/ElectReceipt/ERetOrderPrint';
    };
    openHome(p);
    assert.equal(p.call('open-receipts'), 'waiting');
    assert.equal(p.call('open-receipts'), 'waiting');
    assert.equal(p.call('open-receipts'), 'receipts-ready');
    assert.deepEqual(p.clicks, ['home', 'hover-accounts', 'receipts']);
    assert.equal(p.call('open-details'), 'failed');
});

test('top home then account hover then exact detail menu; no query or download', () => {
    const p = page();
    assert.equal(p.call('ensure-home'), 'waiting');
    for (let i = 0; i < 3; i++) assert.equal(p.call('ensure-home'), 'waiting');
    assert.deepEqual(p.clicks, ['home']);
    assert.equal(p.call('open-details'), 'failed');
    p.homeReady();
    assert.equal(p.call('ensure-home'), 'home-ready');
    assert.equal(p.call('open-details'), 'waiting');
    assert.equal(p.call('open-details'), 'waiting');
    for (let i = 0; i < 3; i++) assert.equal(p.call('open-details'), 'waiting');
    p.w.location.hash = detailsRoute;
    assert.equal(p.call('open-details'), 'details-ready');
    assert.equal(p.call('open-details'), 'details-ready');
    assert.deepEqual(p.clicks, ['home', 'hover-accounts', 'details']);
    assert.equal(p.call('dispose'), 'disposed');
    assert.deepEqual(p.clicks, ['home', 'hover-accounts', 'details']);
});

test('account menu replacement is re-hovered before opening exact detail entry', () => {
    const p = page();
    openHome(p);
    assert.equal(p.call('open-details'), 'waiting');

    const panel = p.d.querySelector('.ui-submenu-popover-new');
    panel.classList.remove('visible');
    panel.style.display = 'none';
    const replacement = p.d.getElementById('accounts').cloneNode(true);
    replacement.addEventListener('mouseenter', () => {
        p.clicks.push('hover-replacement');
        panel.classList.add('visible');
        panel.style.display = '';
    });
    p.d.getElementById('accounts').replaceWith(replacement);

    assert.equal(p.call('open-details'), 'waiting');
    assert.equal(p.call('open-details'), 'waiting');
    assert.deepEqual(p.clicks, ['home', 'hover-accounts', 'hover-replacement', 'details']);
});

for (const overflow of ['hidden', 'clip', 'auto', 'scroll']) {
    test(`paginated account menu ignores a duplicate clipped by overflow ${overflow}`, () => {
        const p = page();
        paginatedAccounts(p, overflow);
        openHome(p);
        assert.equal(p.call('open-details'), 'waiting');
        assert.equal(p.call('open-details'), 'waiting');
        p.w.location.hash = detailsRoute;
        assert.equal(p.call('open-details'), 'details-ready');
        assert.deepEqual(p.clicks, ['home', 'hover-accounts', 'details']);
    });
}

test('paginated account menu also opens exact receipt entry', () => {
    const p = page();
    paginatedAccounts(p);
    const group = p.d.createElement('div');
    group.innerHTML = '<div class="ui-submenu-item ui-submenu-up"><span>电子回单</span></div>' +
        '<div class="ui-submenu-item" id="receipts"><span>电子回单打印</span></div>';
    p.d.querySelector('.ui-submenu-list').append(group);
    p.d.getElementById('receipts').onclick = () => {
        p.clicks.push('receipts');
        p.w.location.hash = '#/eBank/AccManage/ElectReceipt/ERetOrderPrint';
    };
    openHome(p);
    assert.equal(p.call('open-receipts'), 'waiting');
    assert.equal(p.call('open-receipts'), 'waiting');
    assert.equal(p.call('open-receipts'), 'receipts-ready');
    assert.deepEqual(p.clicks, ['home', 'hover-accounts', 'receipts']);
});

test('two actually visible account entries still fail closed', () => {
    const p = page();
    const { duplicate } = paginatedAccounts(p);
    bounds(duplicate, 300, 10, 380, 30);
    openHome(p);
    assert.equal(p.call('open-details'), 'ambiguous');
    assert.deepEqual(p.clicks, ['home']);
});

test('account copies outside the browser viewport do not count', () => {
    const p = page();
    const { wrap, duplicate } = paginatedAccounts(p, 'visible');
    bounds(wrap, 0, 0, 3000, 40);
    bounds(duplicate, p.w.innerWidth, 10, p.w.innerWidth + 80, 30);
    openHome(p);
    assert.equal(p.call('open-details'), 'waiting');
    assert.deepEqual(p.clicks, ['home', 'hover-accounts']);
});

test('vertical clipping excludes an off-page account copy', () => {
    const p = page();
    const { wrap, duplicate } = paginatedAccounts(p, 'visible');
    wrap.style.overflowY = 'hidden';
    bounds(duplicate, 180, 40, 260, 60);
    openHome(p);
    assert.equal(p.call('open-details'), 'waiting');
    assert.deepEqual(p.clicks, ['home', 'hover-accounts']);
});

test('clipped home copy cannot make the top home ambiguous', () => {
    const p = page();
    const { wrap } = paginatedAccounts(p);
    const duplicate = p.d.getElementById('home').cloneNode(true);
    wrap.append(duplicate);
    bounds(duplicate, 610, 10, 690, 30);
    openHome(p);
    assert.deepEqual(p.clicks, ['home']);
});

test('only clipped account entries wait without hovering any entry', () => {
    const p = page();
    const { account } = paginatedAccounts(p);
    bounds(account, -100, 10, 0, 30);
    openHome(p);
    assert.equal(p.call('open-details'), 'waiting');
    assert.deepEqual(p.clicks, ['home']);
});

test('already home still clicks the top home once', () => {
    const p = page(homeRoute);
    p.homeReady();
    openHome(p);
    assert.deepEqual(p.clicks, ['home']);
});

test('home route alone is not enough while inactive or loading', () => {
    const p = page();
    p.call('ensure-home');
    p.w.location.hash = homeRoute;
    assert.equal(p.call('ensure-home'), 'waiting');
    p.homeReady();
    const loading = p.d.createElement('div');
    loading.className = 'el-loading-mask';
    p.d.body.append(loading);
    assert.equal(p.call('ensure-home'), 'waiting');
    loading.remove();
    assert.equal(p.call('ensure-home'), 'home-ready');
});

for (const [name, mutate, status] of [
    ['duplicate', p => p.d.querySelector('.menu-header-div-new').append(p.d.getElementById('home').cloneNode(true)), 'ambiguous'],
    ['hidden', p => { p.d.getElementById('home').style.display = 'none'; }, 'waiting'],
    ['disabled', p => p.d.getElementById('home').setAttribute('aria-disabled', 'true'), 'failed'],
    ['missing', p => p.d.getElementById('home').remove(), 'waiting']
]) test(`${name} top home never falls back to bottom home`, () => {
    const p = page();
    mutate(p);
    assert.equal(p.call('ensure-home'), status);
    assert.deepEqual(p.clicks, []);
});

for (const [name, mutate, status] of [
    ['duplicate', p => p.d.getElementById('details').parentElement.append(p.d.getElementById('details').cloneNode(true)), 'ambiguous'],
    ['disabled', p => p.d.getElementById('details').classList.add('is-disabled'), 'failed'],
    ['missing', p => p.d.getElementById('details').remove(), 'waiting'],
    ['wrong group', p => { p.d.querySelector('.ui-submenu-up span').textContent = '单位结算卡'; }, 'waiting']
]) test(`${name} detail entry never clicks advanced query or another group`, () => {
    const p = page();
    openHome(p);
    p.call('open-details');
    mutate(p);
    assert.equal(p.call('open-details'), status);
    assert.deepEqual(p.clicks, ['home', 'hover-accounts']);
});

test('login and foreign origin are rejected', () => {
    const p = page('#/login');
    assert.equal(p.call('ensure-home'), 'unsupported');
    p.w.history.replaceState(null, '', '/other#/index');
    assert.equal(p.call('ensure-home'), 'unsupported');
    assert.deepEqual(p.clicks, []);
    const dom = new JSDOM('', { url: 'https://example.com/#/index', runScripts: 'outside-only' });
    assert.equal(dom.window.eval(`(${script})`)({ operation: 'ensure-home' }).status, 'unsupported');
});

test('expired requests and competing runs cannot click or dispose active run', () => {
    const p = page();
    assert.equal(p.call('ensure-home', { expiresAt: 0 }), 'failed');
    assert.deepEqual(p.clicks, []);
    openHome(p);
    assert.equal(p.call('open-details', { runId: 'other-run' }), 'failed');
    p.call('dispose', { runId: 'other-run' });
    assert.equal(p.call('ensure-home'), 'home-ready');
    assert.deepEqual(p.clicks, ['home']);
});

test('leaving home before the detail click stops navigation', () => {
    const p = page();
    openHome(p);
    p.call('open-details');
    p.w.location.hash = '#/workbench';
    assert.equal(p.call('open-details'), 'failed');
    assert.deepEqual(p.clicks, ['home', 'hover-accounts']);
});

test('detail route must finish loading before success', () => {
    const p = page();
    openHome(p);
    p.call('open-details');
    p.call('open-details');
    p.w.location.hash = detailsRoute;
    const loading = p.d.createElement('div');
    loading.className = 'el-loading-mask';
    p.d.body.append(loading);
    assert.equal(p.call('open-details'), 'waiting');
    loading.remove();
    assert.equal(p.call('open-details'), 'details-ready');
});
