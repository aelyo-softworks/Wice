using System.Diagnostics;
using System.Runtime.ExceptionServices;
using DirectN;
using Wice;
using Wice.Interop;
using Xunit;
using Xunit.Abstractions;

namespace WiceAot.UnitTests;

[Collection("UI Sequential")]
public class PerformanceBenchmarkTests(ITestOutputHelper output)
{
    private sealed class CountingRenderVisual : RenderVisual
    {
        public int RenderCoreCount { get; private set; }

        protected override void RenderCore(RenderContext context)
        {
            RenderCoreCount++;
            base.RenderCore(context);
        }
    }

    [Fact]
    public void Benchmark_CoreUiWorkloads_ReportTimingsAndAllocations()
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

                // -----------------------------------------------------------------
                // 1. Visual tree build + initial layout/render: 1,000 Stack children
                // -----------------------------------------------------------------
                RunInWindow(win =>
                {
                    var stack = new Stack { LastChildFill = false };
                    win.Children.Add(stack);

                    var allocBefore = GC.GetAllocatedBytesForCurrentThread();
                    var sw = Stopwatch.StartNew();
                    for (var i = 0; i < 1000; i++)
                    {
                        stack.Children.Add(new Border { Width = 120, Height = 24 });
                    }
                    var attachMs = sw.Elapsed.TotalMilliseconds;
                    var attachBytes = GC.GetAllocatedBytesForCurrentThread() - allocBefore;

                    allocBefore = GC.GetAllocatedBytesForCurrentThread();
                    sw.Restart();
                    PumpUntilIdle();
                    var layoutRenderMs = sw.Elapsed.TotalMilliseconds;
                    var layoutRenderBytes = GC.GetAllocatedBytesForCurrentThread() - allocBefore;

                    output.WriteLine($"[1. Stack 1000 Borders] Attach: {attachMs:F2} ms ({attachBytes / 1024.0:F1} KB) | Layout+Render: {layoutRenderMs:F2} ms ({layoutRenderBytes / 1024.0:F1} KB)");
                    Assert.True(attachMs < 3000, $"Attaching 1000 children was too slow: {attachMs:F1} ms");
                });

                // -----------------------------------------------------------------
                // 2. ScrollViewer: 100 scroll frames over 100 RenderVisual + TextBox rows
                // -----------------------------------------------------------------
                RunInWindow(win =>
                {
                    var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
                    win.Children.Add(sv);

                    var stack = new Stack { LastChildFill = false };
                    sv.Child = stack;

                    var countingVisuals = new List<CountingRenderVisual>(50);
                    for (var i = 0; i < 50; i++)
                    {
                        var row = new Stack { Orientation = Orientation.Horizontal, LastChildFill = false };
                        var rv = new CountingRenderVisual { Width = 80, Height = 24, BackgroundColor = D3DCOLORVALUE.LightBlue };
                        var tb = new TextBox { Text = $"Row #{i:D3} - Wice scroll benchmark item", Width = 320, Height = 24 };
                        row.Children.Add(rv);
                        row.Children.Add(tb);
                        stack.Children.Add(row);
                        countingVisuals.Add(rv);
                    }

                    PumpUntilIdle();
                    var initialDraws = countingVisuals.Sum(v => v.RenderCoreCount);
                    Assert.True(initialDraws > 0, "Expected initial D2D draws for visible rows.");

                    // Warm one scroll step
                    sv.VerticalOffset = 10;
                    PumpUntilIdle();
                    var drawsBeforeBench = countingVisuals.Sum(v => v.RenderCoreCount);

                    var allocBefore = GC.GetAllocatedBytesForCurrentThread();
                    var sw = Stopwatch.StartNew();
                    const int frames = 100;
                    var maxOffset = Math.Max(100f, sv.VerticalMaxOffset);
                    for (var f = 0; f < frames; f++)
                    {
                        sv.VerticalOffset = (f * 7f) % maxOffset;
                        PumpUntilIdle();
                    }
                    sw.Stop();
                    var scrollBytes = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
                    var drawsDuringScroll = countingVisuals.Sum(v => v.RenderCoreCount) - drawsBeforeBench;

                    output.WriteLine($"[2. ScrollViewer 100 frames (50 RenderVisual+TextBox rows)] Total: {sw.Elapsed.TotalMilliseconds:F2} ms ({sw.Elapsed.TotalMilliseconds / frames:F2} ms/frame) | Alloc: {scrollBytes / 1024.0:F1} KB ({scrollBytes / (double)frames / 1024.0:F2} KB/frame) | Extra D2D draws: {drawsDuringScroll}");
                    Assert.Equal(0, drawsDuringScroll);
                });

                // -----------------------------------------------------------------
                // 3. Hit-testing: 1,000 GetIntersectingVisuals + 200 WM_MOUSEMOVE over 500 visuals
                // -----------------------------------------------------------------
                RunInWindow(win =>
                {
                    var grid = new UniformGrid { Columns = 25, Rows = 20 };
                    win.Children.Add(grid);
                    for (var i = 0; i < 500; i++)
                    {
                        grid.Children.Add(new Border());
                    }
                    PumpUntilIdle();

                    // Warmup
                    _ = win.GetIntersectingVisuals(new D2D_POINT_2F(400, 300));

                    var allocBefore = GC.GetAllocatedBytesForCurrentThread();
                    var sw = Stopwatch.StartNew();
                    const int queries = 1000;
                    var totalHits = 0;
                    for (var i = 0; i < queries; i++)
                    {
                        var x = (i * 37) % 950 + 10;
                        var y = (i * 29) % 650 + 10;
                        totalHits += win.GetIntersectingVisuals(new D2D_POINT_2F(x, y)).Count;
                    }
                    sw.Stop();
                    var queryBytes = GC.GetAllocatedBytesForCurrentThread() - allocBefore;

                    const uint WM_MOUSEMOVE = 0x0200;
                    var allocMoveBefore = GC.GetAllocatedBytesForCurrentThread();
                    var swMove = Stopwatch.StartNew();
                    const int moves = 200;
                    for (var i = 0; i < moves; i++)
                    {
                        var x = (i * 41) % 950 + 10;
                        var y = (i * 23) % 650 + 10;
                        var lParam = new LPARAM { Value = (nint)((y << 16) | (x & 0xFFFF)) };
                        WiceCommons.SendMessageW(win.Handle, WM_MOUSEMOVE, WPARAM.Null, lParam);
                    }
                    PumpUntilIdle();
                    swMove.Stop();
                    var moveBytes = GC.GetAllocatedBytesForCurrentThread() - allocMoveBefore;

                    output.WriteLine($"[3. HitTest 500 visuals] 1000 queries: {sw.Elapsed.TotalMilliseconds:F2} ms ({sw.Elapsed.TotalMilliseconds * 1000.0 / queries:F1} us/query, {queryBytes / (double)queries:F0} B/query, hits={totalHits}) | 200 WM_MOUSEMOVE: {swMove.Elapsed.TotalMilliseconds:F2} ms ({moveBytes / (double)moves / 1024.0:F2} KB/move)");
                    Assert.True(totalHits > 0);
                });

                // -----------------------------------------------------------------
                // 4. ListBox: 1,000 data-bound items (bind + initial layout/render)
                // -----------------------------------------------------------------
                RunInWindow(win =>
                {
                    var items = Enumerable.Range(0, 1000).Select(i => $"Item #{i:D4}").ToList();
                    var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
                    win.Children.Add(sv);

                    var allocBefore = GC.GetAllocatedBytesForCurrentThread();
                    var sw = Stopwatch.StartNew();
                    var lb = new ListBox { DataSource = items };
                    sv.Child = lb;
                    PumpUntilIdle();
                    sw.Stop();
                    var lbBytes = GC.GetAllocatedBytesForCurrentThread() - allocBefore;

                    output.WriteLine($"[4a. ListBox 1000 items (non-virtualizing)] {sw.Elapsed.TotalMilliseconds:F2} ms | Alloc: {lbBytes / 1024.0:F1} KB | Children: {lb.Children.Count}");
                    Assert.Equal(1000, lb.Children.Count);
                });

                RunInWindow(win =>
                {
                    var items = Enumerable.Range(0, 1000).Select(i => $"Item #{i:D4}").ToList();
                    var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
                    win.Children.Add(sv);

                    var allocBefore = GC.GetAllocatedBytesForCurrentThread();
                    var sw = Stopwatch.StartNew();
                    var lb = new ListBox { IsVirtualizing = true, DataSource = items };
                    sv.Child = lb;
                    PumpUntilIdle();
                    sw.Stop();
                    var lbBytes = GC.GetAllocatedBytesForCurrentThread() - allocBefore;

                    output.WriteLine($"[4b. ListBox 1000 items (IsVirtualizing=true)] {sw.Elapsed.TotalMilliseconds:F2} ms | Alloc: {lbBytes / 1024.0:F1} KB | ItemCount: {lb.ItemCount} | Realized Children: {lb.Children.Count}");
                    Assert.Equal(1000, lb.ItemCount);
                    Assert.True(lb.Children.Count < 80, $"Expected viewport-bounded children, got {lb.Children.Count}");
                });

                // -----------------------------------------------------------------
                // 5. Large TextBox (500 lines, 20 edits) + FastTextBox (5,000 lines, 50 scrolls)
                // -----------------------------------------------------------------
                RunInWindow(win =>
                {
                    var lines500 = string.Join(Environment.NewLine, Enumerable.Range(0, 500).Select(i => $"Line {i:D4}: The quick brown fox jumps over the lazy dog."));
                    var tb = new TextBox { Text = lines500, Width = 600, Height = 400, IsEditable = true };
                    win.Children.Add(tb);
                    PumpUntilIdle();

                    var allocBefore = GC.GetAllocatedBytesForCurrentThread();
                    var sw = Stopwatch.StartNew();
                    for (var i = 0; i < 20; i++)
                    {
                        tb.InsertText("x", 10 + i);
                        PumpUntilIdle();
                    }
                    sw.Stop();
                    var tbBytes = GC.GetAllocatedBytesForCurrentThread() - allocBefore;

                    output.WriteLine($"[5a. TextBox 500 lines, 20 edits+renders] Total: {sw.Elapsed.TotalMilliseconds:F2} ms ({sw.Elapsed.TotalMilliseconds / 20.0:F2} ms/edit) | Alloc: {tbBytes / 1024.0:F1} KB");
                });

                RunInWindow(win =>
                {
                    var lines6000 = string.Join(Environment.NewLine, Enumerable.Range(0, 6000).Select(i => $"Line {i:D5}: FastTextBox performance benchmark content."));
                    var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
                    win.Children.Add(sv);
                    var ftb = new FastTextBox { FallbackLineCountThreshold = 100, Width = 600 };
                    sv.Child = ftb;
                    ftb.Text = lines6000;
                    PumpUntilIdle();

                    var maxOffset = Math.Max(200f, sv.VerticalMaxOffset);
                    var allocBefore = GC.GetAllocatedBytesForCurrentThread();
                    var sw = Stopwatch.StartNew();
                    for (var i = 0; i < 50; i++)
                    {
                        sv.VerticalOffset = (i * maxOffset) / 50f;
                        PumpUntilIdle();
                    }
                    sw.Stop();
                    var ftbBytes = GC.GetAllocatedBytesForCurrentThread() - allocBefore;

                    output.WriteLine($"[5b. FastTextBox 6000 lines, 50 scroll steps+renders] Total: {sw.Elapsed.TotalMilliseconds:F2} ms ({sw.Elapsed.TotalMilliseconds / 50.0:F2} ms/scroll) | Alloc: {ftbBytes / 1024.0:F1} KB");
                });

                var errors = Application.GetErrors(clear: true);
                Assert.True(errors.Count == 0, "Errors recorded during benchmarks:\n" + string.Join("\n", errors.Select(e => e.ToString())));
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

    private static void RunInWindow(Action<Window> action)
    {
        var win = new Window();
        try
        {
            win.ResizeClient(1000, 700);
            _ = win.Native;
            _ = win.CompositionDevice;
            action(win);
        }
        finally
        {
            win.Destroy();
            PumpUntilIdle();
        }
    }

    private static void PumpUntilIdle()
    {
        var drained = 0;
        while (drained < 500 && WiceCommons.PeekMessageW(out var msg, HWND.Null, 0, 0, PEEK_MESSAGE_REMOVE_TYPE.PM_REMOVE).Value != 0)
        {
            WiceCommons.TranslateMessage(msg);
            WiceCommons.DispatchMessageW(msg);
            drained++;
        }
    }
}
