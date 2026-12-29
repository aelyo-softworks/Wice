using System.Diagnostics;
using System.Runtime.ExceptionServices;
using DirectN;
using Wice;
using Wice.Interop;
using Wice.Samples.Gallery;
using Wice.Samples.Gallery.Pages;
using Wice.Samples.Gallery.Samples;
using Xunit;
using Xunit.Abstractions;

namespace WiceAot.UnitTests;

[CollectionDefinition("UI Sequential", DisableParallelization = true)]
public class UiSequentialCollection;

[Collection("UI Sequential")]
public class GallerySmokeTests(ITestOutputHelper output)
{
    [Fact]
    public void Gallery_AllPagesAndSamples_LoadRenderResizeScrollAndDetachWithoutErrors()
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
                using var win = new GalleryWindow();
                try
                {
                    win.ResizeClient(1400, 900);
                    Pump(80);
                    AssertNoErrors("GalleryWindow initial render");

                    // 1. Visit every top-level Page via its sidebar header
                    var headers = win.AllChildren.OfType<SymbolHeader>().Where(h => h.Data is Page).ToList();
                    Assert.True(headers.Count >= 8, $"Expected at least 8 Gallery sidebar pages, got {headers.Count}");

                    var sampleListCount = 0;
                    var sampleVisualCount = 0;

                    foreach (var header in headers)
                    {
                        var page = (Page)header.Data!;
                        header.IsSelected = true;
                        Pump(50);
                        AssertNoErrors($"Top-level page '{page.HeaderText}'");

                        // If it's a SampleListPage, visit every SampleList inside it!
                        if (page is SampleListPage)
                        {
                            var buttons = page.AllChildren.OfType<SampleButton>().ToList();
                            Assert.NotEmpty(buttons);

                            foreach (var btn in buttons)
                            {
                                // Return to the SampleListPage before clicking the next SampleButton
                                win.ShowPage(page);
                                Pump(40);

                                sampleListCount++;
                                ClickVisualCenter(win, btn);
                                Pump(70);

                                var sampleListVisual = win.AllChildren.OfType<SampleListVisual>().FirstOrDefault();
                                Assert.NotNull(sampleListVisual);
                                var title = sampleListVisual!.Title.Text;
                                output.WriteLine($"  Verified SampleList: {page.HeaderText} / {title}");
                                AssertNoErrors($"SampleList '{title}' initial render");

                                var samples = sampleListVisual.AllChildren.OfType<SampleVisual>().ToList();
                                Assert.NotEmpty(samples);
                                sampleVisualCount += samples.Count;

                                foreach (var svSample in samples)
                                {
                                    Assert.True(
                                        svSample.DesiredSize.width > 0 && svSample.DesiredSize.height > 0,
                                        $"SampleVisual in '{title}' had empty DesiredSize: {svSample.DesiredSize}");
                                }
                                Assert.True(
                                    samples[0].AbsoluteRenderBounds.Width > 0 && samples[0].AbsoluteRenderBounds.Height > 0,
                                    $"First SampleVisual in '{title}' had empty AbsoluteRenderBounds: {samples[0].AbsoluteRenderBounds}");

                                // Scroll down and back up on any ScrollViewer inside the SampleListVisual
                                foreach (var sv in sampleListVisual.AllChildren.OfType<ScrollViewer>().ToList())
                                {
                                    if (sv.VerticalMaxOffset > 0)
                                    {
                                        sv.VerticalOffset = Math.Min(150, sv.VerticalMaxOffset);
                                        Pump(25);
                                        sv.VerticalOffset = 0;
                                        Pump(25);
                                    }
                                }
                                AssertNoErrors($"SampleList '{title}' after scroll");
                            }
                        }
                    }

                    // 2. Specifically test AboutPage -> "System Info ..." dialog -> switch away -> switch back -> re-open
                    var aboutHeader = headers.First(h => h.Data is AboutPage);
                    var miscHeader = headers.First(h => h.Data is MiscPage);

                    aboutHeader.IsSelected = true;
                    Pump(50);

                    var aboutPage = (AboutPage)aboutHeader.Data!;
                    var sysInfoBtn = aboutPage.AllChildren.OfType<RoundedButton>().First(b => b.Text.Text.Contains("System Info"));
                    ClickVisualCenter(win, sysInfoBtn);
                    Pump(80);
                    AssertNoErrors("AboutPage System Info first open");

                    var pg1 = aboutPage.AllChildren.FirstOrDefault(v => v.GetType().Name.StartsWith("PropertyGrid"));
                    Assert.NotNull(pg1);
                    Assert.True(pg1!.AbsoluteRenderBounds.Width > 50 && pg1.AbsoluteRenderBounds.Height > 50, $"First PropertyGrid bounds empty: {pg1.AbsoluteRenderBounds}");

                    // Switch away to Misc and back to About
                    miscHeader.IsSelected = true;
                    Pump(50);
                    AssertNoErrors("Switch away from AboutPage with open dialog");

                    aboutHeader.IsSelected = true;
                    Pump(50);
                    AssertNoErrors("Switch back to AboutPage");

                    ClickVisualCenter(win, sysInfoBtn);
                    Pump(80);
                    AssertNoErrors("AboutPage System Info second open");

                    var pg2 = aboutPage.AllChildren.FirstOrDefault(v => v.GetType().Name.StartsWith("PropertyGrid"));
                    Assert.NotNull(pg2);
                    Assert.True(pg2!.AbsoluteRenderBounds.Width > 50 && pg2.AbsoluteRenderBounds.Height > 50, $"Second PropertyGrid bounds empty: {pg2.AbsoluteRenderBounds}");

                    // 3. Resize window while dialog is open, then close cleanly
                    win.ResizeClient(1250, 820);
                    Pump(60);
                    AssertNoErrors("Resize GalleryWindow with open dialog");

                    output.WriteLine($"Gallery smoke test passed: {headers.Count} pages, {sampleListCount} sample lists, {sampleVisualCount} sample visuals verified with 0 errors.");
                }
                finally
                {
                    win.Destroy();
                    Pump(50);
                }

                AssertNoErrors("GalleryWindow destroy");
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        Application.ExitAllOnLastWindowRemoved = originalExitAll;
        Application.ShowFatalErrorsOnUnhandledException = originalShowFatal;

        if (failure != null)
            ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static void AssertNoErrors(string stage)
    {
        var errors = Application.GetErrors(clear: true);
        Assert.True(errors.Count == 0, $"Errors recorded at stage '{stage}':\n" + string.Join("\n---\n", errors.Select(e => e.ToString())));
    }

    private static void ClickVisualCenter(Window win, Visual visual)
    {
        var b = visual.AbsoluteRenderBounds;
        Assert.True(b.Width > 0 && b.Height > 0, $"Cannot click visual '{visual}' with empty bounds {b}");
        var cx = (int)(b.left + b.Width / 2);
        var cy = (int)(b.top + b.Height / 2);
        const uint WM_LBUTTONDOWN = 0x0201;
        const uint WM_LBUTTONUP = 0x0202;
        const nuint MK_LBUTTON = 0x0001;
        var lParam = new LPARAM { Value = (nint)((cy << 16) | (cx & 0xFFFF)) };
        WiceCommons.SendMessageW(win.Handle, WM_LBUTTONDOWN, new WPARAM { Value = MK_LBUTTON }, lParam);
        WiceCommons.SendMessageW(win.Handle, WM_LBUTTONUP, WPARAM.Null, lParam);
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
                Thread.Sleep(5);
        } while (sw.ElapsedMilliseconds < ms);
    }
}
