using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using DirectN;
using DirectN.Extensions;
using DirectN.Extensions.Com;
using Wice;
using Wice.Interop;
using Xunit;
using Xunit.Abstractions;

namespace WiceAot.UnitTests;

[Collection("UI Sequential")]
public class DpiAndDataBindingTests(ITestOutputHelper output)
{
    private sealed class InspectableRichTextBox(DirectN.Extensions.Utilities.TextServicesGenerator generator) : RichTextBox(generator)
    {
        public void InvokeRenderCore(RenderContext context) => RenderCore(context);
    }

    [Fact]
    public void RichTextBox_DynamicDpi_ScalesLayoutAndRenderedInkAcrossWindowsAndOfficeGenerators()
    {
        var originalExitAll = Application.ExitAllOnLastWindowRemoved;
        var originalShowFatal = Application.ShowFatalErrorsOnUnhandledException;
        Application.ExitAllOnLastWindowRemoved = false;
        Application.ShowFatalErrorsOnUnhandledException = false;
        Application.ClearErrors();
        Exception? failure = null;

        var thread = new Thread(() =>
        {
            var prevDpiCtx = Functions.SetThreadDpiAwarenessContext(DPI_AWARENESS_CONTEXT.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
            try
            {
                using var app = new Application { ExitOnLastWindowRemoved = false };
                var testedAny = false;

                foreach (var gen in new[] { DirectN.Extensions.Utilities.TextServicesGenerator.Default, DirectN.Extensions.Utilities.TextServicesGenerator.Office })
                {
                    InspectableRichTextBox? rtb;
                    try
                    {
                        rtb = new InspectableRichTextBox(gen);
                    }
                    catch
                    {
                        continue; // Office RichEdit not installed on this machine
                    }

                    testedAny = true;
                    var win = new Window();
                    try
                    {
                        win.ResizeClient(800, 500);
                        _ = win.Native;
                        _ = win.CompositionDevice;

                        rtb.Options |= DirectN.Extensions.Utilities.TextHostOptions.WordWrap;
                        rtb.RtfText = @"{\rtf1\ansi\deff0\fs24 Hello RichEdit DPI Scaling 123}";
                        win.Children.Add(rtb);
                        Pump(50);

                        // Baseline 96 DPI (100%)
                        SendDpiChanged(win, 96, 800, 500);
                        Pump(50);
                        Assert.Equal(1.0f, rtb.ZoomFactor, precision: 3);
                        var size96 = rtb.DesiredSize;
                        var ink96 = MeasureRichTextBoxInk(app, rtb, 600, 120);

                        // 120 DPI (125%)
                        SendDpiChanged(win, 120, 1000, 625);
                        Pump(50);
                        Assert.Equal(1.25f, rtb.ZoomFactor, precision: 3);
                        var size120 = rtb.DesiredSize;
                        var ink120 = MeasureRichTextBoxInk(app, rtb, 600, 120);

                        // 192 DPI (200%)
                        SendDpiChanged(win, 192, 1600, 1000);
                        Pump(50);
                        Assert.Equal(2.0f, rtb.ZoomFactor, precision: 3);
                        var size192 = rtb.DesiredSize;
                        var ink192 = MeasureRichTextBoxInk(app, rtb, 600, 120);

                        // Back to 96 DPI (100%)
                        SendDpiChanged(win, 96, 800, 500);
                        Pump(50);
                        Assert.Equal(1.0f, rtb.ZoomFactor, precision: 3);
                        var sizeBack = rtb.DesiredSize;

                        output.WriteLine($"[{gen} / {rtb.GeneratorVersion.TrimEnd('\0')}] 96: size={size96.width:F0}x{size96.height:F0} ink={ink96.Width}x{ink96.Height} | 120 (125%): size={size120.width:F0}x{size120.height:F0} ink={ink120.Width}x{ink120.Height} | 192 (200%): size={size192.width:F0}x{size192.height:F0} ink={ink192.Width}x{ink192.Height}");

                        Assert.InRange(size120.width / size96.width, 1.18f, 1.32f);
                        Assert.InRange(size120.height / size96.height, 1.15f, 1.35f);
                        Assert.InRange(ink120.Width / (float)ink96.Width, 1.18f, 1.32f);
                        Assert.InRange(ink120.Height / (float)ink96.Height, 1.15f, 1.38f);

                        Assert.InRange(size192.width / size96.width, 1.85f, 2.15f);
                        Assert.InRange(ink192.Width / (float)ink96.Width, 1.85f, 2.15f);
                        Assert.InRange(ink192.Height / (float)ink96.Height, 1.80f, 2.20f);

                        Assert.Equal(size96.width, sizeBack.width, precision: 1);
                        Assert.Equal(size96.height, sizeBack.height, precision: 1);
                    }
                    finally
                    {
                        win.Destroy();
                        Pump(30);
                    }
                }

                Assert.True(testedAny, "At least the Default Windows RichEdit generator must be available.");
                Assert.Empty(Application.GetErrors(clear: true));
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                if (prevDpiCtx.Value != 0)
                {
                    Functions.SetThreadDpiAwarenessContext(prevDpiCtx);
                }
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

    private static (int Width, int Height) MeasureRichTextBoxInk(Application app, InspectableRichTextBox rtb, uint w, uint h)
    {
        using var wicBmp = WicImagingFactory.CreateBitmap(w, h, Constants.GUID_WICPixelFormat32bppPBGRA, WICBitmapCreateCacheOption.WICBitmapCacheOnLoad);
        var props = new D2D1_RENDER_TARGET_PROPERTIES
        {
            pixelFormat = new D2D1_PIXEL_FORMAT
            {
                format = DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM,
                alphaMode = D2D1_ALPHA_MODE.D2D1_ALPHA_MODE_PREMULTIPLIED
            }
        };
        using var rt = app.ResourceManager.D2DFactory.CreateWicBitmapRenderTarget(wicBmp, props);
        using var dc = rt.As<ID2D1DeviceContext>()!;
        dc.Object.BeginDraw();
        try
        {
            dc.Clear(D3DCOLORVALUE.Transparent);
            RenderContext.WithRenderContext(dc, ctx => rtb.InvokeRenderCore(ctx));
        }
        finally
        {
            dc.Object.EndDraw(0, 0).ThrowOnError();
        }

        int minX = (int)w, minY = (int)h, maxX = -1, maxY = -1;
        using var bmpLock = wicBmp.Lock(WICBitmapLockFlags.WICBitmapLockRead);
        bmpLock.Object.GetStride(out var stride).ThrowOnError();
        bmpLock.Object.GetDataPointer(out _, out var dataPtr).ThrowOnError();
        for (int y = 0; y < h; y++)
        {
            var rowOffset = y * (int)stride;
            for (int x = 0; x < w; x++)
            {
                if (Marshal.ReadByte(dataPtr, rowOffset + x * 4 + 3) > 0)
                {
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }
        }
        return maxX < 0 ? (0, 0) : (maxX - minX + 1, maxY - minY + 1);
    }
    private sealed class BoundRow(string name, int id)
    {
        public string Name { get; } = name;
        public int Id { get; } = id;
    }

    [Fact]
    public void DataSource_WeakSubscription_DoesNotLeakAndCachesMemberReflection()
    {
        var collection = new ObservableCollection<BoundRow>
        {
            new("Alpha", 1),
            new("Beta", 2),
        };

        var changes = 0;
        using (var ds = new DataSource(collection))
        {
            ds.SourceChanged += (s, e) => changes++;
            var projected = ds.Enumerate(new DataSourceEnumerateOptions { Member = nameof(BoundRow.Name) }).Cast<string>().ToArray();
            Assert.Equal(["Alpha", "Beta"], projected);

            collection.Add(new BoundRow("Gamma", 3));
            Assert.Equal(1, changes);
        }

        // After Dispose, collection mutations must no longer fire SourceChanged
        collection.Add(new BoundRow("Delta", 4));
        Assert.Equal(1, changes);

        // Even without calling Dispose, weak relay must not keep DataSource alive
        var weakRef = CreateUnreferencedDataSource(collection);
        for (var i = 0; i < 6; i++)
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            if (!IsAlive(weakRef))
                break;
        }
        Assert.False(IsAlive(weakRef), "DataSource was leaked by strong event subscription on ObservableCollection.");

        // Triggering an event after collection cleans up the weak relay without throwing
        collection.Add(new BoundRow("Epsilon", 5));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool IsAlive(WeakReference<DataSource> weakRef) => weakRef.TryGetTarget(out _);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference<DataSource> CreateUnreferencedDataSource(ObservableCollection<BoundRow> collection)
    {
        var ds = new DataSource(collection);
        return new WeakReference<DataSource>(ds);
    }

    [Fact]
    public void ListBox_Virtualizing_10000Items_RealizesOnlyViewportAndRecyclesOnScroll()
    {
        var originalExitAll = Application.ExitAllOnLastWindowRemoved;
        var originalShowFatal = Application.ShowFatalErrorsOnUnhandledException;
        Application.ExitAllOnLastWindowRemoved = false;
        Application.ShowFatalErrorsOnUnhandledException = false;
        Application.ClearErrors();
        Exception? failure = null;

        var thread = new Thread(() =>
        {
            var prevDpiCtx = Functions.SetThreadDpiAwarenessContext(DPI_AWARENESS_CONTEXT.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
            try
            {
                using var app = new Application { ExitOnLastWindowRemoved = false };
                var win = new Window();
                try
                {
                    win.ResizeClient(600, 400);
                    _ = win.Native;
                    _ = win.CompositionDevice;

                    var items = Enumerable.Range(0, 10000).Select(i => $"Virtual Row #{i:D5}").ToList();
                    var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
                    win.Children.Add(sv);

                    var lb = new ListBox
                    {
                        IsVirtualizing = true,
                        DataSource = items
                    };
                    sv.Child = lb;
                    Pump(60);

                    Assert.Equal(10000, lb.ItemCount);
                    Assert.True(lb.Children.Count > 0 && lb.Children.Count < 80, $"Expected viewport-only realization, got {lb.Children.Count}");
                    var initialRealized = lb.Children.Count;

                    // Verify item 0 is rendered at the top
                    var topVisibleTexts = lb.Items.Where(i => i.IsVisible).Select(i => ((TextBox)i.Child!).Text).ToList();
                    Assert.Contains("Virtual Row #00000", topVisibleTexts);

                    // Scroll halfway down (~item 5000) and verify containers are recycled and rebound
                    sv.VerticalOffset = sv.VerticalMaxOffset / 2f;
                    Pump(60);

                    Assert.True(lb.Children.Count <= initialRealized + 12, $"Containers should be recycled, grew from {initialRealized} to {lb.Children.Count}");
                    var midVisibleTexts = lb.Items.Where(i => i.IsVisible).Select(i => ((TextBox)i.Child!).Text).ToList();
                    Assert.DoesNotContain("Virtual Row #00000", midVisibleTexts);
                    Assert.Contains(midVisibleTexts, t => t.StartsWith("Virtual Row #04") || t.StartsWith("Virtual Row #05"));

                    // ScrollIntoView to near the end
                    Assert.True(lb.ScrollIntoView("Virtual Row #09990"));
                    Pump(60);
                    var endVisibleTexts = lb.Items.Where(i => i.IsVisible).Select(i => ((TextBox)i.Child!).Text).ToList();
                    Assert.Contains("Virtual Row #09990", endVisibleTexts);

                    output.WriteLine($"ListBox virtualized 10,000 items with only {lb.Children.Count} total recycled containers.");
                }
                finally
                {
                    win.Destroy();
                    Pump(30);
                }

                var errors = Application.GetErrors(clear: true);
                Assert.Empty(errors);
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

    [Fact]
    public void DynamicDpi_96_120_144_192_96_RescalesThemeTextBoxAndGridSplitterCleanly()
    {
        var originalExitAll = Application.ExitAllOnLastWindowRemoved;
        var originalShowFatal = Application.ShowFatalErrorsOnUnhandledException;
        Application.ExitAllOnLastWindowRemoved = false;
        Application.ShowFatalErrorsOnUnhandledException = false;
        Application.ClearErrors();
        Exception? failure = null;

        var thread = new Thread(() =>
        {
            var prevDpiCtx = Functions.SetThreadDpiAwarenessContext(DPI_AWARENESS_CONTEXT.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
            try
            {
                using var app = new Application { ExitOnLastWindowRemoved = false };
                var win = new Window();
                try
                {
                    win.ResizeClient(900, 600);
                    _ = win.Native;
                    _ = win.CompositionDevice;

                    var root = new Stack { LastChildFill = false };
                    win.Children.Add(root);

                    var defaultText = new TextBox { Text = "Per-Monitor V2 DPI Test" };
                    root.Children.Add(defaultText);

                    var grid = new Grid { Height = 80 };
                    grid.Columns.Add(new GridColumn());
                    grid.Columns.Add(new GridColumn());
                    var splitter = new GridSplitter();
                    grid.Children.Add(splitter);
                    Grid.SetColumn(splitter, 1);
                    root.Children.Add(grid);

                    var tabs = new Tabs { Height = 120 };
                    var page = new TabPage();
                    page.Header.Text.Text = "Tab 1";
                    page.Content = new TextBox { Text = "Tab Content" };
                    tabs.Pages.Add(page);
                    root.Children.Add(tabs);

                    var checkBox = new CheckBox();
                    root.Children.Add(checkBox);

                    var slider = new Slider<float> { Width = 300 };
                    root.Children.Add(slider);

                    Pump(60);

                    // Normalize baseline to 96 DPI (in case the test machine's primary monitor is already 120/144 DPI)
                    SendDpiChanged(win, 96, 900, 600);
                    Pump(60);
                    Assert.Equal(96u, win.Theme.CurrentDpi);

                    var font96 = win.Theme.DefaultFontSize;
                    var textHeight96 = defaultText.DesiredSize.height;
                    var splitterWidth96 = splitter.Width;
                    Assert.True(textHeight96 > 0);
                    Assert.True(splitterWidth96 > 0);

                    // 125% (120 DPI) — exact second-monitor scaling
                    SendDpiChanged(win, 120, 1125, 750);
                    Pump(60);
                    Assert.Equal(120u, win.Theme.CurrentDpi);
                    Assert.Equal(font96 * 1.25f, win.Theme.DefaultFontSize, precision: 2);
                    Assert.True(defaultText.DesiredSize.height > textHeight96 * 1.15f, $"TextBox height should scale up at 125% DPI: 96={textHeight96}, 120={defaultText.DesiredSize.height}");
                    Assert.Equal(splitterWidth96 * 1.25f, splitter.Width, precision: 2);

                    // 150% (144 DPI)
                    SendDpiChanged(win, 144, 1350, 900);
                    Pump(60);
                    Assert.Equal(144u, win.Theme.CurrentDpi);
                    Assert.Equal(font96 * 1.5f, win.Theme.DefaultFontSize, precision: 2);
                    Assert.True(defaultText.DesiredSize.height > textHeight96 * 1.35f, $"TextBox height should scale up at 150% DPI: 96={textHeight96}, 144={defaultText.DesiredSize.height}");

                    // 200% (192 DPI)
                    SendDpiChanged(win, 192, 1600, 1000);
                    Pump(60);
                    Assert.Equal(192u, win.Theme.CurrentDpi);
                    Assert.Equal(font96 * 2.0f, win.Theme.DefaultFontSize, precision: 2);
                    Assert.True(defaultText.DesiredSize.height > textHeight96 * 1.75f, $"TextBox height should scale up at 200% DPI: 96={textHeight96}, 192={defaultText.DesiredSize.height}");

                    // Back to 100% (96 DPI) — must return cleanly without drift
                    SendDpiChanged(win, 96, 900, 600);
                    Pump(60);
                    Assert.Equal(96u, win.Theme.CurrentDpi);
                    Assert.Equal(font96, win.Theme.DefaultFontSize, precision: 2);
                    Assert.Equal(textHeight96, defaultText.DesiredSize.height, precision: 1);
                    Assert.Equal(splitterWidth96, splitter.Width, precision: 2);

                    output.WriteLine($"DPI transition verified (96->120->144->192->96): TextBox height 96={textHeight96:F1}, Splitter width 96={splitterWidth96:F1}, 0 errors.");
                }
                finally
                {
                    win.Destroy();
                    Pump(30);
                }

                var errors = Application.GetErrors(clear: true);
                Assert.True(errors.Count == 0, "Errors during DPI transitions:\n" + string.Join("\n", errors.Select(e => e.ToString())));
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                if (prevDpiCtx.Value != 0)
                {
                    Functions.SetThreadDpiAwarenessContext(prevDpiCtx);
                }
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

    private static void SendDpiChanged(Window win, ushort dpi, int width, int height)
    {
        var rc = new RECT(100, 100, 100 + width, 100 + height);
        var ptr = Marshal.AllocHGlobal(Marshal.SizeOf<RECT>());
        try
        {
            Marshal.StructureToPtr(rc, ptr, false);
            var wParam = new WPARAM { Value = (nuint)(((uint)dpi << 16) | dpi) };
            WiceCommons.SendMessageW(win.Handle, DirectN.Extensions.Utilities.MessageDecoder.WM_DPICHANGED, wParam, new LPARAM { Value = ptr });
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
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
                Thread.Sleep(5);
        } while (sw.ElapsedMilliseconds < ms);
    }
}
