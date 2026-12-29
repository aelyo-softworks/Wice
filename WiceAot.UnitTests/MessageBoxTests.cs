using System.Diagnostics;
using System.Runtime.ExceptionServices;
using DirectN;
using Wice;
using Wice.Interop;
using Xunit;
using WiceWindow = Wice.Window;

namespace WiceAot.UnitTests;

[Collection("UI Sequential")]
public class MessageBoxTests
{
    [Fact]
    public void MessageBox_LimitsWidthAndWrapsLongText()
    {
        RunOnStaWindow(1200, 700, win =>
        {
            var longHtml = "<!DOCTYPE html><html><head><meta charset=\"utf-8\"></head><body><p>" +
                "<span style=\"font-family:'Calibri';font-size:11pt;color:#000000;\">Click here and start editing!</span></p>" +
                "<p><span style=\"font-family:'Calibri';font-size:11pt;color:#000000;\">Try </span>" +
                "<span style=\"font-family:'Calibri';font-size:11pt;font-weight:bold;color:#000000;\">bold (Ctrl+B)</span>" +
                "<span style=\"font-family:'Calibri';font-size:11pt;color:#000000;\">, </span>" +
                "<span style=\"font-family:'Calibri';font-size:11pt;font-style:italic;color:#000000;\">italic (Ctrl+I)</span>" +
                "<span style=\"font-family:'Calibri';font-size:11pt;color:#000000;\">, underline, undo/redo, and copy/paste!</span></p></body></html>";

            MessageBox.Show(win, longHtml, "Save HTML");
            Pump(100);

            var dlg = win.Children.OfType<MessageBox>().Single();
            var theme = win.GetWindowTheme();
            var bounds = dlg.AbsoluteRenderBounds;

            Assert.True(bounds.Width > 200, $"Expected non-empty MessageBox width, got {bounds.Width}");
            Assert.True(bounds.Width <= theme.MessageBoxMaxWidth + 2f, $"Expected MessageBox width <= {theme.MessageBoxMaxWidth}, got {bounds.Width}");
            Assert.True(bounds.Height > 120, $"Expected wrapped multi-line MessageBox height > 120, got {bounds.Height}");
            Assert.True(bounds.left >= 0 && bounds.right <= win.ClientRect.Width, $"Expected MessageBox inside window bounds [0..{win.ClientRect.Width}], got [{bounds.left}..{bounds.right}]");

            // Shrinking the window below MessageBoxMaxWidth clamps the dialog further inside the window.
            win.ResizeClient(400, 700);
            Pump(100);

            var narrowBounds = dlg.AbsoluteRenderBounds;
            Assert.True(narrowBounds.Width <= win.ClientRect.Width * 0.9f + 4f, $"Expected MessageBox width <= {win.ClientRect.Width * 0.9f}, got {narrowBounds.Width}");
            Assert.True(narrowBounds.left >= 0 && narrowBounds.right <= win.ClientRect.Width, $"Expected MessageBox inside narrow window [0..{win.ClientRect.Width}], got [{narrowBounds.left}..{narrowBounds.right}]");

            dlg.Close(animate: false);
            Pump(50);

            // Short text remains compact.
            MessageBox.Show(win, "Hello world!", "Short");
            Pump(100);

            var shortDlg = win.Children.OfType<MessageBox>().Single();
            var shortBounds = shortDlg.AbsoluteRenderBounds;
            Assert.True(shortBounds.Width < theme.MessageBoxMaxWidth * 0.6f, $"Expected short MessageBox to stay compact, got {shortBounds.Width}");

            shortDlg.Close(animate: false);
            Pump(50);
        });
    }

    private static void RunOnStaWindow(int width, int height, Action<WiceWindow> body)
    {
        var originalExitAll = Application.ExitAllOnLastWindowRemoved;
        var originalShowFatal = Application.ShowFatalErrorsOnUnhandledException;
        Application.ExitAllOnLastWindowRemoved = false;
        Application.ShowFatalErrorsOnUnhandledException = false;
        Application.ClearErrors();
        Exception? failure = null;

        var thread = new Thread(() =>
        {
            try
            {
                using var app = new Application { ExitOnLastWindowRemoved = false };
                var win = new WiceWindow { Title = "MessageBoxTest" };
                try
                {
                    win.ResizeClient(width, height);
                    win.Show();
                    Pump(80);
                    body(win);
                    var errors = Application.GetErrors(clear: true);
                    Assert.True(errors.Count == 0, "Errors recorded:\n" + string.Join("\n---\n", errors.Select(e => e.ToString())));
                }
                finally
                {
                    win.Destroy();
                    Pump(50);
                }
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "MessageBox UI test thread timed out.");

        Application.ExitAllOnLastWindowRemoved = originalExitAll;
        Application.ShowFatalErrorsOnUnhandledException = originalShowFatal;

        if (failure != null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    private static void Pump(int ms)
    {
        var sw = Stopwatch.StartNew();
        do
        {
            while (WiceCommons.PeekMessageW(out var msg, HWND.Null, 0, 0, PEEK_MESSAGE_REMOVE_TYPE.PM_REMOVE).Value != 0)
            {
                WiceCommons.TranslateMessage(msg);
                WiceCommons.DispatchMessageW(msg);
            }
            if (sw.ElapsedMilliseconds < ms)
            {
                Thread.Sleep(5);
            }
        } while (sw.ElapsedMilliseconds < ms);
    }
}
