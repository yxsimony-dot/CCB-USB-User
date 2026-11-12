const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { JSDOM } = require('jsdom');

const html = fs.readFileSync(path.join(__dirname,
    '../UsbWebLauncher.Tests/TestData/secure-input-lab.html'), 'utf8');

function fixture(t, mode = 'capture') {
    const dom = new JSDOM(html, { runScripts: 'outside-only', pretendToBeVisual: true });
    t.after(() => dom.window.close());
    const w = dom.window;
    w.document.hasFocus = () => true;
    let timer;
    w.setTimeout = callback => { timer = callback; return 1; };
    w.clearTimeout = () => { timer = undefined; };
    w.eval(w.document.querySelector('script').textContent);
    w.lab.configure(mode);
    assert.equal(w.lab.prepare(), true);
    return {
        w, lab: w.lab,
        field: w.document.getElementById('capture'),
        mask: w.document.getElementById('mask'),
        completeActivation: () => { if (timer) timer(); }
    };
}

test('lab rejects script-dispatched keys instead of fabricating accepted input', t => {
    const p = fixture(t);
    for (const key of 'Test123!') {
        p.field.dispatchEvent(new p.w.KeyboardEvent('keydown', { key, bubbles: true }));
    }
    assert.equal(p.lab.check(), 'empty');
    assert.equal(p.lab.observation().sawTrustedKey, false);
    assert.equal(p.lab.submit(), 'failed');
    assert.equal(p.lab.observation().clicked, false);
    assert.equal(p.lab.observation().physicalCodesMatch, false);
});

test('lab rejects script-supplied physical codes as evidence of native input', t => {
    const p = fixture(t, 'code-capture');
    p.field.dispatchEvent(new p.w.KeyboardEvent('keydown',
        { key: 'T', code: 'KeyT', shiftKey: true, bubbles: true }));
    assert.equal(p.lab.check(), 'empty');
    assert.equal(p.lab.observation().physicalCodesMatch, false);
    assert.equal(p.lab.submit(), 'failed');
});

test('lab does not treat manually changed mask text as input acceptance', t => {
    const p = fixture(t);
    p.mask.textContent = '********';
    assert.equal(p.lab.check(), 'empty');
    assert.equal(p.lab.submit(), 'failed');
});

test('lab separates control focus from synthetic asynchronous readiness', t => {
    const p = fixture(t, 'delayed');
    assert.equal(p.w.document.activeElement, p.field);
    assert.equal(p.lab.isReady(), false);
    p.completeActivation();
    assert.equal(p.lab.isReady(), true);
    assert.equal(p.lab.check(), 'empty');
});

test('lab release cancels delayed activation and relinquishes field focus', t => {
    const p = fixture(t, 'delayed');
    p.lab.release();
    p.completeActivation();
    assert.equal(p.lab.isReady(), false);
    assert.equal(p.lab.check(), 'control-focus-lost');
    assert.equal(p.lab.submit(), 'failed');
});

test('lab never-ready control cannot become ready or submit without reception', t => {
    const p = fixture(t, 'never-ready');
    p.completeActivation();
    assert.equal(p.lab.isReady(), false);
    assert.equal(p.lab.submit(), 'failed');
});

test('lab cannot reset or reconfigure a started attempt', t => {
    const p = fixture(t);
    assert.equal(p.lab.prepare(), false);
    assert.throws(() => p.lab.configure('native'), /Invalid lab setup/);
});
