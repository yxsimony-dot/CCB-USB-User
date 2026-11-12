const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { JSDOM } = require('jsdom');
const script = fs.readFileSync(path.join(__dirname, '../../src/UsbWebLauncher.App/Browser/PsbcCertificateLogin.js'), 'utf8');

function page(url = 'https://corpebank.psbc.com/#/login') {
    const dom = new JSDOM(`<div id="tab-ukeyLogin" aria-selected="true">UKey</div>
        <div id="pane-ukeyLogin"><form>
        <div class="el-input"><input value="TEST-CUSTOMER"><span class="el-input__prefix">&#23458;&#25143;&#32534;&#21495;</span></div>
        <div class="el-input"><input value="TEST-USER"><span class="el-input__prefix">&#30331; &#24405; &#21517;</span></div>
        <div class="vx-pwd"><div class="pwd-prefix"><span>&#30331;&#24405;&#23494;&#30721;</span></div>
        <div id="ukeyLogin"><div id="ukeyLogin_div" tabindex="0" isbusy="0"><div id="ukeyLogin_input"></div></div></div></div>
        <button type="button" class="loginbtn">&#30331;&#24405;</button></form></div>`,
        { url, runScripts: 'outside-only', pretendToBeVisual: true });
    const w = dom.window;
    w.HTMLElement.prototype.getClientRects = function () { return [{ width: 100, height: 30 }]; };
    let focus = true, clicks = 0, captures = 0;
    w.document.hasFocus = () => focus;
    w.g_input_connectFlag = 1;
    w.g_stopSendRequest = 1;
    const password = w.document.querySelector('#ukeyLogin_div');
    const mask = w.document.querySelector('#ukeyLogin_input');
    const button = w.document.querySelector('button');
    password.addEventListener('focus', () => {
        captures++; password.setAttribute('isbusy', '1'); w.g_stopSendRequest = 0;
    });
    password.addEventListener('blur', () => {
        password.setAttribute('isbusy', '0'); w.g_stopSendRequest = 1;
    });
    button.addEventListener('click', () => { clicks++; });
    const run = w.eval(`(${script})`);
    const response = (operation, extra = {}) => run({ operation, ticket: 'test-ticket', length: 8, ...extra });
    const call = (operation, extra = {}) => response(operation, extra).status;
    return { w, password, mask, button, call, response,
        get clicks() { return clicks; }, get captures() { return captures; },
        loseFocus() { focus = false; },
        fill() { mask.textContent = '\u25cf'.repeat(8); } };
}

test('manual handoff focuses once without filling, submitting or releasing capture', () => {
    const p = page();
    assert.equal(p.call('manual-inspect'), 'ready');
    assert.equal(p.captures, 0);
    assert.equal(p.call('manual-focus'), 'focused');
    assert.equal(p.mask.textContent, '');
    assert.equal(p.w.document.activeElement, p.password);
    for (const op of ['manual-focus', 'manual-inspect', 'prepare', 'inspect', 'submit', 'release'])
        assert.notEqual(p.call(op), 'focused');
    assert.equal(p.w.document.activeElement, p.password);
    assert.equal(p.captures, 1);
    assert.equal(p.clicks, 0);
    p.password.blur();
    assert.notEqual(p.call('manual-focus'), 'focused');
    assert.equal(p.captures, 1);
});

test('manual handoff waits for a delayed control and connected service without activation', () => {
    const p = page();
    const parent = p.password.parentElement;
    p.password.remove();
    assert.equal(p.call('manual-inspect'), 'waiting');
    parent.append(p.password);
    p.w.g_input_connectFlag = 0;
    assert.equal(p.call('manual-inspect'), 'waiting');
    p.w.g_input_connectFlag = 1;
    assert.equal(p.call('manual-inspect'), 'ready');
    assert.equal(p.call('manual-focus'), 'focused');
    assert.equal(p.captures, 1);
    assert.equal(p.clicks, 0);
});

for (const [reason, mutate] of [
    ['existing input', p => p.fill()],
    ['account focus', p => p.w.document.querySelector('input').focus()],
    ['password already focused', p => p.password.focus()],
    ['duplicate control', p => p.password.parentElement.append(p.password.cloneNode(true))],
    ['wrong route', p => { p.w.location.hash = '/index'; }]
]) {
    test(`manual handoff preserves ${reason}`, () => {
        const p = page();
        mutate(p);
        const active = p.w.document.activeElement, mask = p.mask.textContent, captures = p.captures;
        assert.notEqual(p.call('manual-inspect'), 'ready');
        assert.notEqual(p.call('manual-focus'), 'focused');
        assert.equal(p.w.document.activeElement, active);
        assert.equal(p.mask.textContent, mask);
        assert.equal(p.captures, captures);
        assert.equal(p.clicks, 0);
    });
}

for (const [reason, mutate] of [
    ['lost document focus', p => p.loseFocus()],
    ['user selected account', p => p.w.document.querySelector('input').focus()],
    ['user selected password', p => p.password.focus()],
    ['user entered input', p => p.fill()],
    ['account changed', p => { p.w.document.querySelector('input').value = 'CHANGED'; }],
    ['control replaced', p => p.password.replaceWith(p.password.cloneNode(true))],
    ['route changed', p => { p.w.location.hash = '/index'; }]
]) {
    test(`manual focus rejects stale readiness after ${reason}`, () => {
        const p = page();
        assert.equal(p.call('manual-inspect'), 'ready');
        mutate(p);
        const active = p.w.document.activeElement, mask = p.mask.textContent, captures = p.captures;
        assert.notEqual(p.call('manual-focus'), 'focused');
        assert.equal(p.w.document.activeElement, active);
        assert.equal(p.mask.textContent, mask);
        assert.equal(p.captures, captures);
        assert.equal(p.clicks, 0);
    });
}

test('manual focus consumes its attempt before reentrant bank focus handlers run', () => {
    const p = page();
    p.password.addEventListener('focus', () => {
        assert.notEqual(p.call('manual-focus'), 'focused');
        assert.notEqual(p.call('manual-inspect'), 'ready');
    });
    p.call('manual-inspect');
    assert.equal(p.call('manual-focus'), 'focused');
    assert.equal(p.captures, 1);
    assert.equal(p.clicks, 0);
});

test('activates the bank control, waits for secure mask and clicks once without a script PIN', () => {
    const p = page();
    assert.equal(p.call('inspect'), 'ready');
    assert.equal(p.call('prepare'), 'focused');
    assert.equal(p.call('check'), 'empty');
    p.fill();
    assert.equal(p.call('check'), 'filled');
    assert.equal(p.call('submit'), 'submitted');
    assert.equal(p.clicks, 1);
    assert.equal(p.captures, 1);
    assert.equal(p.w.g_stopSendRequest, 1);
    assert.notEqual(p.call('submit'), 'submitted');
    assert.notEqual(p.call('inspect', { ticket: 'new-ticket' }), 'ready');
});

for (const url of ['http://corpebank.psbc.com/#/login', 'https://corpebankq.psbc.com/#/login',
    'https://corpebankcdn.psbc.com/dist/index.html#/login', 'https://corpebank.psbc.com.evil.invalid/#/login',
    'https://corpebank.psbc.com:444/#/login', 'https://user@corpebank.psbc.com/#/login',
    'https://corpebank.psbc.com/#/index', 'https://corpebank.psbc.com/#/login?tab=userLogin',
    'https://corpebank.psbc.com/?redirect=x#/login', 'https://corpebank.psbc.com/#/login?tab=ukeyLogin&tab=userLogin',
    'https://corpebank.psbc.com/#https://other.invalid/login', 'https://corpebank.psbc.com/#//other.invalid/login']) {
    test(`rejects non-professional-login address ${url}`, () => {
        const p = page(url);
        assert.equal(p.call('inspect'), 'unsupported');
        assert.equal(p.captures, 0);
    });
}
test('allows explicit professional tab', () => {
    assert.equal(page('https://corpebank.psbc.com/#/login?tab=ukeyLogin').call('inspect'), 'ready');
});
for (const mutate of [
    p => p.loseFocus(),
    p => { p.w.document.querySelector('input').value = 'CHANGED'; },
    p => { p.w.document.querySelector('#tab-ukeyLogin').setAttribute('aria-selected', 'false'); },
    p => { p.w.location.hash = '/index'; },
    p => { p.password.blur(); },
    p => { p.button.disabled = true; },
    p => { p.button.classList.add('is-loading'); },
    p => { p.mask.textContent += '*'; },
    p => { p.mask.textContent = 'not-a-mask'; },
    p => { p.w.document.querySelector('form').style.display = 'none'; },
    p => { p.password.replaceWith(p.password.cloneNode(true)); }
]) {
    test('changed page/account/focus/input prevents submission', () => {
        const p = page();
        p.call('inspect'); p.call('prepare'); p.fill(); mutate(p);
        assert.notEqual(p.call('submit'), 'submitted');
        assert.equal(p.clicks, 0);
    });
}
test('never overwrites manual input or restarts an input attempt', () => {
    const p = page();
    p.fill();
    assert.equal(p.call('inspect'), 'unsupported');
    p.mask.textContent = '';
    p.call('inspect'); p.call('prepare');
    assert.notEqual(p.call('prepare'), 'focused');
    assert.notEqual(p.call('inspect', { ticket: 'another' }), 'ready');
    assert.equal(p.captures, 1);
});
test('incomplete secure input does not submit', () => {
    const p = page();
    p.call('inspect'); p.call('prepare');
    p.mask.textContent = '*';
    assert.equal(p.call('check'), 'pending');
    assert.equal(p.call('submit'), 'failed');
    assert.equal(p.clicks, 0);
});
test('missing service and empty account wait without starting capture', () => {
    const p = page();
    p.w.g_input_connectFlag = 0;
    assert.equal(p.call('inspect'), 'waiting');
    p.w.g_input_connectFlag = 1;
    p.w.document.querySelector('input').value = '';
    assert.equal(p.call('inspect'), 'waiting');
    assert.equal(p.captures, 0);
});
test('release only blurs the ticketed control, even after account or route change', () => {
    const p = page();
    p.call('inspect'); p.call('prepare');
    p.w.location.hash = '/index';
    p.call('release', { ticket: 'wrong' });
    assert.equal(p.w.g_stopSendRequest, 0);
    p.call('release');
    assert.equal(p.w.g_stopSendRequest, 1);
});
test('blur callback changing account prevents button click', () => {
    const p = page();
    p.call('inspect'); p.call('prepare'); p.fill();
    p.password.addEventListener('blur', () => { p.w.document.querySelector('input').value = 'OTHER'; });
    assert.equal(p.call('submit'), 'failed');
    assert.equal(p.clicks, 0);
});
test('blur callback replacing account nodes prevents button click', () => {
    const p = page();
    p.call('inspect'); p.call('prepare'); p.fill();
    p.password.addEventListener('blur', () => {
        const account = p.w.document.querySelector('input');
        account.replaceWith(account.cloneNode(true));
    });
    assert.equal(p.call('submit'), 'failed');
    assert.equal(p.clicks, 0);
});
test('duplicate secure controls are rejected', () => {
    const p = page();
    p.password.parentElement.append(p.password.cloneNode(true));
    assert.equal(p.call('inspect'), 'unsupported');
    assert.equal(p.captures, 0);
});

for (const [reason, mutate] of [
    ['document-focus-lost', p => p.loseFocus()],
    ['control-focus-lost', p => p.password.blur()],
    ['capture-inactive', p => p.password.setAttribute('isbusy', '0')],
    ['capture-stopped', p => { p.w.g_stopSendRequest = 1; }],
    ['page-target-changed', p => { p.w.document.querySelector('input').value = 'SYNTHETIC-SECRET'; }],
    ['page-target-changed', p => { p.password.replaceWith(p.password.cloneNode(true)); }],
    ['page-not-ready', p => { p.w.g_input_connectFlag = 0; }],
    ['page-not-ready', p => { p.button.disabled = true; }],
    ['page-unsupported', p => { p.w.location.hash = '/index'; }],
    ['page-unsupported', p => { p.password.parentElement.append(p.password.cloneNode(true)); }],
    ['invalid-feedback', p => { p.mask.textContent = 'SYNTHETIC-SECRET'; }],
    ['invalid-feedback', p => { p.mask.textContent = '*'.repeat(9); }],
    ['script-failed', p => { p.w.document.hasFocus = () => { throw new Error('SYNTHETIC-SECRET'); }; }]
]) {
    test(`check reports ${reason} without values or additional side effects`, () => {
        const p = page();
        p.call('inspect'); p.call('prepare');
        mutate(p);
        const response = p.response('check');
        assert.deepEqual(JSON.parse(JSON.stringify(response)), { status: reason });
        assert.equal(p.captures, 1);
        assert.equal(p.clicks, 0);
        assert.notEqual(p.call('submit'), 'submitted');
        assert.equal(p.clicks, 0);
    });
}

test('check distinguishes attempt state and invalid requests without activating or resubmitting', () => {
    const p = page();
    p.call('inspect');
    assert.equal(p.call('check'), 'attempt-not-started');
    assert.equal(p.captures, 0);
    p.call('prepare');
    for (const length of [0, 5, 21, 8.5, 'SYNTHETIC-SECRET'])
        assert.equal(p.call('check', { length }), 'invalid-request');
    assert.equal(p.call('check', { ticket: 'other' }), 'page-target-changed');
    p.fill();
    assert.equal(p.call('submit'), 'submitted');
    assert.equal(p.call('check'), 'attempt-submitted');
    assert.equal(p.clicks, 1);
    assert.equal(p.captures, 1);
});

test('check leaves stopped capture and existing feedback untouched', () => {
    const p = page();
    p.call('inspect'); p.call('prepare'); p.fill();
    p.w.g_stopSendRequest = 1;
    for (let i = 0; i < 3; i++) assert.equal(p.call('check'), 'capture-stopped');
    assert.equal(p.w.g_stopSendRequest, 1);
    assert.equal(p.mask.textContent, '\u25cf'.repeat(8));
    assert.equal(p.captures, 1);
    assert.equal(p.clicks, 0);
});

test('button invocation failure remains unknown and consumes the submission budget', () => {
    const p = page();
    p.call('inspect'); p.call('prepare'); p.fill();
    let calls = 0;
    p.button.click = () => {
        calls++;
        throw new Error('SYNTHETIC_SECRET');
    };
    assert.equal(p.call('submit'), 'submission-unknown');
    assert.notEqual(p.call('submit'), 'submitted');
    assert.notEqual(p.call('prepare'), 'focused');
    assert.notEqual(p.call('inspect', { ticket: 'new-ticket' }), 'ready');
    assert.equal(calls, 1);
    assert.equal(p.captures, 1);
});

test('synchronous callback cannot submit again while original click is in progress', () => {
    const p = page();
    p.call('inspect'); p.call('prepare'); p.fill();
    let calls = 0;
    p.button.click = () => {
        calls++;
        assert.notEqual(p.call('submit'), 'submitted');
        assert.notEqual(p.call('inspect', { ticket: 'reentrant' }), 'ready');
    };
    assert.equal(p.call('submit'), 'submitted');
    assert.equal(calls, 1);
    assert.equal(p.captures, 1);
});
