using System.Diagnostics;
using System.Runtime.ExceptionServices;
using DirectN;
using DirectN.Extensions.Utilities;
using Wice;
using Wice.Interop;
using Wice.Samples.Gallery;
using Wice.Samples.Gallery.Pages;
using Wice.Samples.Gallery.Samples;
using Xunit;
using Xunit.Abstractions;
using Application = Wice.Application;
using WiceWindow = Wice.Window;

namespace WiceAot.UnitTests;

[Collection("UI Sequential")]
public class StateButtonClickTests(ITestOutputHelper output)
{
    [Fact]
    public void Gallery_StateButtonAndCheckBoxStateButton_ReactOnFirstClickWhenUnfocused()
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
                    Pump(120);

                    // Navigate to Input -> StateButton.
                    var inputHeader = win.AllChildren.OfType<SymbolHeader>().First(h => h.Data is InputPage);
                    inputHeader.IsSelected = true;
                    Pump(80);

                    var inputPage = (InputPage)inputHeader.Data!;
                    var sbPageBtn = inputPage.AllChildren.OfType<SampleButton>().First(b => b.AllChildren.OfType<TextBox>().Any(t => t.Text == "StateButton"));
                    var btnRect = sbPageBtn.AbsoluteRenderBounds;
                    ClickAt(win, (int)(btnRect.left + btnRect.Width / 2), (int)(btnRect.top + btnRect.Height / 2));
                    Pump(150);

                    var sampleListVisual = win.AllChildren.OfType<SampleListVisual>().First();
                    var outerSv = sampleListVisual.AllChildren.OfType<ScrollViewer>().First();
                    var stateButtons = sampleListVisual.AllChildren.OfType<StateButton>().ToList();
                    output.WriteLine($"Found {stateButtons.Count} StateButtons on StateButton page. outerSv max={outerSv.VerticalMaxOffset}");
                    Assert.True(stateButtons.Count >= 2);

                    // Test Sample 1 (SimpleStateButtonSample)
                    testStateButton("SimpleStateButton", stateButtons[0]);

                    // Scroll down so Sample 2 (CheckBoxStateButtonSample) is visible
                    outerSv.VerticalOffset = outerSv.VerticalMaxOffset;
                    Pump(120);
                    testStateButton("CheckBoxStateButton", stateButtons[1]);

                    void testStateButton(string name, StateButton sb)
                    {
                        var b = sb.AbsoluteRenderBounds;
                        var cx = (int)(b.left + b.Width / 2);
                        var cy = (int)(b.top + b.Height / 2);
                        var edgeX = (int)(b.left + 2);
                        var edgeY = (int)(b.top + 2);
                        var stackCenter = win.GetIntersectingVisuals(D2D_RECT_F.Sized(cx, cy, 1, 1));
                        var stackEdge = win.GetIntersectingVisuals(D2D_RECT_F.Sized(edgeX, edgeY, 1, 1));
                        output.WriteLine($"[{name}] (w={b.Width},h={b.Height}) val={sb.Value}, focused={sb.IsFocused}, child={sb.Child?.GetType().Name}({sb.Child?.AbsoluteRenderBounds}):");
                        output.WriteLine($"  center({cx},{cy}) stack: " + string.Join(" | ", stackCenter.Take(5).Select(v => $"{v.GetType().Name}(en={v.IsEnabled},foc={v.IsFocusable},vo={v.ViewOrder})")));
                        output.WriteLine($"  edge({edgeX},{edgeY})   stack: " + string.Join(" | ", stackEdge.Take(5).Select(v => $"{v.GetType().Name}(en={v.IsEnabled},foc={v.IsFocusable},vo={v.ViewOrder})")));

                        var val0 = sb.Value;
                        ClickAt(win, cx, cy);
                        Pump(80);
                        output.WriteLine($"  after center click 1 (unfocused): val={sb.Value}, focused={sb.IsFocused}, childBounds={sb.Child?.AbsoluteRenderBounds}");
                        Assert.NotEqual(val0, sb.Value);
                        Assert.True(sb.IsFocused, $"Expected {name} to become focused on first center click.");

                        var val1 = sb.Value;
                        var b2 = sb.AbsoluteRenderBounds;
                        ClickAt(win, (int)(b2.left + b2.Width / 2), (int)(b2.top + b2.Height / 2));
                        Pump(80);
                        output.WriteLine($"  after center click 2 (focused): val={sb.Value}, focused={sb.IsFocused}, childBounds={sb.Child?.AbsoluteRenderBounds}");
                        Assert.NotEqual(val1, sb.Value);
                        Assert.True(sb.IsFocused, $"Expected {name} to remain focused on second center click.");
                    }

                    // Also check CheckBox page!
                    win.ShowPage(inputPage);
                    Pump(80);
                    var cbPageBtn = inputPage.AllChildren.OfType<SampleButton>().First(b => b.AllChildren.OfType<TextBox>().Any(t => t.Text == "CheckBox"));
                    var cbBtnRect = cbPageBtn.AbsoluteRenderBounds;
                    ClickAt(win, (int)(cbBtnRect.left + cbBtnRect.Width / 2), (int)(cbBtnRect.top + cbBtnRect.Height / 2));
                    Pump(150);
                    var cbSampleList = win.AllChildren.OfType<SampleListVisual>().First();
                    foreach (var cb in cbSampleList.AllChildren.OfType<CheckBox>().Take(2))
                    {
                        var valBefore = cb.Value;
                        var b = cb.AbsoluteRenderBounds;
                        var cx = (int)(b.left + b.Width / 2);
                        var cy = (int)(b.top + b.Height / 2);
                        var stack = win.GetIntersectingVisuals(D2D_RECT_F.Sized(cx, cy, 1, 1));
                        output.WriteLine($"CheckBox before click: val={valBefore}, focused={cb.IsFocused}, stack=" +
                            string.Join(" | ", stack.Take(5).Select(v => $"{v.GetType().Name}(en={v.IsEnabled},vo={v.ViewOrder})")));
                        ClickAt(win, cx, cy);
                        Pump(80);
                        output.WriteLine($"CheckBox after 1st click: val={cb.Value}, focused={cb.IsFocused}");
                    }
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
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "StateButton test timed out.");

        Application.ExitAllOnLastWindowRemoved = originalExitAll;
        Application.ShowFatalErrorsOnUnhandledException = originalShowFatal;
        if (failure != null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    [Fact]
    public void Gallery_SliderValuePopup_ClosesOnFocusLossAndPageSwitch()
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
                    Pump(120);

                    // Navigate to Input -> Slider.
                    var inputHeader = win.AllChildren.OfType<SymbolHeader>().First(h => h.Data is InputPage);
                    inputHeader.IsSelected = true;
                    Pump(80);

                    var inputPage = (InputPage)inputHeader.Data!;
                    var sliderPageBtn = inputPage.AllChildren.OfType<SampleButton>().First(b => b.AllChildren.OfType<TextBox>().Any(t => t.Text == "Slider"));
                    var btnRect = sliderPageBtn.AbsoluteRenderBounds;
                    ClickAt(win, (int)(btnRect.left + btnRect.Width / 2), (int)(btnRect.top + btnRect.Height / 2));
                    Pump(150);

                    var sampleListVisual = win.AllChildren.OfType<SampleListVisual>().First();
                    var slider = sampleListVisual.AllChildren.OfType<Slider<int>>().First();

                    // Focus slider and nudge with Right arrow to show its value popup.
                    slider.Focus();
                    Pump(40);
                    WiceCommons.SendMessageW(win.Handle, MessageDecoder.WM_KEYDOWN, new WPARAM { Value = (nuint)VIRTUAL_KEY.VK_RIGHT }, new LPARAM { Value = 1 });
                    WiceCommons.SendMessageW(win.Handle, MessageDecoder.WM_KEYUP, new WPARAM { Value = (nuint)VIRTUAL_KEY.VK_RIGHT }, new LPARAM { Value = unchecked((nint)0xC0000001) });
                    Pump(80);

                    Assert.Contains(Application.AllWindows, w => w is PopupWindow);

                    // Losing focus must immediately close the value popup.
                    inputHeader.Focus();
                    Pump(80);
                    Assert.DoesNotContain(Application.AllWindows, w => w is PopupWindow);

                    // Show it again, then navigate back to Input while it is still open.
                    slider.Focus();
                    Pump(40);
                    WiceCommons.SendMessageW(win.Handle, MessageDecoder.WM_KEYDOWN, new WPARAM { Value = (nuint)VIRTUAL_KEY.VK_RIGHT }, new LPARAM { Value = 1 });
                    WiceCommons.SendMessageW(win.Handle, MessageDecoder.WM_KEYUP, new WPARAM { Value = (nuint)VIRTUAL_KEY.VK_RIGHT }, new LPARAM { Value = unchecked((nint)0xC0000001) });
                    Pump(80);
                    Assert.Contains(Application.AllWindows, w => w is PopupWindow);

                    win.ShowPage(inputPage);
                    Pump(100);
                    Assert.DoesNotContain(Application.AllWindows, w => w is PopupWindow);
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
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "Slider popup test timed out.");

        Application.ExitAllOnLastWindowRemoved = originalExitAll;
        Application.ShowFatalErrorsOnUnhandledException = originalShowFatal;
        if (failure != null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    [Fact]
    public void Gallery_ListBoxSecondSample_RespondsToMouseAndKeyboard()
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
                    win.ResizeClient(1400, 1000);
                    Pump(120);

                    // navigate to Collections -> ListBox.
                    var collectionsHeader = win.AllChildren.OfType<SymbolHeader>().First(h => h.Data is CollectionsPage);
                    collectionsHeader.IsSelected = true;
                    Pump(80);

                    var collectionsPage = (CollectionsPage)collectionsHeader.Data!;
                    var listBoxBtn = collectionsPage.AllChildren.OfType<SampleButton>().First(b => b.AllChildren.OfType<TextBox>().Any(t => t.Text == "ListBox"));
                    var btnRect = listBoxBtn.AbsoluteRenderBounds;
                    ClickAt(win, (int)(btnRect.left + btnRect.Width / 2), (int)(btnRect.top + btnRect.Height / 2));
                    Pump(150);

                    var sampleListVisual = win.AllChildren.OfType<SampleListVisual>().First();
                    var listBoxes = sampleListVisual.AllChildren.OfType<ListBox>().ToArray();
                    Assert.True(listBoxes.Length >= 2, $"Expected at least 2 ListBox samples, found {listBoxes.Length}");

                    var lb1 = listBoxes[0];
                    var lb2 = listBoxes[1];
                    var lb2Items = lb2.Items.ToArray();
                    Assert.Equal(3, lb2Items.Length);

                    // scroll lb2 into view inside the outer gallery ScrollViewer if needed.
                    var outerSv = sampleListVisual.AllChildren.OfType<ScrollViewer>().First();
                    if (lb2.AbsoluteRenderBounds.bottom > outerSv.AbsoluteRenderBounds.bottom - 20)
                    {
                        outerSv.VerticalOffset = Math.Min(outerSv.VerticalMaxOffset, lb2.AbsoluteRenderBounds.top - outerSv.AbsoluteRenderBounds.top);
                        Pump(80);
                    }

                    // first click an item in lb1 so lb1 initially owns focus.
                    var lb1Item0Rect = lb1.Items.First().AbsoluteRenderBounds;
                    if (lb1Item0Rect.top >= outerSv.AbsoluteRenderBounds.top && lb1Item0Rect.bottom <= outerSv.AbsoluteRenderBounds.bottom)
                    {
                        ClickAt(win, (int)(lb1Item0Rect.left + lb1Item0Rect.Width / 2), (int)(lb1Item0Rect.top + lb1Item0Rect.Height / 2));
                        Pump(50);
                        Assert.True(lb1.IsFocusedOrAnyChildrenFocused);
                    }

                    // click item 0 ("blue") in lb2: must select it and move focus to lb2.
                    var item0Rect = lb2Items[0].AbsoluteRenderBounds;
                    ClickAt(win, (int)(item0Rect.left + item0Rect.Width / 2), (int)(item0Rect.top + item0Rect.Height / 2));
                    Pump(60);

                    Assert.Same(lb2Items[0], lb2.SelectedItem);
                    Assert.True(lb2.IsFocusedOrAnyChildrenFocused, "Clicking an item in the 2nd ListBox must focus it.");
                    Assert.False(lb1.IsFocusedOrAnyChildrenFocused, "Focus must leave the 1st ListBox.");

                    // press Down: must advance inside lb2 (not be stolen by lb1).
                    SendKey(win, VIRTUAL_KEY.VK_DOWN);
                    Pump(50);
                    Assert.Same(lb2Items[1], lb2.SelectedItem);
                    Assert.True(lb2Items[1].IsFocusedOrAnyChildrenFocused);
                    Assert.False(lb1.IsFocusedOrAnyChildrenFocused);

                    // press End: must move to last item ("red").
                    SendKey(win, VIRTUAL_KEY.VK_END);
                    Pump(50);
                    Assert.Same(lb2Items[2], lb2.SelectedItem);
                    Assert.True(lb2Items[2].IsFocusedOrAnyChildrenFocused);

                    // press Up: must move back to item 1 ("white").
                    SendKey(win, VIRTUAL_KEY.VK_UP);
                    Pump(50);
                    Assert.Same(lb2Items[1], lb2.SelectedItem);
                    Assert.True(lb2Items[1].IsFocusedOrAnyChildrenFocused);

                    // press Space: must toggle selection of focused item in lb2.
                    SendKey(win, VIRTUAL_KEY.VK_SPACE);
                    Pump(50);
                    Assert.Null(lb2.SelectedItem);

                    SendKey(win, VIRTUAL_KEY.VK_SPACE);
                    Pump(50);
                    Assert.Same(lb2Items[1], lb2.SelectedItem);

                    // press Home: must move back to item 0 ("blue").
                    SendKey(win, VIRTUAL_KEY.VK_HOME);
                    Pump(50);
                    Assert.Same(lb2Items[0], lb2.SelectedItem);
                    Assert.True(lb2Items[0].IsFocusedOrAnyChildrenFocused);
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
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "ListBox 2nd sample test timed out.");

        Application.ExitAllOnLastWindowRemoved = originalExitAll;
        Application.ShowFatalErrorsOnUnhandledException = originalShowFatal;
        if (failure != null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    private static void SendKey(WiceWindow win, VIRTUAL_KEY key)
    {
        WiceCommons.SendMessageW(win.Handle, MessageDecoder.WM_KEYDOWN, new WPARAM { Value = (nuint)key }, new LPARAM { Value = 1 });
        WiceCommons.SendMessageW(win.Handle, MessageDecoder.WM_KEYUP, new WPARAM { Value = (nuint)key }, new LPARAM { Value = unchecked((nint)0xC0000001) });
    }

    private static void ClickAt(WiceWindow win, int x, int y)
    {
        var lParam = new LPARAM { Value = (nint)((y << 16) | (x & 0xFFFF)) };
        WiceCommons.SendMessageW(win.Handle, MessageDecoder.WM_LBUTTONDOWN, new WPARAM { Value = (nuint)MODIFIERKEYS_FLAGS.MK_LBUTTON }, lParam);
        WiceCommons.SendMessageW(win.Handle, MessageDecoder.WM_LBUTTONUP, WPARAM.Null, lParam);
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
