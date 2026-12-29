using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using DirectN;
using Wice;
using Wice.Interop;
using Xunit;
using Xunit.Abstractions;

namespace WiceAot.UnitTests;

[Collection("UI Sequential")]
public class DpiAndDataBindingTests(ITestOutputHelper output)
{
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
            var prevDpiCtx = SetThreadDpiAwarenessContext((nint)(-4)); // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2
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
            var prevDpiCtx = SetThreadDpiAwarenessContext((nint)(-4)); // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2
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
                if (prevDpiCtx != 0)
                {
                    SetThreadDpiAwarenessContext(prevDpiCtx);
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

    [DllImport("user32.dll")]
    private static extern nint SetThreadDpiAwarenessContext(nint dpiContext);

    private static void SendDpiChanged(Window win, ushort dpi, int width, int height)
    {
        const uint WM_DPICHANGED = 0x02E0;
        var rc = new RECT(100, 100, 100 + width, 100 + height);
        var ptr = Marshal.AllocHGlobal(Marshal.SizeOf<RECT>());
        try
        {
            Marshal.StructureToPtr(rc, ptr, false);
            var wParam = new WPARAM { Value = (nuint)(((uint)dpi << 16) | dpi) };
            WiceCommons.SendMessageW(win.Handle, WM_DPICHANGED, wParam, new LPARAM { Value = ptr });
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
