using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using DirectN;
using Wice;
using Wice.Animation;
using Xunit;

namespace WiceAot.UnitTests;

public class CoreEngineAndThreadingTests
{
    private sealed class DisposableVisual : Visual, IDisposable
    {
        public bool IsDisposed { get; private set; }
        public void Dispose() => IsDisposed = true;
    }

    private sealed class DummyAnimation : Animation
    {
        public DummyAnimation(TimeSpan duration) => Duration = duration;
        protected override void OnTick() { }
    }

    private sealed class TestStoryboard(Window window) : Storyboard(window)
    {
    }

    private sealed class TestTheme : Theme
    {
        public TestTheme(Window window) : base(window) { }
        public void ApplyDpi(uint oldDpi, uint newDpi) => UpdateDpi(oldDpi, newDpi);
    }

    private sealed class TestApplicationScheduler : ApplicationScheduler
    {
        public BOOL CallGetMessage(out MSG msg, HWND hWnd, uint wMsgFilterMin, uint wMsgFilterMax)
            => GetMessage(out msg, hWnd, wMsgFilterMin, wMsgFilterMax);
    }

    [Fact]
    public void Application_UseDebugLayerSetter_HonorsFalse()
    {
        var original = Application.UseDebugLayer;
        try
        {
            Application.UseDebugLayer = false;
            Assert.False(Application.UseDebugLayer);
        }
        finally
        {
            Application.UseDebugLayer = original;
        }
    }

    [Fact]
    public async Task WindowSynchronizationContext_CreateCopyPreservesThreadId_AndNestedWithContextPreservesOuter()
    {
        var expectedThreadId = Environment.CurrentManagedThreadId;
        var ctx = new WindowSynchronizationContext();
        Assert.Equal(expectedThreadId, ctx.ManagedThreadId);

        var copy = await Task.Run(() => (WindowSynchronizationContext)ctx.CreateCopy());
        Assert.Equal(expectedThreadId, copy.ManagedThreadId);

        var previous = SynchronizationContext.Current;
        try
        {
            WindowSynchronizationContext.WithContext(() =>
            {
                var outer = SynchronizationContext.Current;
                Assert.IsType<WindowSynchronizationContext>(outer);

                WindowSynchronizationContext.WithContext(() =>
                {
                    Assert.Same(outer, SynchronizationContext.Current);
                });

                // Inner WithContext must NOT uninstall the outer context
                Assert.Same(outer, SynchronizationContext.Current);
            });

            Assert.Same(previous, SynchronizationContext.Current);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    [Fact]
    public async Task ApplicationScheduler_DisposeWhileWaiting_ExitsCleanly_AndDequeueTimeoutDoesNotStarve()
    {
        var ran = new ManualResetEventSlim(false);
        using var scheduler = new TestApplicationScheduler { DequeueTimeout = 30, WaitTimeout = 200 };

        var loopTask = Task.Run(() =>
        {
            while (scheduler.CallGetMessage(out var msg, HWND.Null, 0, 0).Value > 0)
            {
                // pump
            }
        });

        // Queue two tasks in rapid succession so the second hits DequeueTimeout throttling
        var t1 = Task.Factory.StartNew(() => { }, CancellationToken.None, TaskCreationOptions.None, scheduler);
        var t2 = Task.Factory.StartNew(() => ran.Set(), CancellationToken.None, TaskCreationOptions.None, scheduler);

        Assert.True(ran.Wait(TimeSpan.FromSeconds(2)), "Throttled task should execute after timeout without starving.");
        await Task.WhenAll(t1, t2);

        scheduler.Dispose();
        var completed = await Task.WhenAny(loopTask, Task.Delay(TimeSpan.FromSeconds(2)));
        Assert.Same(loopTask, completed);
        await loopTask;
    }

    [Fact]
    public void StaUiEngine_ThemeDpi_ResourceManager_VisualDisposal_AndStoryboard_WorkCorrectly()
    {
        var originalExitAll = Application.ExitAllOnLastWindowRemoved;
        Application.ExitAllOnLastWindowRemoved = false;
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var app = new Application { ExitOnLastWindowRemoved = false };
                var win = new Window();
                try
                {
                    // 1. Theme.UpdateDpi scales HeaderSelectionWidth once and leaves dimensionless ratios untouched
                    var theme = new TestTheme(win);
                    var origHeaderSel = theme.HeaderSelectionWidth;
                    var origBorderRatio = theme.ToggleBorderRatio;
                    var origRadiusRatio = theme.ToggleRadiusRatio;

                    theme.ApplyDpi(96, 192);
                    Assert.Equal(origHeaderSel * 2f, theme.HeaderSelectionWidth, precision: 3);
                    Assert.Equal(origBorderRatio, theme.ToggleBorderRatio, precision: 5);
                    Assert.Equal(origRadiusRatio, theme.ToggleRadiusRatio, precision: 5);

                    // 2. ResourceManager case-sensitive TextLayout caching & GetStrokeStyle respects properties
                    var fmt = app.ResourceManager.GetTextFormat(theme, "Segoe UI", 14)!;
                    var upper = app.ResourceManager.GetTextLayout(fmt, "Hello")!;
                    var lower = app.ResourceManager.GetTextLayout(fmt, "hello")!;
                    Assert.NotSame(upper, lower);

                    var strokeProps = new D2D1_STROKE_STYLE_PROPERTIES
                    {
                        startCap = D2D1_CAP_STYLE.D2D1_CAP_STYLE_ROUND,
                        endCap = D2D1_CAP_STYLE.D2D1_CAP_STYLE_SQUARE,
                        dashStyle = D2D1_DASH_STYLE.D2D1_DASH_STYLE_SOLID,
                        miterLimit = 5f,
                    };
                    var stroke = app.ResourceManager.GetStrokeStyle(strokeProps)!;
                    Assert.Equal(D2D1_CAP_STYLE.D2D1_CAP_STYLE_ROUND, stroke.Object.GetStartCap());
                    Assert.Equal(D2D1_CAP_STYLE.D2D1_CAP_STYLE_SQUARE, stroke.Object.GetEndCap());
                    Assert.Equal(D2D1_DASH_STYLE.D2D1_DASH_STYLE_SOLID, stroke.Object.GetDashStyle());

                    // 3. Visual.RemoveFromComposition disposes IDisposable child on detach
                    var child = new DisposableVisual();
                    win.Children.Add(child);
                    Assert.False(child.IsDisposed);
                    win.Children.Remove(child);
                    Assert.True(child.IsDisposed);

                    // 4. Storyboard.Duration is max of parallel children & Clear detaches Parent
                    var sb = new TestStoryboard(win);
                    var a1 = new DummyAnimation(TimeSpan.FromMilliseconds(100));
                    var a2 = new DummyAnimation(TimeSpan.FromMilliseconds(250));
                    sb.Children.Add(a1);
                    sb.Children.Add(a2);
                    Assert.Equal(TimeSpan.FromMilliseconds(250), sb.Duration);
                    Assert.Same(sb, a1.Parent);
                    sb.Children.Clear();
                    Assert.Null(a1.Parent);
                    Assert.Null(a2.Parent);
                }
                finally
                {
                    win.Destroy();
                }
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

        if (failure != null)
            ExceptionDispatchInfo.Capture(failure).Throw();
    }

    [Fact]
    public void NativeWindow_WindowCloseFreesGcHandle_AndFinalStyleRespectsFrameMode()
    {
        var originalExitAll = Application.ExitAllOnLastWindowRemoved;
        Application.ExitAllOnLastWindowRemoved = false;
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var app = new Application { ExitOnLastWindowRemoved = false };
                var (weakWin, style) = CreateShowAndDestroyWindow();

                for (var i = 0; i < 10 && IsAlive(weakWin); i++)
                {
                    GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
                    GC.WaitForPendingFinalizers();
                    GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
                }

                // FinalStyle for WindowsFrameMode.Standard should include WS_OVERLAPPEDWINDOW, not bare WS_THICKFRAME
                Assert.True(style.HasFlag(WINDOW_STYLE.WS_CAPTION));
                Assert.True(style.HasFlag(WINDOW_STYLE.WS_THICKFRAME));

                // Window must be collectible (GCHandle freed in WM_NCDESTROY, ResourceManager pruned, BaseObject weak ref)
                Assert.False(IsAlive(weakWin));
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

        if (failure != null)
            ExceptionDispatchInfo.Capture(failure).Throw();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool IsAlive(WeakReference<Window> weakRef) => weakRef.TryGetTarget(out _);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference<Window> WeakRef, WINDOW_STYLE Style) CreateShowAndDestroyWindow()
    {
        var win = new Window { WindowsFrameMode = WindowsFrameMode.Standard };
        var native = win.Native;
        var style = native.Style;

        // Trigger CompositorController and CompositionDevice creation so DestroyCore exercises full composition teardown
        _ = win.CompositionDevice;

        // Exercise nested detach where a descendant closes a DialogBox and clears a PropertyGrid during Window.Destroy()
        var host = new Border();
        var page = new DetachingDialogHost();
        host.Child = page;
        win.Children.Add(host);
        page.OpenDialog();

        // Also verify NativeWindow.Parents terminates cleanly (no infinite loop)
        _ = native.Parents.ToList();

        // Also verify NativeWindow.Props does not AV on Win32 atom properties
        _ = native.Props;

        win.Destroy();
        Assert.False(Application.HasErrors);
        return (new WeakReference<Window>(win), style);
    }

    private sealed class DummyModel
    {
        public string Title { get; set; } = "Hello";
        public int Count { get; set; } = 42;
    }

    private sealed class DetachingDialogHost : Dock
    {
        private DialogBox? _dialog;
        private Wice.PropertyGrid.PropertyGrid<DummyModel>? _pg;

        public void OpenDialog()
        {
            _dialog = new DialogBox();
            _pg = new Wice.PropertyGrid.PropertyGrid<DummyModel>();
            _dialog.Closed += (s, e) =>
            {
                _dialog = null;
                if (_pg != null)
                {
                    _pg.SelectedObject = null;
                    _pg = null;
                }
            };
            Children.Add(_dialog);
            _dialog.Content.Children.Add(_pg);
            _pg.SelectedObject = new DummyModel();
        }

        protected override void OnDetachingFromComposition(object? sender, EventArgs e)
        {
            base.OnDetachingFromComposition(sender, e);
            _dialog?.Close(animate: false);
        }
    }
}
