// Local Vue/Element runtime only. No live bank session or network requests.
const fs = require('node:fs');
const path = require('node:path');
const assert = require('node:assert/strict');
const { JSDOM } = require('jsdom');

async function main() {
    const empty = process.argv.includes('--empty');
    const ignoreFirstConfirm = process.argv.includes('--ignore-first-confirm');
    const dom = new JSDOM('<div id="app"></div>', {
        url: 'https://corpebank.psbc.com/#/eBank/AccManage/ElectReceipt/ERetOrderPrint',
        runScripts: 'outside-only', pretendToBeVisual: true
    });
    const w = dom.window;
    try {
        w.HTMLElement.prototype.getClientRects = () => [{ width: 120, height: 32 }];
        w.eval(fs.readFileSync(process.argv[2], 'utf8'));
        w.eval(fs.readFileSync(process.argv[3], 'utf8'));
        w.Vue.config.productionTip = false;
        w.Vue.config.devtools = false;
        let confirmClicks = 0;
        // Model the bank directive's leading-only, one-second debounce on a real ElButton.
        w.Vue.directive('debounce', {
            bind(element, binding) {
                element._func = binding.value;
                let blockedUntil = 0;
                element._handler = event => {
                    confirmClicks++;
                    const accepted = Date.now() >= blockedUntil &&
                        !(ignoreFirstConfirm && confirmClicks === 1);
                    blockedUntil = Date.now() + 1000;
                    if (accepted) element._func();
                    event.stopPropagation();
                };
                element.addEventListener('click', element._handler);
            },
            update(element, binding) { element._func = binding.value; },
            unbind(element) { element.removeEventListener('click', element._handler); }
        });
        const bankSource = process.argv.find(arg => arg.startsWith('--bank-script='));
        let bankConfirm, bankNormalize, bankRequest, generatedUri;
        if (bankSource) {
            const source = fs.readFileSync(bankSource.slice('--bank-script='.length), 'utf8');
            const method = (name, next) => {
                const start = source.indexOf(name + ':function');
                const end = source.indexOf(',' + next + ':', start);
                assert.ok(start >= 0 && end > start, 'bank method boundaries');
                return source.slice(start + name.length + 1, end);
            };
            bankConfirm = w.Function('s', 'sensors', 'return (' + method('yesdownload', 'yesprint') + ')')(
                () => options => {
                    bankRequest = options;
                    return new Promise(resolve => setTimeout(() => resolve({ data: '%PDF-1.7\nsynthetic\n%%EOF' }), 30));
                }, { track() {} });
            bankNormalize = w.eval('(' + method('printAndEmailKeepOrigin', 'allprint') + ')');
            w.sessionStorage.setItem('userInfo', JSON.stringify({ cifNo: 'synthetic', bankId: 'synthetic' }));
            w.URL.createObjectURL = () => generatedUri =
                'blob:https://corpebank.psbc.com/12345678-1234-1234-1234-123456789abc';
            w.URL.revokeObjectURL = () => {};
            w.document.addEventListener('click', event => {
                if (event.target.closest('a[download]')) event.preventDefault();
            });
        }
        const dateControl = {
            name: 'dateControl',
            data: () => ({ form: { startTime: '2026-11-12', endTime: '2026-11-12',
                serverTime: 1, validate: true, chooseDate: '' }, YearDays: 3652 }),
            methods: {
                async changeDate() {
                    await Promise.resolve();
                    this.$emit('dateControlevent', this.form.startTime, this.form.endTime);
                }
            },
            template: `<el-form-item class="daterange-xyy"><el-form :model="form">
              <el-form-item prop="startTime"><el-date-picker v-model="form.startTime"
                type="date" value-format="yyyy-MM-dd" :clearable="false" @change="changeDate(1)" /></el-form-item>
              <el-form-item prop="endTime"><el-date-picker v-model="form.endTime"
                type="date" value-format="yyyy-MM-dd" :clearable="false" @change="changeDate(2)" /></el-form-item>
              <div class="chooseData chooseDataOne"><el-radio-group class="chooseMonth" v-model="form.chooseDate">
                <el-radio-button v-for="value in ['0','1','2','6','29','89','182','365']"
                  :key="value" :label="value">{{value}}</el-radio-button>
              </el-radio-group></div>
            </el-form></el-form-item>`
        };
        const vm = new w.Vue({
            el: '#app',
            components: { dateControl },
            data: () => ({
                AccountListAll: ['other-0507', 'synthetic-0507'].map(AccountNo => ({
                    AccountNo, AccountName: 'Synthetic Company', Currency: '156', RelCustNo: 'synthetic-customer'
                })),
                accountList: [], paginationSelect: { pageSize: 1 },
                form: { selectedAccNoArray: [], dateType: '1', activeName: '0', byOrder: '0' },
                info: {}, Currency: '', selectedRelCustNo: '', fileterRadio: '0', damigFlagCd: '1',
                validate: true, time: [], currentdata: '', tableData: [], tableDataStatus: '0',
                pagination: { Total: 0, pageSize: 20, currentPage: 1 }, multipleSelection: [],
                list: [], showDownloadDialog: false, typedownload: '', sortFlag: '0', DownFlag: '2',
                service: {}, scgwList: [],
                clickSearchBtn: false, queries: 0, pdfs: 0, confirms: 0
            }),
            watch: {
                'form.selectedAccNoArray'(value) {
                    const entry = this.AccountListAll.find(entry => entry.AccountNo === value[0]);
                    this.info = { AcNo: entry?.AccountNo, AcName: entry?.AccountName };
                    this.Currency = entry?.Currency || '';
                    this.selectedRelCustNo = entry?.RelCustNo || '';
                }
            },
            methods: {
                handleCurrentChangeSelect(page) { this.accountList = this.AccountListAll.slice(page - 1, page); },
                itemCheckboxClick(entry) {
                    setTimeout(() => this.form.selectedAccNoArray.push(entry.AccountNo), 5);
                },
                datesChanged(start, end) {
                    this.time = [start, end].map(value => value.replaceAll('-', ''));
                    this.currentdata = end;
                },
                search() {
                    this.queries++;
                    this.$axios.post('/eweb/ErcptPrintOutl.do', {
                        AcctNos: this.form.selectedAccNoArray, AcNo: this.info.AcNo,
                        BeginDate: this.time[0], EndDate: this.time[1], CurrentPage: 1
                    }).then(result => {
                        this.tableData = result.List || [];
                        this.pagination.Total = result.Total || 0;
                        this.tableDataStatus = empty ? '0' : '1';
                        this.clickSearchBtn = true;
                    });
                },
                download() {
                    this.pdfs++;
                    this.list = Array.from({ length: this.pagination.Total },
                        (_, sort) => ({ sort, AcNo: this.info.AcNo, DealMoney: '1.00', DealMoneyOut: '-' }));
                    this.typedownload = 'PDF'; this.showDownloadDialog = true;
                },
                confirm() {
                    this.confirms++;
                    if (bankConfirm) bankConfirm.call(this);
                    else {
                        this.showDownloadDialog = false;
                        setTimeout(() => {
                            const anchor = w.document.createElement('a');
                            anchor.href = 'blob:https://corpebank.psbc.com/12345678-1234-1234-1234-123456789abc';
                            anchor.download = '电子回单2026-02-28.pdf';
                            anchor.onclick = event => event.preventDefault();
                            w.document.body.append(anchor); anchor.click(); anchor.remove();
                        }, 30);
                    }
                },
                printAndEmailKeepOrigin(row) { bankNormalize.call(this, row); },
                transferAmount(value) { return value?.replaceAll(',', ''); },
                Load(open) {
                    if (open) this.service.loadingInstance = this.$loading({ lock: true, text: 'Loading' });
                    else this.service.loadingInstance.close();
                }
            },
            template: `<div class="d2-theme-container-main"><el-form :model="form">
              <el-form-item class="account-xyy"><el-select class="account-xyy-select" multiple
                :popper-append-to-body="false" v-model="form.selectedAccNoArray">
                <el-option v-for="a in accountList" :key="a.AccountNo" :value="a.AccountNo">
                  <el-checkbox :value="form.selectedAccNoArray.includes(a.AccountNo)"
                    @change="itemCheckboxClick(a)">{{a.AccountNo}}</el-checkbox>
                </el-option></el-select></el-form-item>
              <div class="date-type-xyy"><date-control class="dataControl-xyy"
                @dateControlevent="datesChanged" /></div>
              <div class="zh-btnarr"><el-button @click="search">查询</el-button></div>
              <div class="nodata" v-show="clickSearchBtn && tableDataStatus==='0'">查询范围内，无符合条件的记录</div>
              <div class="zh-btnarr"><span class="print"><el-button>下载</el-button>
                <ol class="downdiv" style="display:none"><li @click="download">PDF</li></ol>
              </span></div>
              <el-dialog :visible.sync="showDownloadDialog" width="520px">
                <div class="download-dialog"><el-radio v-model="sortFlag" label="1">正序</el-radio>
                  <el-radio v-model="sortFlag" label="0">倒序</el-radio></div>
                <div class="download-dialog"><el-radio v-model="DownFlag" label="2">每页1张</el-radio></div>
                <div slot="footer" class="text-align-center"><el-button v-debounce="confirm">确定</el-button></div>
              </el-dialog>
            </el-form></div>`
        });
        vm.$route = { meta: { ProdNo: 'synthetic' } };
        const originalPost = async () => empty ? { _RejCode: 'Y1400199DC000007' } :
            { _RejCode: '00000000', Total: 4, List: [{}, {}, {}, {}] };
        vm.$axios = { post: originalPost };
        w.document.__usbWebLauncherPsbcDetailQueryV1 = {
            runId: 'runtime', start: '20260201', end: '20260228',
            accounts: ['synthetic-0507'], next: 1,
            savedAccounts: [{ account: 'synthetic-0507', companyName: 'Synthetic Company' }]
        };
        const script = fs.readFileSync(path.join(__dirname,
            '../../src/UsbWebLauncher.App/Browser/PsbcReceiptQuery.js'), 'utf8');
        const run = w.eval(`(${script})`);
        const call = (operation, extra = {}) => run({ operation, runId: 'runtime',
            startDate: '20260201', endDate: '20260228', accountIndex: 0,
            expiresAt: Date.now() + 60000, ...extra });
        await vm.$nextTick();
        assert.equal(w.document.querySelectorAll('.dataControl-xyy input[type="radio"]').length, 8);
        assert.equal(call('prepare').status, 'accounts-ready');
        let result;
        for (let i = 0; i < 60; i++) {
            result = call('query-account');
            await vm.$nextTick();
            await new Promise(resolve => setTimeout(resolve, 5));
            if (result.status !== 'waiting') break;
        }
        assert.equal(result.status, empty ? 'query-empty' : 'query-data');
        assert.equal(vm.queries, 1);
        assert.equal(vm.info.AcNo, 'synthetic-0507');
        assert.equal(vm.time.join(','), '20260201,20260228');
        if (empty) assert.equal(call('empty-skipped').status, 'query-complete');
        else {
            for (let i = 0; i < 120; i++) {
                result = call('download-pdf');
                await vm.$nextTick();
                await new Promise(resolve => setTimeout(resolve, 25));
                if (result.status !== 'waiting') break;
            }
            assert.equal(result.status, 'pdf-started');
            assert.equal(vm.sortFlag, '1');
            const label = w.document.createElement('label');
            label.innerHTML = '<input type="checkbox">Unrelated control';
            let trustedClicks = 0;
            label.addEventListener('click', event => { if (event.isTrusted) trustedClicks++; });
            w.document.body.append(label); label.click(); label.remove();
            assert.equal(trustedClicks, 1);
            const anchor = w.document.createElement('a');
            anchor.href = 'blob:https://corpebank.psbc.com/12345678-1234-1234-1234-123456789abc';
            anchor.download = '电子回单2026-02-28.pdf';
            anchor.onclick = event => event.preventDefault();
            // Allow Element's closing dialog transition to settle.
            await new Promise(resolve => setTimeout(resolve, 350));
            if (bankConfirm) {
                assert.equal(generatedUri, anchor.href);
                assert.equal(bankRequest.url, '/eweb/XHXAMBillAllPdfDown.do');
                assert.equal(bankRequest.data.AcNo, 'synthetic-0507');
                assert.equal(bankRequest.data.BeginDate, '20260201');
                assert.equal(bankRequest.data.EndDate, '20260228');
                assert.equal(bankRequest.data.SubmitList.length, 4);
            }
            assert.equal(call('validate-pdf-download', { downloadUri: anchor.href }).status, 'pdf-verified');
            assert.equal(call('pdf-saved').status, 'query-complete');
            assert.equal(vm.pdfs, 1); assert.equal(vm.confirms, 1);
            assert.equal(confirmClicks, ignoreFirstConfirm ? 2 : 1);
            assert.equal(vm.showDownloadDialog, false);
        }
        assert.equal(vm.$axios.post, originalPost);
        assert.equal(call('dispose').status, 'disposed');
        console.log(`Real Vue/Element receipt runtime: exact account, February dates, ${empty ? 'empty skip' : 'PDF dialog and ownership'} passed.`);
        vm.$destroy();
    } finally { w.close(); }
}

main().catch(error => { console.error(error); process.exitCode = 1; });
