using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using UsbWebLauncher.App.Browser;

namespace UsbWebLauncher.Tests.Windows;

[Collection(UsbHardwareCollection.Name)]
public sealed class WindowsPsbcScreenshotLabTests
{
    [InputLabFact]
    [Trait("Category", "Hardware")]
    public Task OfflineEmptyAccountsProduceFramedPngsAndRestoreWindow() => RunLabAsync(false);

    [InputLabFact]
    [Trait("Category", "Hardware")]
    public Task OfflinePopulatedAccountsSaveUntypedBlobPdfsInOrder() => RunLabAsync(true);

    [InputLabFact]
    [Trait("Category", "Hardware")]
    public Task OfflineReceiptsSaveAfterAllStatementPdfs() => RunLabAsync(true, receipts: true);

    [InputLabFact]
    [Trait("Category", "Hardware")]
    public Task OfflineReceiptsSkipEmptyWithoutScreenshot() => RunLabAsync(true, receipts: true, emptyReceipt: true);

    private static async Task RunLabAsync(bool pdf, bool receipts = false, bool emptyReceipt = false)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.BeginInvoke(new Action(async () =>
            {
                try { await RunAsync(pdf, receipts, emptyReceipt, deadline.Token); completion.TrySetResult(); }
                catch (Exception error) { completion.TrySetException(error); }
                finally { dispatcher.InvokeShutdown(); }
            }));
            Dispatcher.Run();
        }) { IsBackground = true, Name = "Offline PSBC screenshot lab" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        try { await completion.Task.WaitAsync(TimeSpan.FromSeconds(95)); }
        finally
        {
            deadline.Cancel();
            Assert.True(thread.Join(TimeSpan.FromSeconds(5)));
        }
    }

    private static async Task RunAsync(bool pdf, bool receipts, bool emptyReceipt, CancellationToken token)
    {
        const string address = "https://corpebank.psbc.com/#/eBank/AccManage/AccQ/DetailedQ";
        var profile = Path.Combine(Path.GetTempPath(), "UsbWebLauncher-ScreenshotLab", Guid.NewGuid().ToString("N"));
        var output = (pdf ? null : Environment.GetEnvironmentVariable("USB_WEB_LAUNCHER_SCREENSHOT_LAB_OUTPUT")) ??
            Path.Combine(profile, "screenshots");
        Directory.CreateDirectory(output);
        using var view = new WebView2();
        var window = new Window
        {
            Title = "Offline PSBC screenshot fixture", Width = 800, Height = 600,
            Content = view, ShowActivated = false
        };
        try
        {
            window.Show();
            var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: profile).WaitAsync(token);
            await view.EnsureCoreWebView2Async(environment).WaitAsync(token);
            var core = view.CoreWebView2;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.NewWindowRequested += (_, args) => args.Handled = true;
            var downloadMetadata = new List<string>();
            core.PermissionRequested += (_, args) =>
            {
                downloadMetadata.Add($"Permission={args.PermissionKind}");
                if (!pdf || args.PermissionKind != CoreWebView2PermissionKind.MultipleAutomaticDownloads)
                    args.State = CoreWebView2PermissionState.Deny;
            };
            core.DownloadStarting += (_, args) => downloadMetadata.Add(
                $"MIME={args.DownloadOperation.MimeType}, extension={Path.GetExtension(args.ResultFilePath)}");
            if (!pdf) core.DownloadStarting += (_, args) => args.Cancel = true;
            core.NavigationStarting += (_, args) => args.Cancel = args.Uri != address &&
                !(receipts && args.Uri == "https://corpebank.psbc.com/#/eBank/AccManage/ElectReceipt/ERetOrderPrint");
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += (_, args) =>
            {
                // All responses are local synthetic fixtures, including the bank-looking URL.
                var document = args.ResourceContext == CoreWebView2WebResourceContext.Document &&
                    args.Request.Uri.StartsWith("https://corpebank.psbc.com/", StringComparison.Ordinal);
                args.Response = environment.CreateWebResourceResponse(
                    new MemoryStream(Encoding.UTF8.GetBytes(document ?
                        Fixture.Replace("__PDF_MODE__", pdf ? "true" : "false", StringComparison.Ordinal) : "")),
                    document ? 200 : 403, document ? "OK" : "Blocked",
                    "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store");
            };
            var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            core.NavigationCompleted += (_, args) =>
            {
                if (args.IsSuccess) loaded.TrySetResult();
                else loaded.TrySetException(new InvalidOperationException("Offline fixture navigation failed."));
            };
            core.Navigate(address);
            await loaded.Task.WaitAsync(token);
            view.ZoomFactor = 1.1;
            var page = new WpfPsbcExportPage(view);
            var captures = 0;
            var pdfs = 0;
            var receiptResult = new PsbcReceiptQueryResult(0, 0);
            var receiptProgress = new List<string>();
            var query = new PsbcDetailQuery(page.QueryAsync, (_, cancellation) => Task.Delay(15, cancellation),
                async (request, reply, cancellation) =>
                {
                    Assert.Equal("query-empty", reply.Status);
                    await page.CaptureEmptyAsync(request, reply, 2, output, cancellation);
                    captures++;
                    Assert.Equal(WindowState.Normal, window.WindowState);
                    Assert.Equal(1.1, view.ZoomFactor, 3);
                }, async (request, reply, cancellation) =>
                {
                    Assert.True(pdf);
                    Assert.Equal("query-data", reply.Status);
                    Assert.Equal(pdfs, request.AccountIndex);
                    try { await page.DownloadPdfAsync(request, reply, 2, output, cancellation); }
                    catch (Exception error)
                    {
                        throw new InvalidOperationException("Offline download metadata: " +
                            string.Join("; ", downloadMetadata), error);
                    }
                    pdfs++;
                    Assert.Equal(pdfs, Directory.GetFiles(output, "*.pdf").Length);
                }, afterStatements: receipts ? async (request, count, cancellation) =>
                {
                    Assert.Equal(2, pdfs);
                    Assert.Equal(2, Directory.GetFiles(output, "*.pdf").Length);
                    receiptResult = await new PsbcReceiptQuery(page.QueryAsync,
                        async ct =>
                        {
                            await core.ExecuteScriptAsync(ReceiptFixture.Replace("__EMPTY_RECEIPT__",
                                emptyReceipt ? "true" : "false", StringComparison.Ordinal)).WaitAsync(ct);
                            await Task.Delay(100, ct);
                        },
                        (current, reply, ct) => page.DownloadPdfAsync(current, reply, 2, output, ct,
                            receiptProgress.Add),
                        (_, ct) => Task.Delay(15, ct))
                        .ExportAsync(request, count, _ => { }, cancellation);
                } : null);
            Assert.Equal(2, await query.QueryAsync(StatementExportMonth.Create(new(2026, 11, 12), 2),
                _ => { }, token));
            Assert.Equal(pdf ? 0 : 2, captures);
            Assert.Equal(pdf ? 2 : 0, pdfs);
            Assert.Equal("true", await core.ExecuteScriptAsync(
                "document.__usbWebLauncherPsbcDetailQueryV1 === undefined && window.fixtureRestored()"));
            if (receipts)
            {
                Assert.Equal(new PsbcReceiptQueryResult(emptyReceipt ? 1 : 2, emptyReceipt ? 1 : 0), receiptResult);
                Assert.Equal("true", await core.ExecuteScriptAsync(
                    "document.__usbWebLauncherPsbcReceiptQueryV1 === undefined && window.receiptFixtureRestored()"));
                Assert.Equal(emptyReceipt ? "[2,1]" : "[4,2]", await core.ExecuteScriptAsync(
                    "[window.receiptConfirmClicks,window.receiptConfirmAccepted]"));
                Assert.Contains("邮储回单：点击确定并等待弹窗关闭...", receiptProgress);
                Assert.Contains("邮储回单：等待银行生成回单 PDF...", receiptProgress);
                Assert.Empty(Directory.GetFiles(output, "*.png"));
                foreach (var last4 in emptyReceipt ? new[] { "0507" } : new[] { "0507", "0001" })
                {
                    var saved = Path.Combine(output, $"02-Synthetic Company-邮储{last4}-回单.pdf");
                    Assert.Equal("%PDF-1.7\nsynthetic-receipt-" + last4 + "\n%%EOF",
                        await File.ReadAllTextAsync(saved, token));
                }
                Assert.Equal(emptyReceipt ? 3 : 4, Directory.GetFiles(output, "*.pdf").Length);
            }
            foreach (var last4 in new[] { "0507", "0001" })
            {
                if (pdf)
                {
                    var saved = Path.Combine(output, $"02-Synthetic Company-邮储{last4}-对账.pdf");
                    Assert.Equal("%PDF-1.7\nsynthetic-" + last4 + "\n%%EOF", await File.ReadAllTextAsync(saved, token));
                    continue;
                }
                var file = Path.Combine(output, $"02-Synthetic Company-邮储{last4}-对账.png");
                Assert.True(File.Exists(file));
                using var stream = File.OpenRead(file);
                var bitmap = new PngBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat,
                    BitmapCacheOption.OnLoad).Frames[0];
                Assert.True(bitmap.PixelWidth > 500 && bitmap.PixelHeight > 300);
                var converted = new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
                var pixels = new byte[converted.PixelWidth * converted.PixelHeight * 4];
                converted.CopyPixels(pixels, converted.PixelWidth * 4, 0);
                var green = 0;
                var pink = 0;
                for (var i = 0; i < pixels.Length; i += 4)
                {
                    if (pixels[i] < 80 && pixels[i + 1] > 160 && pixels[i + 2] < 80) green++;
                    if (pixels[i] > 160 && pixels[i + 1] < 80 && pixels[i + 2] > 160) pink++;
                }
                Assert.True(green > 100, "Account region must be present in the actual PNG.");
                Assert.True(pink > 100, "Empty panel must be present in the actual PNG.");
            }
            if (pdf)
            {
                Assert.Equal("[2,2]", await core.ExecuteScriptAsync("[fixturePdfClicks,fixtureSortClicks]"));
                Assert.Contains("Permission=MultipleAutomaticDownloads", downloadMetadata);
                Assert.Empty(Directory.GetFiles(output, "*.download"));
            }
        }
        finally
        {
            view.Dispose();
            window.Close();
            // Retain only this isolated fixture profile while WebView shuts down asynchronously.
        }
    }

    private const string ReceiptFixture = """
        (() => {
          location.hash = '#/eBank/AccManage/ElectReceipt/ERetOrderPrint';
          document.querySelector('.d2-theme-container-main').innerHTML = `
            <section id="receipt"><div class="account-xyy"><div class="account-xyy-select"></div></div>
            <div class="date-type-xyy"><div class="dataControl-xyy">
              <div class="el-date-editor"><input></div><div class="el-date-editor"><input></div>
              <div class="chooseData chooseDataOne"><div class="el-radio-group chooseMonth">
                <label><input type="radio" value="0" style="opacity:0">Today</label>
                <label><input type="radio" value="2" style="opacity:0">This month</label>
              </div></div>
            </div></div><div class="zh-btnarr"><button id="query">查询</button></div>
            <div class="nodata" hidden>查询范围内，无符合条件的记录</div>
            <div class="zh-btnarr"><span class="print"><button>下载</button>
              <ol class="downdiv" style="display:none"><li id="receipt-pdf">PDF</li></ol></span></div>
            <div class="el-dialog__wrapper" hidden><div class="download-dialog">
              <label class="el-radio" id="receipt-sort">正序</label><label class="el-radio">倒序</label>
            </div><div class="text-align-center"><button id="receipt-confirm">确定</button></div></div></section>`;
          const root = document.querySelector('#receipt');
          const selectElement = root.querySelector('.account-xyy-select');
          const dialog = root.querySelector('.el-dialog__wrapper');
          const originalPost = async (url, data) => __EMPTY_RECEIPT__ && data.AcNo === 'synthetic-0001'
            ? {_RejCode:'Y1400199DC000007'} : {_RejCode:'00000000',Total:1,List:[{}]};
          const vm = {
            $el:root, AccountListAll:['synthetic-0001','synthetic-0507'].map(AccountNo=>({
              AccountNo,AccountName:'Synthetic Company',Currency:'156',RelCustNo:'synthetic-customer'})),
            form:{selectedAccNoArray:[],dateType:'1',activeName:'0',byOrder:'0'},
            paginationSelect:{pageSize:1},pagination:{Total:0,pageSize:20,currentPage:1},
            info:{},Currency:'',selectedRelCustNo:'',fileterRadio:'0',damigFlagCd:'1',
            validate:true,time:[],currentdata:'',tableData:[],tableDataStatus:'0',multipleSelection:[],list:[],
            $axios:{post:originalPost},
            handleCurrentChangeSelect(page){this.accountList=this.AccountListAll.slice(page-1,page);},
            itemCheckboxClick(entry){setTimeout(()=>select.$emit('input',[entry.AccountNo]),20);},
            search(){
              this.$axios.post('/eweb/ErcptPrintOutl.do',{AcctNos:[...this.form.selectedAccNoArray],
                AcNo:this.info.AcNo,BeginDate:this.time[0],EndDate:this.time[1],CurrentPage:1}).then(result=>{
                  this.tableData=result.List||[];this.pagination.Total=result.Total||0;
                  this.tableDataStatus=this.tableData.length?'1':'0';this.clickSearchBtn=true;
                  root.querySelector('.nodata').hidden=!!this.tableData.length;
                });
            }
          };
          const select=selectElement.__vue__={$options:{name:'ElSelect'},$parent:vm,multiple:true,value:[],
            $emit(event,value){
              this.value=vm.form.selectedAccNoArray=value;
              const entry=vm.AccountListAll.find(entry=>entry.AccountNo===value[0]);
              vm.info={AcNo:entry?.AccountNo,AcName:entry?.AccountName};
              vm.Currency=entry?.Currency||'';vm.selectedRelCustNo=entry?.RelCustNo||'';
              selectElement.textContent=(value[0]||'')+'/Synthetic Company';
            }};
          const range=root.querySelector('.dataControl-xyy');
          const date=range.__vue__={$options:{name:'dateControl'},$el:range,$parent:vm,YearDays:3652,
            form:{serverTime:1,validate:true,startTime:'2026-11-12',endTime:'2026-11-12'},
            async changeDate(){
              vm.time=[this.form.startTime,this.form.endTime].map(value=>value.replaceAll('-',''));
              vm.currentdata=this.form.endTime;
            }};
          range.querySelectorAll('.el-date-editor').forEach((el,index)=>{
            el.__vue__={$options:{name:'ElDatePicker'},$el:el,$parent:date,type:'date',value:'',
              $emit(event,value){this.value=el.querySelector('input').value=value;
                date.form[index?'endTime':'startTime']=value;}};
          });
          root.querySelector('#query').onclick=()=>vm.search();
          window.receiptConfirmClicks=0;window.receiptConfirmAccepted=0;
          let ignoreConfirm=false;
          root.querySelector('#receipt-pdf').onclick=()=>{
            vm.list=[{}];vm.typedownload='PDF';vm.sortFlag='0';vm.DownFlag='2';
            vm.showDownloadDialog=true;dialog.hidden=false;
            ignoreConfirm=true;
          };
          root.querySelector('#receipt-sort').onclick=()=>vm.sortFlag='1';
          root.querySelector('#receipt-confirm').onclick=()=>{
            window.receiptConfirmClicks++;
            if(ignoreConfirm){ignoreConfirm=false;return;}
            window.receiptConfirmAccepted++;
            const last4=vm.info.AcNo.slice(-4);
            setTimeout(()=>{
              vm.showDownloadDialog=false;dialog.hidden=true;
              const label=document.createElement('label');
              label.innerHTML='<input type="checkbox">Unrelated control';
              document.body.append(label);
              label.click();
              label.remove();
              const blob=new Blob(['%PDF-1.7\nsynthetic-receipt-'+last4+'\n%%EOF']);
              const a=document.createElement('a');
              a.style.display='none';a.href=URL.createObjectURL(blob);
              a.download='电子回单'+vm.currentdata+'.pdf';
              document.body.appendChild(a);a.click();URL.revokeObjectURL(a.href);a.remove();
            },50);
          };
          window.receiptFixtureRestored=()=>vm.$axios.post===originalPost;
        })();
        """;

    private const string Fixture = """
        <!doctype html><meta charset="utf-8"><title>Offline synthetic screenshot</title>
        <style>
        * { box-sizing: border-box } body { margin:0; font:18px sans-serif; }
        nav { height:60px; padding:18px; background:#eee; }
        .d2-theme-container-main { height:calc(100vh - 60px); overflow:auto; }
        #detail { width:1100px; padding:30px; }
        .account-xyy { border-left:16px solid #00cc00; padding:18px; }
        .zh-searchinpNew { width:800px; padding:12px; background:#eee; }
        .date-type-xyy { margin-top:25px; } .daterange-xyy { width:800px; height:60px; display:flex; gap:20px; }
        input { font-size:18px; width:220px; padding:10px; }
        button { padding:12px 25px; margin-top:20px; }
        .nodata { margin-top:460px; height:240px; border:16px solid #ee00ee; text-align:center; padding:65px 20px; }
        </style>
        <nav>Offline synthetic bank fixture</nav>
        <div class="d2-theme-container-main"><section id="detail">
        <div class="account-xyy"><div class="el-select zh-searchinpNew"></div></div>
        <div class="date-type-xyy"><div class="dataControl-xyy daterange-xyy">
        <div class="el-date-editor"><input></div><div class="el-date-editor"><input></div>
        </div></div><div class="zh-btnarr"><button>查询</button></div>
        <div class="downlownNew">
          <div class="down-icon"><span>下载所选</span><ol class="printdiv"><li>PDF</li></ol></div>
          <div class="down-icon"><span>下载全部</span><ol class="printdiv" style="display:none">
            <li id="pdf">PDF</li><li>EXCEL</li></ol></div>
        </div>
        <div class="el-dialog__wrapper" hidden><div class="el-dialog sortdialog">
          <span class="el-dialog__title">请选择下载顺序</span><span class="dialogfooter">
            <button id="sort">按交易日期正序下载</button><button>按交易日期倒序下载</button>
          </span></div></div>
        <div class="nodata" hidden>查询范围内，无符合条件的记录，请更换查询条件</div>
        </section></div>
        <script>
        const accountList = ['synthetic-0507','synthetic-0001'].map(AccountNo => ({AccountNo,AccountName:'Synthetic Company'}));
        const root = document.querySelector('#detail'), selectElement = document.querySelector('.zh-searchinpNew');
        const panel = document.querySelector('.nodata'), scroller = document.querySelector('.d2-theme-container-main');
        const pdfMode = __PDF_MODE__;
        window.fixturePdfClicks=0; window.fixtureSortClicks=0;
        const originalPost = async () => pdfMode ? {_RejCode:'00000000',TotCount:1,List:[{}]} :
          ({_RejCode:'Y1400199DC000007'});
        const vm = { $el:root, accountList, AccountList:accountList, AccountNo:accountList[0].AccountNo,
          info:{AcNo:accountList[0].AccountNo,AcName:'Synthetic Company'},
          form:{AcNo:accountList[0].AccountNo,CurrCode:'156',QueryType:'1',dateType:'1',time:[]},
          tableData1:[],fastDateInitHandled:true,damigFlagCd:'1',validate:true,clickSearchBtn:false,
          $axios:{post:originalPost},
          async changeAccno(){ this.info={AcNo:this.AccountNo,AcName:'Synthetic Company'}; },
          search(){
            this.loadBgnDate=this.form.time[0]; this.loadEndDate=this.form.time[1];
            this.$axios.post('/eweb/XAccTxDtlOutlQry.do',{
              AcctNo:this.AccountNo,BgnDate:this.loadBgnDate,EndDate:this.loadEndDate,Current:1
            }).then(() => {
              this.clickSearchBtn=true;
              if(pdfMode) {
                this.flag=1;this.Total=1;this.downAccountNo=this.AccountNo;this.tableData1=[{}];
              } else { this.flag=0; panel.hidden=false; scroller.scrollTop=600; }
            });
          }
        };
        const select = selectElement.__vue__ = {$options:{name:'ElSelect'},$parent:vm,value:vm.AccountNo,
          $emit(event,value){ vm.AccountNo=vm.form.AcNo=this.value=value;
            selectElement.textContent=value+'/Synthetic Company'; }};
        select.$emit('input',vm.AccountNo);
        const range=document.querySelector('.daterange-xyy');
        const date=range.__vue__={$options:{name:'dateControl'},$el:range,$parent:vm,YearDays:3652,
          form:{serverTime:1,validate:true,startTime:'2026-11-12',endTime:'2026-11-12'},
          async changeDate(){vm.form.time=[this.form.startTime,this.form.endTime].map(x=>x.replaceAll('-',''));}};
        range.querySelectorAll('.el-date-editor').forEach((el,index)=>{
          el.__vue__={$options:{name:'ElDatePicker'},$el:el,$parent:date,type:'date',value:'',
            $emit(event,value){this.value=el.querySelector('input').value=value;
              date.form[index===0?'startTime':'endTime']=value;}};
        });
        document.querySelector('button').onclick=()=>vm.search();
        document.querySelector('#pdf').onclick=()=>{
          window.fixturePdfClicks++;vm.downLoadType=4;vm.dialogVisible=true;
          document.querySelector('.el-dialog__wrapper').hidden=false;
        };
        document.querySelector('#sort').onclick=()=>{
          window.fixtureSortClicks++;vm.orderBy='1';
          const last4=vm.AccountNo.slice(-4);
          setTimeout(()=>{
            vm.dialogVisible=false;document.querySelector('.el-dialog__wrapper').hidden=true;
            const blob=new Blob(['%PDF-1.7\nsynthetic-'+last4+'\n%%EOF']);
            const a=document.createElement('a');
            a.style.display='none';a.href=URL.createObjectURL(blob);
            a.download='明细查询_'+vm.loadBgnDate+'-'+vm.loadEndDate+'_共'+vm.Total+'笔.pdf';
            document.body.appendChild(a);a.click();URL.revokeObjectURL(a.href);a.remove();
          },50);
        };
        window.fixtureRestored=()=>vm.$axios.post===originalPost;
        </script>
        """;
}
