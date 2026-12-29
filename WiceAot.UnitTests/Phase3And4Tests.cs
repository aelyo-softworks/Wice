using System.Diagnostics;
using System.Runtime.ExceptionServices;
using DirectN;
using Wice;
using Wice.Animation;
using Wice.Effects;
using Wice.Interop;
using Wice.Utilities;
using Windows.Graphics.Effects;
using Comp = Windows.UI.Composition;
using Xunit;

namespace WiceAot.UnitTests;

public class Phase3And4Tests
{
    private sealed class TestItem(string name) : BaseObject
    {
        public string Label { get; } = name;
    }

    private sealed class TestMultiSourceEffect() : Effect(8)
    {
        public void SetSourceAt(int index, IGraphicsEffectSource? src) => SetSource(index, src);
        public IGraphicsEffectSource? GetSourceAt(int index) => GetSource(index);
    }

    private sealed class CountingRenderVisual : RenderVisual
    {
        public int RenderCoreCount { get; private set; }

        protected override void RenderCore(RenderContext context)
        {
            RenderCoreCount++;
            base.RenderCore(context);
        }
    }

    private sealed class PropertyResetVisual : Visual
    {
        public void ResetWidth() => ResetPropertyValue(WidthProperty);
        public void ResetMargin() => ResetPropertyValue(MarginProperty);
        public void ResetIsVisible() => ResetPropertyValue(IsVisibleProperty);
    }

    [Fact]
    public void BaseObjectCollection_InsertAfter_InsertsImmediatelyAfterTarget()
    {
        var col = new BaseObjectCollection<TestItem>();
        var a = new TestItem("A");
        var b = new TestItem("B");
        var c = new TestItem("C");
        col.Add(a);
        col.Add(b);

        col.InsertAfter(a, c);

        Assert.Equal(3, col.Count);
        Assert.Same(a, col[0]);
        Assert.Same(c, col[1]);
        Assert.Same(b, col[2]);
    }

    [Fact]
    public void UIExtensions_EaseWithNullFunction_IsLinearAcrossAllModes()
    {
        IEasingFunction? fn = null;
        foreach (var mode in new[] { EasingMode.In, EasingMode.Out, EasingMode.InOut })
        {
            Assert.Equal(0f, fn.Ease(0f, mode), precision: 5);
            Assert.Equal(0.25f, fn.Ease(0.25f, mode), precision: 5);
            Assert.Equal(0.5f, fn.Ease(0.5f, mode), precision: 5);
            Assert.Equal(0.75f, fn.Ease(0.75f, mode), precision: 5);
            Assert.Equal(1f, fn.Ease(1f, mode), precision: 5);
        }
    }

    [Fact]
    public void UndoStack_RingBufferWrapAround_PreservesLifoOrderAndBoundedCapacity()
    {
        var stack = new UndoStack<int>(capacity: 3);
        stack.Do(1);
        stack.Do(2);
        stack.Do(3);
        stack.Do(4); // evicts 1
        stack.Do(5); // evicts 2

        Assert.Equal(3, stack.UndoCount);
        Assert.Equal(0, stack.RedoCount);

        Assert.True(stack.TryUndo(6, out var v1));
        Assert.Equal(5, v1);
        Assert.True(stack.TryUndo(5, out var v2));
        Assert.Equal(4, v2);
        Assert.True(stack.TryUndo(4, out var v3));
        Assert.Equal(3, v3);
        Assert.False(stack.TryUndo(3, out _));

        Assert.Equal(3, stack.RedoCount);
        Assert.True(stack.TryRedo(3, out var r1));
        Assert.Equal(4, r1);
        Assert.True(stack.TryRedo(4, out var r2));
        Assert.Equal(5, r2);
        Assert.True(stack.TryRedo(5, out var r3));
        Assert.Equal(6, r3);
        Assert.False(stack.TryRedo(6, out _));

        stack.Clear();
        Assert.Equal(0, stack.UndoCount);
        Assert.Equal(0, stack.RedoCount);
    }

    [Fact]
    public void QuadTree_ListOverloadAndIntersectsWithNodes_MatchEnumerator()
    {
        var qt = new QuadTree<int>(new D2D_RECT_F(0, 0, 1000, 1000));
        for (var i = 0; i < 200; i++)
        {
            qt.Insert(i, D2D_RECT_F.Sized((i * 17) % 900, (i * 31) % 900, 40, 40));
        }

        var query = new D2D_RECT_F(100, 100, 300, 300);
        var expected = qt.GetIntersectingNodes(query).OrderBy(x => x).ToList();
        var actual = new List<int>();
        qt.GetIntersectingNodes(query, actual);
        actual.Sort();

        Assert.Equal(expected, actual);
        Assert.Equal(expected.Count > 0, qt.IntersectsWithNodes(query));
        Assert.False(qt.IntersectsWithNodes(new D2D_RECT_F(2000, 2000, 2010, 2010)));
    }

    [Fact]
    public void Canvas_PropertyMetadataAndZeroHeightKeepProportions_AreValid()
    {
        Assert.Equal(typeof(Canvas), Canvas.MeasureToContentProperty.DeclaringType);
        Assert.Equal(nameof(Canvas.MeasureToContent), Canvas.MeasureToContentProperty.Name);
        Assert.Equal(typeof(RenderLayerVisual), RenderLayerVisual.RenderEffectProperty.DeclaringType);

        var child = new Border { HorizontalAlignment = Alignment.Stretch, VerticalAlignment = Alignment.Stretch };
        child.Measure(new D2D_SIZE_F(100, 0));
        var rc = Canvas.GetRect(new D2D_SIZE_F(200, 100), child, GetRectOptions.KeepProportions | GetRectOptions.StretchHeightToParent);
        Assert.False(float.IsNaN(rc.Width) || float.IsInfinity(rc.Width));
    }

    [Fact]
    public void Image_GetDestinationRectangle_AlignmentFarDoesNotSquishOverflow()
    {
        var dest = Image.GetDestinationRectangle(
            new D2D_SIZE_F(300, 200),
            Alignment.Far,
            Alignment.Far,
            Stretch.None,
            StretchDirection.Both,
            new D2D_RECT_F(0, 0, 100, 80));

        Assert.Equal(0f, dest.left, precision: 3);
        Assert.Equal(300f, dest.Width, precision: 3);
        Assert.Equal(0f, dest.top, precision: 3);
        Assert.Equal(200f, dest.Height, precision: 3);
    }

    [Fact]
    public void Effect_SetSourceAtSparseIndex_PadsCorrectly()
    {
        var effect = new TestMultiSourceEffect();
        var src = new GaussianBlurEffect();
        effect.SetSourceAt(4, src);

        Assert.Null(effect.GetSourceAt(0));
        Assert.Null(effect.GetSourceAt(1));
        Assert.Null(effect.GetSourceAt(2));
        Assert.Null(effect.GetSourceAt(3));
        Assert.Same(src, effect.GetSourceAt(4));
    }

    [Fact]
    public void Visual_BulkAttach_IsFastAndPreservesViewOrderAndZIndex_AndDialogCloseIsIdempotent()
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
                    _ = win.Native;
                    _ = win.CompositionDevice;

                    var stack = new Stack();
                    win.Children.Add(stack);

                    var sw = Stopwatch.StartNew();
                    const int count = 500;
                    for (var i = 0; i < count; i++)
                    {
                        stack.Children.Add(new Border());
                    }
                    sw.Stop();

                    // Previously O(N^3) took many seconds for 500 attached children; O(N) should be well under 2s
                    Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), $"Adding {count} children took too long: {sw.Elapsed}");

                    // Verify ViewOrder is lazily computed and strictly ascending
                    var firstOrder = stack.Children[0].ViewOrder;
                    Assert.True(firstOrder > stack.ViewOrder);
                    for (var i = 1; i < count; i++)
                    {
                        Assert.Equal(firstOrder + i, stack.Children[i].ViewOrder);
                    }

                    // Verify explicit ZIndex places item after lower ZIndex
                    var low = new Border { ZIndex = -10 };
                    var high = new Border { ZIndex = 100 };
                    stack.Children.Add(high);
                    stack.Children.Add(low);
                    Assert.True(low.ViewOrder < high.ViewOrder);

                    // Verify Dialog.Close(false) is idempotent (only raises Closed once)
                    var dlg = new DialogBox();
                    var closedCount = 0;
                    dlg.Closed += (s, e) => closedCount++;
                    win.Children.Add(dlg);
                    dlg.Close(animate: false);
                    dlg.Close(animate: false);
                    Assert.Equal(1, closedCount);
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
    public void Grid_StretchAutoColumns_AndGridSplitterDrag_PreserveOuterColumns()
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
                    win.ResizeClient(804, 400);
                    _ = win.Native;
                    _ = win.CompositionDevice;

                    var grid = new Grid();
                    win.Children.Add(grid);
                    grid.Columns.Add(new GridColumn());
                    grid.Columns.Add(new GridColumn());
                    grid.Columns.Add(new GridColumn());
                    grid.Columns.Add(new GridColumn());
                    grid.Rows.Add(new GridRow());

                    var splitter = new GridSplitter();
                    grid.Children.Add(splitter);
                    Grid.SetColumn(splitter, 2);

                    for (var row = 0; row < grid.Rows.Count; row++)
                    {
                        grid.Rows[row].Size = float.NaN;
                        for (var col = 0; col < grid.Columns.Count; col++)
                        {
                            if (col == 2)
                                continue;

                            grid.Columns[col].Size = float.NaN;
                            var cell = new TextBox { Text = $"Cell {row},{col}", Padding = 5 };
                            grid.Children.Add(cell);
                            Grid.SetColumn(cell, col);
                            Grid.SetRow(cell, row);
                        }
                    }

                    Pump(50);

                    var splitterWidth = grid.Columns[2].DesiredSize!.Value;
                    var totalWidth = grid.ArrangedRect.Width;
                    Assert.True(totalWidth >= 700f, $"Grid should stretch to container width, got {totalWidth}");
                    var expectedColWidth = (totalWidth - splitterWidth) / 4f;
                    Assert.Equal(expectedColWidth, grid.Columns[0].DesiredSize!.Value, precision: 0);
                    Assert.Equal(expectedColWidth, grid.Columns[1].DesiredSize!.Value, precision: 0);
                    Assert.Equal(expectedColWidth, grid.Columns[3].DesiredSize!.Value, precision: 0);
                    Assert.Equal(expectedColWidth, grid.Columns[4].DesiredSize!.Value, precision: 0);

                    // Simulate dragging the splitter 40px to the right across multiple mouse moves
                    const uint WM_LBUTTONDOWN = 0x0201;
                    const uint WM_LBUTTONUP = 0x0202;
                    const uint WM_MOUSEMOVE = 0x0200;
                    const nuint MK_LBUTTON = 0x0001;

                    var sBounds = splitter.AbsoluteRenderBounds;
                    var sx = (int)(sBounds.left + sBounds.Width / 2);
                    var sy = (int)(sBounds.top + sBounds.Height / 2);
                    WiceCommons.SendMessageW(win.Handle, WM_LBUTTONDOWN, new WPARAM { Value = MK_LBUTTON }, MakeLParam(sx, sy));
                    for (var step = 1; step <= 4; step++)
                    {
                        WiceCommons.SendMessageW(win.Handle, WM_MOUSEMOVE, new WPARAM { Value = MK_LBUTTON }, MakeLParam(sx + step * 10, sy));
                        Pump(20);
                    }
                    WiceCommons.SendMessageW(win.Handle, WM_LBUTTONUP, WPARAM.Null, MakeLParam(sx + 40, sy));
                    Pump(50);

                    // Outer columns (0 and 4) must remain unchanged; inner columns (1 and 3) adjust by +/-40
                    Assert.InRange(grid.Columns[0].DesiredSize!.Value, expectedColWidth - 2f, expectedColWidth + 2f);
                    Assert.InRange(grid.Columns[4].DesiredSize!.Value, expectedColWidth - 2f, expectedColWidth + 2f);
                    Assert.InRange(grid.Columns[1].DesiredSize!.Value, expectedColWidth + 35f, expectedColWidth + 45f);
                    Assert.InRange(grid.Columns[3].DesiredSize!.Value, expectedColWidth - 45f, expectedColWidth - 35f);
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
    public void Tabs_ClickingPlusTabIcon_FiresSelectedButtonClickAndAddsTab()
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
                    win.ResizeClient(800, 600);
                    _ = win.Native;
                    _ = win.CompositionDevice;

                    var tabs = new Tabs { VerticalAlignment = Alignment.Near };
                    win.Children.Add(tabs);

                    TabPage? plusPage = null;
                    void AddTab()
                    {
                        var page = new TabPage();
                        var idx = plusPage != null ? plusPage.Index : tabs.Pages.Count;
                        if (plusPage != null)
                        {
                            tabs.Pages.Insert(idx, page);
                            page.Header.IsSelected = true;
                        }
                        else
                        {
                            tabs.Pages.Add(page);
                        }
                        page.Header.Text.Text = "Page " + idx;
                        page.Content = new TextBox { Text = "Content " + idx };
                    }

                    AddTab();
                    AddTab();

                    plusPage = new TabPage();
                    tabs.Pages.Add(plusPage);
                    plusPage.Header.AutoSelect = false;
                    plusPage.Header.Icon.Text = "\uE710"; // MDL2GlyphResource.Add
                    plusPage.Header.Text.Text = string.Empty;
                    plusPage.Header.SelectedButtonClick += (s, e) => AddTab();

                    Assert.Equal(3, tabs.Pages.Count);
                    Assert.False(plusPage.Header.Icon.IsEnabled);

                    Pump(50);

                    var iconBounds = plusPage.Header.Icon.AbsoluteRenderBounds;
                    Assert.True(iconBounds.Width > 0 && iconBounds.Height > 0, $"Icon bounds were empty: {iconBounds}");

                    var cx = (int)(iconBounds.left + iconBounds.Width / 2);
                    var cy = (int)(iconBounds.top + iconBounds.Height / 2);

                    const uint WM_LBUTTONDOWN = 0x0201;
                    const uint WM_LBUTTONUP = 0x0202;
                    const nuint MK_LBUTTON = 0x0001;
                    WiceCommons.SendMessageW(win.Handle, WM_LBUTTONDOWN, new WPARAM { Value = MK_LBUTTON }, MakeLParam(cx, cy));
                    WiceCommons.SendMessageW(win.Handle, WM_LBUTTONUP, WPARAM.Null, MakeLParam(cx, cy));
                    Pump(50);

                    Assert.Equal(4, tabs.Pages.Count);
                    Assert.Equal("Page 2", tabs.Pages[2].Header.Text.Text);
                    Assert.Same(plusPage, tabs.Pages[3]);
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

    private static LPARAM MakeLParam(int x, int y) => new() { Value = (nint)((y << 16) | (x & 0xFFFF)) };

    [Fact]
    public void RenderVisual_ReusesGpuSurfaceAndSkipsRedrawOnScroll_WhilePlainBorderKeepsColorBrush()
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
                    win.ResizeClient(600, 300);
                    _ = win.Native;
                    _ = win.CompositionDevice;

                    var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
                    win.Children.Add(sv);

                    var stack = new Stack { LastChildFill = false };
                    sv.Child = stack;

                    var rv = new CountingRenderVisual { Width = 200, Height = 100, BackgroundColor = D3DCOLORVALUE.LightBlue };
                    var tb = new TextBox { Text = "Hello Wice Performance", Width = 300, Height = 40 };
                    var plainBorder = new Border { Width = 200, Height = 40 };
                    var strokedBorder = new Border { Width = 200, Height = 40, BorderThickness = 2, BorderBrush = new SolidColorBrush(D3DCOLORVALUE.DarkGray) };
                    var spacer = new Border { Width = 200, Height = 800 };

                    stack.Children.Add(rv);
                    stack.Children.Add(tb);
                    stack.Children.Add(plainBorder);
                    stack.Children.Add(strokedBorder);
                    stack.Children.Add(spacer);

                    plainBorder.RenderBrush = win.Compositor!.CreateColorBrush(D3DCOLORVALUE.Orange.ToColor());

                    Pump(60);

                    Assert.Equal(1, rv.RenderCoreCount);
                    var rvSprite = Assert.IsType<Comp.SpriteVisual>(rv.CompositionVisual);
                    var rvBrush1 = Assert.IsType<Comp.CompositionSurfaceBrush>(rvSprite.Brush);
                    var rvSurface1 = Assert.IsType<Comp.CompositionDrawingSurface>(rvBrush1.Surface);

                    var tbSprite = Assert.IsType<Comp.SpriteVisual>(tb.CompositionVisual);
                    var tbBrush1 = Assert.IsType<Comp.CompositionSurfaceBrush>(tbSprite.Brush);
                    var tbSurface1 = Assert.IsType<Comp.CompositionDrawingSurface>(tbBrush1.Surface);

                    var plainSprite = Assert.IsType<Comp.SpriteVisual>(plainBorder.CompositionVisual);
                    Assert.IsType<Comp.CompositionColorBrush>(plainSprite.Brush);

                    // Scroll multiple times: D2D surfaces must NOT redraw and brushes/surfaces must be preserved
                    sv.VerticalOffset = 40;
                    Pump(40);
                    sv.VerticalOffset = 80;
                    Pump(40);

                    Assert.Equal(1, rv.RenderCoreCount);
                    Assert.Same(rvBrush1, rvSprite.Brush);
                    Assert.Same(rvSurface1, ((Comp.CompositionSurfaceBrush)rvSprite.Brush!).Surface);
                    Assert.Same(tbBrush1, tbSprite.Brush);
                    Assert.Same(tbSurface1, ((Comp.CompositionSurfaceBrush)tbSprite.Brush!).Surface);
                    Assert.IsType<Comp.CompositionColorBrush>(plainSprite.Brush);

                    // Explicit Render invalidation: must redraw, AND reuse the exact same GPU surface & brush
                    rv.Invalidate(VisualPropertyInvalidateModes.Render);
                    Pump(40);
                    Assert.Equal(2, rv.RenderCoreCount);
                    Assert.Same(rvBrush1, rvSprite.Brush);
                    Assert.Same(rvSurface1, ((Comp.CompositionSurfaceBrush)rvSprite.Brush!).Surface);

                    // Size change: must redraw and resize the same GPU surface in-place
                    rv.Width = 250;
                    Pump(40);
                    Assert.Equal(3, rv.RenderCoreCount);
                    Assert.Same(rvBrush1, rvSprite.Brush);
                    Assert.Same(rvSurface1, ((Comp.CompositionSurfaceBrush)rvSprite.Brush!).Surface);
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
    public void Visual_CachedHotProperties_StaySynchronizedWithConversionAndReset()
    {
        var v = new PropertyResetVisual();
        Assert.True(float.IsNaN(v.Width));
        Assert.True(v.IsVisible);
        Assert.Equal(Alignment.Stretch, v.HorizontalAlignment);

        v.Width = 123f;
        Assert.Equal(123f, v.Width);

        // Negative width is rejected by ValidateWidthOrHeight and cached _width stays untouched
        Assert.Throws<ArgumentOutOfRangeException>(() => v.Width = -10f);
        Assert.Equal(123f, v.Width);

        v.Width = 50f;
        Assert.Equal(50f, v.Width);
        v.ResetWidth();
        Assert.True(float.IsNaN(v.Width));

        v.Margin = D2D_RECT_F.Thickness(4, 8, 12, 16);
        Assert.Equal(D2D_RECT_F.Thickness(4, 8, 12, 16), v.Margin);
        v.ResetMargin();
        Assert.Equal(new D2D_RECT_F(), v.Margin);

        v.IsVisible = false;
        Assert.False(v.IsVisible);
        v.ResetIsVisible();
        Assert.True(v.IsVisible);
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
