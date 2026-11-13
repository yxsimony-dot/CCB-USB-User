// Run with local Vue 2 and Element UI browser bundles; no bank session or requests.
const fs = require('node:fs');
const path = require('node:path');
const assert = require('node:assert/strict');
const { JSDOM } = require('jsdom');

async function main() {
    const empty = process.argv.includes('--empty');
    const dom = new JSDOM('<div id="app"></div>', {
        url: 'https://corpebank.psbc.com/#/eBank/AccManage/AccQ/DetailedQ',
        runScripts: 'outside-only', pretendToBeVisual: true
    });
    const w = dom.window;
    try {
        w.HTMLElement.prototype.getClientRects = () => [{ width: 120, height: 32 }];
        w.eval(fs.readFileSync(process.argv[2], 'utf8'));
        w.eval(fs.readFileSync(process.argv[3], 'utf8'));
        w.Vue.config.productionTip = false;
        w.Vue.config.devtools = false;
        const dateControl = {
            name: 'dateControl',
            data: () => ({
                form: { startTime: '2026-11-12', endTime: '2026-11-12', serverTime: 1, validate: true },
                YearDays: 3652
            }),
            methods: {
                async changeDate() {
                    await Promise.resolve();
                    this.$emit('dateControlevent', this.form.startTime, this.form.endTime);
                }
            },
            template: `<el-form-item class="daterange-xyy">
                <el-form :model="form">
                  <el-form-item prop="startTime"><el-date-picker v-model="form.startTime"
                    type="date" value-format="yyyy-MM-dd" :clearable="false"
                    @change="changeDate(1)"></el-date-picker></el-form-item>
                  <span>-</span>
                  <el-form-item prop="endTime"><el-date-picker v-model="form.endTime"
                    type="date" value-format="yyyy-MM-dd" :clearable="false"
                    @change="changeDate(2)"></el-date-picker></el-form-item>
                </el-form>
              </el-form-item>`
        };
        const vm = new w.Vue({
            el: '#app',
            components: { dateControlRange: dateControl },
            data: () => ({
                accountList: [{ AccountNo: 'synthetic-0507', AccountName: 'Synthetic Company' }], AccountList: [],
                AccountNo: 'synthetic-0507', info: { AcNo: 'synthetic-0507', AcName: 'Synthetic Company' },
                form: { AcNo: 'synthetic-0507', CurrCode: '156', QueryType: '1', dateType: '1', time: [] },
                tableData1: [], fastDateInitHandled: true, damigFlagCd: '1', validate: true,
                queryCount: 0, clickSearchBtn: false, downAccountNo: '', loadBgnDate: '', loadEndDate: '', flag: 0,
                Total: 0, dialogVisible: false, downLoadType: 0, orderBy: '', pdfClicks: 0, sortClicks: 0
            }),
            methods: {
                async changeAccno() {},
                datesChanged(start, end) { this.form.time = [start, end].map(x => x.replaceAll('-', '')); },
                search() {
                    this.queryCount++;
                    this.loadBgnDate = this.form.time[0];
                    this.loadEndDate = this.form.time[1];
                    this.$axios.post('/eweb/XAccTxDtlOutlQry.do', {
                        AcctNo: this.AccountNo, BgnDate: this.loadBgnDate, EndDate: this.loadEndDate, Current: 1
                    }).then(() => {
                        if (!empty) {
                            this.downAccountNo = this.AccountNo;
                            this.tableData1 = [{}];
                            this.Total = 1;
                            this.flag = 1;
                        }
                        this.clickSearchBtn = true;
                    });
                },
                download() { this.pdfClicks++; this.downLoadType = 4; this.dialogVisible = true; },
                sort() { this.sortClicks++; this.orderBy = '1'; this.dialogVisible = false; }
            },
            template: `<div class="d2-theme-container-main"><el-form :model="form">
                <el-form-item class="account-xyy"><el-select class="zh-searchinpNew" v-model="AccountNo">
                  <el-option v-for="a in accountList" :key="a.AccountNo" :value="a.AccountNo"></el-option>
                </el-select></el-form-item>
                <el-form-item prop="dateType" label="查询日期："><div class="date-type-xyy">
                  <date-control-range class="dataControl-xyy" @dateControlevent="datesChanged"></date-control-range>
                </div></el-form-item>
                <div class="zh-btnarr"><el-button @click="search">查询</el-button></div>
                <div class="downlownNew"><div class="down-icon"><span>下载全部</span>
                  <ol class="printdiv" style="display:none"><li @click="download">PDF</li><li>EXCEL</li></ol>
                </div></div>
                <el-dialog title="请选择下载顺序" custom-class="sortdialog" :visible.sync="dialogVisible">
                  <span class="dialogfooter"><el-button @click="sort">按交易日期正序下载</el-button></span>
                </el-dialog>
                <div class="nodata" v-show="clickSearchBtn && flag===0">查询范围内，无符合条件的记录，请更换查询条件</div>
              </el-form></div>`
        });
        const post = async () => empty ? { _RejCode: 'Y1400199DC000007' } : { _RejCode: '00000000', Total: 1 };
        vm.$axios = { post };
        await vm.$nextTick();
        const root = w.document.querySelector('.daterange-xyy');
        const controller = root.__vue__;
        const describe = () => ({
            dateRoot: root.__vue__?.$options.name,
            pickerRoots: [...root.querySelectorAll('.el-date-editor')].map(el => el.__vue__?.$options.name)
        });
        console.log('Mounted component owners:', describe());
        // Validation/input rerenders change __vue__ without replacing the date components.
        controller.$children.find(child => child.$options.name === 'ElFormItem').$forceUpdate();
        for (const el of root.querySelectorAll('.el-date-editor'))
            el.__vue__.$children.find(child => child.$options.name === 'ElInput').$forceUpdate();
        await vm.$nextTick();
        console.log('After child rerenders:', describe());
        assert.equal(root.__vue__.$options.name, 'ElFormItem');
        assert.ok([...root.querySelectorAll('.el-date-editor')].every(el => el.__vue__.$options.name === 'ElInput'));
        const script = fs.readFileSync(path.join(__dirname,
            '../../src/UsbWebLauncher.App/Browser/PsbcDetailQuery.js'), 'utf8');
        const run = w.eval(`(${script})`);
        const request = { operation: 'prepare', runId: 'synthetic-runtime',
            startDate: '20260201', endDate: '20260228', expiresAt: Date.now() + 60000 };
        const ready = run(request);
        console.log('Prepare status:', ready.status);
        assert.equal(ready.status, 'accounts-ready');
        let result;
        for (let i = 0; i < 40; i++) {
            result = run({ ...request, operation: 'query-account', accountIndex: 0 });
            await vm.$nextTick();
            await new Promise(resolve => setTimeout(resolve, 0));
            if (result.status !== 'waiting') break;
        }
        console.log('Updated component owners:', describe());
        assert.equal(result.status, empty ? 'query-empty' : 'query-data');
        if (empty) {
            assert.equal(result.accountLast4, '0507');
            assert.equal(result.companyName, 'Synthetic Company');
            assert.equal(run({ ...request, operation: 'empty-saved', accountIndex: 0 }).status, 'query-complete');
        }
        else {
            assert.equal(run({ ...request, operation: 'download-pdf', accountIndex: 0 }).status, 'waiting');
            await vm.$nextTick();
            assert.equal(run({ ...request, operation: 'download-pdf', accountIndex: 0 }).status, 'pdf-started');
            await vm.$nextTick();
            const a = w.document.createElement('a');
            a.href = 'blob:https://corpebank.psbc.com/12345678-1234-1234-1234-123456789abc';
            a.download = '明细查询_20260201-20260228_共1笔.pdf';
            a.onclick = event => event.preventDefault();
            w.document.body.append(a);
            a.click();
            assert.equal(run({ ...request, operation: 'validate-pdf-download', accountIndex: 0,
                downloadUri: a.href }).status, 'pdf-verified');
            a.remove();
            assert.equal(run({ ...request, operation: 'pdf-saved', accountIndex: 0 }).status, 'query-complete');
            assert.equal(vm.pdfClicks, 1);
            assert.equal(vm.sortClicks, 1);
        }
        assert.equal(vm.$axios.post, post);
        assert.equal(vm.queryCount, 1);
        assert.equal(vm.form.time.join(','), '20260201,20260228');
        assert.equal([...root.querySelectorAll('input')].map(input => input.value).join(','),
            '2026-02-01,2026-02-28');
        console.log(`Real Vue/Element runtime: February dates and single ${empty ? 'empty' : 'populated'} query verified.`);
        vm.$destroy();
    } finally {
        w.close();
    }
}

main().catch(error => { console.error(error); process.exitCode = 1; });
