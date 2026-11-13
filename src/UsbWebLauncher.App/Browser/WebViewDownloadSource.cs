using Microsoft.Web.WebView2.Core;

namespace UsbWebLauncher.App.Browser;

internal sealed class WebViewDownloadSource(CoreWebView2 parent) : IReceiptDownloadSource
{
    private EventHandler<IReceiptDownloadStarting>? _starting;
    public event EventHandler<IReceiptDownloadStarting>? DownloadStarting
    {
        add { if (_starting is null) parent.DownloadStarting += OnStarting; _starting += value; }
        remove { _starting -= value; if (_starting is null) parent.DownloadStarting -= OnStarting; }
    }
    private void OnStarting(object? sender, CoreWebView2DownloadStartingEventArgs args)
    {
        if (ReferenceEquals(sender, parent)) _starting?.Invoke(this, new Starting(args));
    }
    public void Dispose() { parent.DownloadStarting -= OnStarting; _starting = null; }

    private sealed class Starting(CoreWebView2DownloadStartingEventArgs args) : IReceiptDownloadStarting
    {
        public IReceiptDownloadOperation Operation { get; } = new OperationAdapter(args.DownloadOperation);
        public string ResultFilePath { get => args.ResultFilePath; set => args.ResultFilePath = value; }
        public bool Handled { get => args.Handled; set => args.Handled = value; }
        public bool Cancel { get => args.Cancel; set => args.Cancel = value; }
        public Action GetCompleteDeferral() => args.GetDeferral().Complete;
    }

    private sealed class OperationAdapter(CoreWebView2DownloadOperation operation) : IReceiptDownloadOperation
    {
        private EventHandler? _changed;
        public string Uri => operation.Uri;
        public string MimeType => operation.MimeType;
        public ReceiptDownloadState State => operation.State switch
        {
            CoreWebView2DownloadState.InProgress => ReceiptDownloadState.InProgress,
            CoreWebView2DownloadState.Completed => ReceiptDownloadState.Completed,
            _ => ReceiptDownloadState.Interrupted
        };
        public event EventHandler? StateChanged
        {
            add { if (_changed is null) operation.StateChanged += OnChanged; _changed += value; }
            remove { _changed -= value; if (_changed is null) operation.StateChanged -= OnChanged; }
        }
        private void OnChanged(object? sender, object args) => _changed?.Invoke(this, EventArgs.Empty);
        public void Cancel() => operation.Cancel();
    }
}
