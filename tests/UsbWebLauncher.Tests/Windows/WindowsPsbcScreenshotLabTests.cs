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
    public async Task OfflineEmptyAccountsProduceFramedPngsAndRestoreWindow()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.BeginInvoke(new Action(async () =>
            {
                try { await RunAsync(deadline.Token); completion.TrySetResult(); }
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

    private static async Task RunAsync(CancellationToken token)
    {
        const string address = "https://corpebank.psbc.com/#/eBank/AccManage/AccQ/DetailedQ";
        var profile = Path.Combine(Path.GetTempPath(), "UsbWebLauncher-ScreenshotLab", Guid.NewGuid().ToString("N"));
        var output = Environment.GetEnvironmentVariable("USB_WEB_LAUNCHER_SCREENSHOT_LAB_OUTPUT") ??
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
            core.PermissionRequested += (_, args) => args.State = CoreWebView2PermissionState.Deny;
            core.DownloadStarting += (_, args) => args.Cancel = true;
            core.NavigationStarting += (_, args) => args.Cancel = args.Uri != address;
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += (_, args) =>
            {
                // All responses are local synthetic fixtures, including the bank-looking URL.
                var document = args.ResourceContext == CoreWebView2WebResourceContext.Document &&
                    args.Request.Uri.StartsWith("https://corpebank.psbc.com/", StringComparison.Ordinal);
                args.Response = environment.CreateWebResourceResponse(
                    new MemoryStream(Encoding.UTF8.GetBytes(document ? Fixture : "")),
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
            var query = new PsbcDetailQuery(page.QueryAsync, (_, cancellation) => Task.Delay(15, cancellation),
                async (request, reply, cancellation) =>
                {
                    Assert.Equal("query-empty", reply.Status);
                    await page.CaptureEmptyAsync(request, reply, 2, output, cancellation);
                    captures++;
                    Assert.Equal(WindowState.Normal, window.WindowState);
                    Assert.Equal(1.1, view.ZoomFactor, 3);
                });
            Assert.Equal(2, await query.QueryAsync(StatementExportMonth.Create(new(2026, 11, 12), 2),
                _ => { }, token));
            Assert.Equal(2, captures);
            Assert.Equal("true", await core.ExecuteScriptAsync(
                "document.__usbWebLauncherPsbcDetailQueryV1 === undefined && window.fixtureRestored()"));
            foreach (var last4 in new[] { "0507", "0001" })
            {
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
        }
        finally
        {
            view.Dispose();
            window.Close();
            // Retain only this isolated fixture profile while WebView shuts down asynchronously.
        }
    }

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
        <div class="nodata" hidden>查询范围内，无符合条件的记录，请更换查询条件</div>
        </section></div>
        <script>
        const accountList = ['synthetic-0507','synthetic-0001'].map(AccountNo => ({AccountNo,AccountName:'Synthetic Company'}));
        const root = document.querySelector('#detail'), selectElement = document.querySelector('.zh-searchinpNew');
        const panel = document.querySelector('.nodata'), scroller = document.querySelector('.d2-theme-container-main');
        const originalPost = async () => ({_RejCode:'Y1400199DC000007'});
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
            }).then(() => { this.clickSearchBtn=true; this.flag=0; panel.hidden=false; scroller.scrollTop=600; });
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
        window.fixtureRestored=()=>vm.$axios.post===originalPost;
        </script>
        """;
}
