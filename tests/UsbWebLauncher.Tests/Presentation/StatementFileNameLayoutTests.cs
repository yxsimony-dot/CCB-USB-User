using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using UsbWebLauncher.App;

namespace UsbWebLauncher.Tests.Presentation;

public sealed class StatementFileNameLayoutTests
{
    [Theory]
    [InlineData(900, 600)]
    [InlineData(1280, 820)]
    public async Task PreviewWrapsWithoutOverlappingCopyButton(double width, double height)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            MainWindow? window = null;
            try
            {
                window = new MainWindow { Width = width, Height = height };
                var root = (FrameworkElement)window.Content;
                var text = (TextBlock)window.FindName("StatementFileNameText");
                var button = (Button)window.FindName("CopyStatementFileNameButton");
                void Layout()
                {
                    window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                    root.Measure(new Size(width, height));
                    root.Arrange(new Rect(0, 0, width, height));
                    root.UpdateLayout();
                }
                Layout();
                Assert.False(button.IsEnabled);
                window.ViewModel.SelectedExportNumber = 9;
                window.ViewModel.UpdateStatementPreview("\u793a\u4f8b\u516c\u53f8", "0007");
                Layout();
                var shortTextBounds = text.TransformToAncestor(root).TransformBounds(new Rect(text.RenderSize));
                var shortButtonBounds = button.TransformToAncestor(root).TransformBounds(new Rect(button.RenderSize));
                Assert.InRange(text.ActualWidth, text.DesiredSize.Width - 1, text.DesiredSize.Width + 1);
                Assert.InRange(shortButtonBounds.Left - shortTextBounds.Right, 9, 11);
                Assert.True(shortButtonBounds.Right < width / 2);
                window.ViewModel.UpdateStatementPreview(
                    string.Concat(Enumerable.Repeat("\u793a\u4f8b\u516c\u53f8", 25)), "0007");
                Layout();
                Assert.True(button.IsEnabled);
                Assert.Equal(window.ViewModel.StatementFileNameText, text.Text);
                Assert.True(text.ActualWidth > 0);
                Assert.True(text.ActualHeight > text.FontSize * 2);
                var textBounds = text.TransformToAncestor(root).TransformBounds(new Rect(text.RenderSize));
                var buttonBounds = button.TransformToAncestor(root).TransformBounds(new Rect(button.RenderSize));
                Assert.True(textBounds.Right <= buttonBounds.Left);
                Assert.True(buttonBounds.Right <= width);
                Assert.True(buttonBounds.Bottom <= height);

                var output = Environment.GetEnvironmentVariable("USB_WEB_LAUNCHER_PREVIEW_SCREENSHOTS");
                if (!string.IsNullOrWhiteSpace(output))
                {
                    Directory.CreateDirectory(output);
                    var bitmap = new RenderTargetBitmap((int)width, (int)height, 96, 96, PixelFormats.Pbgra32);
                    bitmap.Render(root);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using var file = File.Create(Path.Combine(output, $"statement-preview-{width}.png"));
                    encoder.Save(file);
                }
                window.ViewModel.UpdateStatementPreview(null, null);
                Layout();
                Assert.False(button.IsEnabled);
                completion.SetResult();
            }
            catch (Exception exception) { completion.TrySetException(exception); }
            finally { window?.Close(); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await completion.Task.WaitAsync(TimeSpan.FromSeconds(15));
    }
}
