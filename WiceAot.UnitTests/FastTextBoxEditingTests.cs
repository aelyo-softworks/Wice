using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Text;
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
public class FastTextBoxEditingTests(ITestOutputHelper output)
{
    [Fact]
    public void Gallery_FastTextBoxPage_ScrollAndResizePerformance()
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
                    win.ResizeClient(1300, 800);
                    Pump(150);

                    var textHeader = win.AllChildren.OfType<SymbolHeader>().First(h => h.Data is TextPage);
                    textHeader.IsSelected = true;
                    Pump(80);

                    var textPage = (TextPage)textHeader.Data!;
                    var ftbSampleBtn = textPage.AllChildren.OfType<SampleButton>().First(b => b.AllChildren.OfType<TextBox>().Any(t => t.Text == "FastTextBox"));
                    var btnRect = ftbSampleBtn.AbsoluteRenderBounds;
                    ClickAt(win, (int)(btnRect.left + btnRect.Width / 2), (int)(btnRect.top + btnRect.Height / 2));
                    Pump(200);

                    var sampleListVisual = win.AllChildren.OfType<SampleListVisual>().First();
                    var outerSv = sampleListVisual.AllChildren.OfType<ScrollViewer>().First();
                    var ftbs = sampleListVisual.AllChildren.OfType<FastTextBox>().ToList();
                    foreach (var f in ftbs)
                    {
                        WaitUntilReady(f);
                    }
                    Pump(100);

                    var roFtb = ftbs.Single(f => !f.IsEditable);
                    var editFtb = ftbs.Single(f => f.IsEditable);
                    output.WriteLine($"BEFORE SCROLL: roFtb.CV.Size={roFtb.CompositionVisual?.Size}, editFtb.CV.Size={editFtb.CompositionVisual?.Size}, editFtb.ParentsClip={editFtb.ParentsAbsoluteClipRect}");
                    Assert.True(roFtb.CompositionVisual!.Size.Y <= 400f, $"Expected roFtb surface height clamped to viewport, got {roFtb.CompositionVisual.Size.Y}");
                    Assert.True(editFtb.CompositionVisual!.Size.Y <= 400f, $"Expected editFtb surface height clamped to viewport even when off-screen, got {editFtb.CompositionVisual.Size.Y}");

                    // Scroll down step-by-step from 0 to max to expose editFtb.
                    var maxScroll = outerSv.VerticalMaxOffset;
                    var maxStepMs = 0.0;
                    var totalScrollMs = 0.0;
                    var worstStepOffset = 0f;
                    for (var i = 1; i <= 25; i++)
                    {
                        var off = maxScroll * i / 25f;
                        var sw = Stopwatch.StartNew();
                        outerSv.VerticalOffset = off;
                        PumpUntilIdle();
                        sw.Stop();
                        var ms = sw.Elapsed.TotalMilliseconds;
                        totalScrollMs += ms;
                        if (ms > maxStepMs)
                        {
                            maxStepMs = ms;
                            worstStepOffset = off;
                        }
                    }
                    output.WriteLine($"SCROLL (25 steps): total={totalScrollMs:F1}ms, maxStep={maxStepMs:F1}ms at offset={worstStepOffset:F0}, roFtb.CV.Size={roFtb.CompositionVisual?.Size}, editFtb.CV.Size={editFtb.CompositionVisual?.Size}");
                    Assert.True(roFtb.CompositionVisual!.Size.Y <= 400f, $"Expected roFtb surface height still clamped when scrolled off-screen, got {roFtb.CompositionVisual.Size.Y}");
                    Assert.True(editFtb.CompositionVisual!.Size.Y <= 400f, $"Expected editFtb surface height clamped after scroll, got {editFtb.CompositionVisual.Size.Y}");

                    // Resize app width across 20 steps.
                    var maxResizeMs = 0.0;
                    var totalResizeMs = 0.0;
                    for (var i = 0; i < 20; i++)
                    {
                        var w = 1300 - i * 20;
                        var sw = Stopwatch.StartNew();
                        win.ResizeClient(w, 800);
                        PumpUntilIdle();
                        sw.Stop();
                        var ms = sw.Elapsed.TotalMilliseconds;
                        totalResizeMs += ms;
                        if (ms > maxResizeMs)
                        {
                            maxResizeMs = ms;
                        }
                    }
                    output.WriteLine($"RESIZE (20 steps): total={totalResizeMs:F1}ms, avg={totalResizeMs / 20.0:F1}ms, max={maxResizeMs:F1}ms");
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
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "FTB perf test timed out.");

        Application.ExitAllOnLastWindowRemoved = originalExitAll;
        Application.ShowFatalErrorsOnUnhandledException = originalShowFatal;
        if (failure != null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    private static void PumpUntilIdle()
    {
        for (var i = 0; i < 200; i++)
        {
            var count = 0;
            while (WiceCommons.PeekMessageW(out var msg, HWND.Null, 0, 0, PEEK_MESSAGE_REMOVE_TYPE.PM_REMOVE).Value != 0)
            {
                WiceCommons.TranslateMessage(msg);
                WiceCommons.DispatchMessageW(msg);
                count++;
            }
            if (count == 0)
                break;
        }
    }

    [Fact]
    public void Gallery_HomeCursorAndFastTextBoxButtonsCursor_AreCorrect()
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

                    // 1. Home page RichTextBox must not be stuck on Cursor.Wait.
                    var homeRtb = win.AllChildren.OfType<RichTextBox>().First();
                    output.WriteLine($"HomePage RichTextBox.Cursor = {homeRtb.Cursor}");
                    Assert.NotEqual(DirectN.Extensions.Utilities.Cursor.Wait, homeRtb.Cursor);

                    // 2. Navigate to Text -> FastTextBox -> EditableFastTextBoxSample.
                    var textHeader = win.AllChildren.OfType<SymbolHeader>().First(h => h.Data is TextPage);
                    textHeader.IsSelected = true;
                    Pump(80);

                    var textPage = (TextPage)textHeader.Data!;
                    var ftbSampleBtn = textPage.AllChildren.OfType<SampleButton>().First(b => b.AllChildren.OfType<TextBox>().Any(t => t.Text == "FastTextBox"));
                    var btnRect = ftbSampleBtn.AbsoluteRenderBounds;
                    ClickAt(win, (int)(btnRect.left + btnRect.Width / 2), (int)(btnRect.top + btnRect.Height / 2));
                    Pump(150);

                    var sampleListVisual = win.AllChildren.OfType<SampleListVisual>().First();
                    var outerSv = sampleListVisual.AllChildren.OfType<ScrollViewer>().First();
                    var ftbs = sampleListVisual.AllChildren.OfType<FastTextBox>().ToList();
                    var editFtb = ftbs.Single(f => f.IsEditable);
                    WaitUntilReady(editFtb);

                    // Scroll outer page so EditableFastTextBoxSample (toolbar + FastTextBox) is visible on screen.
                    var undoBtn = sampleListVisual.AllChildren.OfType<Wice.Button>().First(b => b.Text.Text == "Undo");
                    var redoBtn = sampleListVisual.AllChildren.OfType<Wice.Button>().First(b => b.Text.Text == "Redo");
                    var innerSv = (ScrollViewer)editFtb.Parent!.Parent!;

                    outerSv.VerticalOffset = Math.Max(0, Math.Min(outerSv.VerticalMaxOffset, outerSv.VerticalMaxOffset - 250));
                    Pump(120);
                    output.WriteLine($"outerSv offset={outerSv.VerticalOffset}/{outerSv.VerticalMaxOffset}, undo={undoBtn.AbsoluteRenderBounds}, innerSv={innerSv.Viewer.AbsoluteRenderBounds}, editFtb={editFtb.AbsoluteRenderBounds}");
                    Assert.True(undoBtn.AbsoluteRenderBounds.top > 0 && undoBtn.AbsoluteRenderBounds.bottom < 900, $"Expected Undo button on screen, got {undoBtn.AbsoluteRenderBounds}");

                    // Hover and click into editable FastTextBox, type some characters, then hover Undo/Redo.
                    var svBounds = innerSv.Viewer.AbsoluteRenderBounds;
                    var ftbClickX = (int)(svBounds.left + 40);
                    var ftbClickY = (int)(svBounds.top + 20);
                    WiceCommons.SendMessageW(win.Handle, MessageDecoder.WM_MOUSEMOVE, WPARAM.Null, new LPARAM { Value = (nint)((ftbClickY << 16) | (ftbClickX & 0xFFFF)) });
                    Pump(30);
                    ClickAt(win, ftbClickX, ftbClickY);
                    Pump(60);
                    SendText(win, "Hello!");
                    Pump(60);
                    output.WriteLine($"After typing: undo={undoBtn.AbsoluteRenderBounds}, editFtb={editFtb.AbsoluteRenderBounds}, editFtb.Cursor={editFtb.Cursor}, captured={WiceWindow.IsMouseCaptured()}");

                    checkButtonCursor("Undo (unscrolled)", undoBtn);
                    checkButtonCursor("Redo (unscrolled)", redoBtn);

                    // Now scroll inner FastTextBox down, type, and hover Undo/Redo.
                    editFtb.SetCaretPosition(500, 0);
                    Pump(80);
                    SendText(win, "More!");
                    Pump(60);
                    output.WriteLine($"After scrolling+typing: innerSv.VOffset={innerSv.VerticalOffset}, undo={undoBtn.AbsoluteRenderBounds}, editFtb={editFtb.AbsoluteRenderBounds}, editFtb.Cursor={editFtb.Cursor}");

                    checkButtonCursor("Undo (scrolled)", undoBtn);
                    checkButtonCursor("Redo (scrolled)", redoBtn);

                    // 3. When window is wide, FastTextBox fills the viewport width right up to the scrollbar.
                    output.WriteLine($"DIAG: editFtb.Parent={editFtb.Parent?.GetType().Name}, gp={editFtb.Parent?.Parent?.GetType().Name}, viewerAR={innerSv.Viewer.ArrangedRect}, ftbWidth={editFtb.Width}, ftbDesired={editFtb.DesiredSize}, ftbAR={editFtb.ArrangedRect}, ftbARB={editFtb.AbsoluteRenderBounds}");

                    // clicking empty white area inside viewer to the right of text focuses editFtb.
                    if (innerSv.Viewer.AbsoluteRenderBounds.Width > editFtb.AbsoluteRenderBounds.Width + 20)
                    {
                        undoBtn.Focus();
                        Pump(30);
                        var rightClickX = (int)(innerSv.Viewer.AbsoluteRenderBounds.right - 10);
                        var rightClickY = (int)(innerSv.Viewer.AbsoluteRenderBounds.top + 20);
                        ClickAt(win, rightClickX, rightClickY);
                        Pump(50);
                        Assert.True(editFtb.IsFocused, "Clicking empty white area inside FastTextBox ScrollViewer should focus FastTextBox.");
                    }

                    // 4. Shrinking the window keeps the FastTextBox vertical scrollbar visible inside the window.
                    win.ResizeClient(750, 800);
                    Pump(120);
                    var vsbBounds = innerSv.VerticalScrollBar.AbsoluteRenderBounds;
                    Assert.True(vsbBounds.Width > 0 && vsbBounds.right <= win.ClientRect.Width,
                        $"Expected FastTextBox vertical scrollbar inside narrow window [0..{win.ClientRect.Width}], got {vsbBounds}");

                    // 5. Scrolling all the way to the bottom renders the very last line (even with emojis) fully inside the viewport.
                    outerSv.VerticalOffset = Math.Min(outerSv.VerticalMaxOffset, outerSv.VerticalOffset + 200);
                    Pump(80);
                    editFtb.SetCaretPosition(editFtb.LineCount - 1, editFtb.GetLineText(editFtb.LineCount - 1).Length);
                    editFtb.InsertText(Environment.NewLine + "These are colored emoji: \ud83d\ude0d \ud83d\udc78 \ud83d\udc6a");
                    Pump(80);
                    innerSv.VerticalOffset = innerSv.VerticalMaxOffset;
                    editFtb.Focus();
                    editFtb.SetCaretPosition(editFtb.LineCount - 1, 0);
                    Pump(80);

                    var caret = win.Caret;
                    Assert.NotNull(caret);
                    output.WriteLine($"LASTLINE: caret.IsVisible={caret!.IsVisible}, caret.IsShown={caret.IsShown}, loc={caret.Location}, h={caret.Height}, viewerARB={innerSv.Viewer.AbsoluteRenderBounds}, topLine={editFtb.CurrentLineNumber}, caretLine={editFtb.CaretLine}, lineCount={editFtb.LineCount}, vOffset={innerSv.VerticalOffset}/{innerSv.VerticalMaxOffset}");
                    Assert.True(caret.IsVisible, "Expected caret on the very last line to be visible.");
                    var caretBottom = caret.Location.y + caret.Height;
                    var viewerBottom = innerSv.Viewer.AbsoluteRenderBounds.bottom;
                    Assert.True(caretBottom <= viewerBottom + 0.5f,
                        $"Expected last line caret bottom ({caretBottom}) <= viewer bottom ({viewerBottom}) so last line is not clipped.");

                    // 6. Partially scrolling the caret line past the bottom clips the caret so it never draws over the horizontal scrollbar.
                    innerSv.VerticalOffset = Math.Max(0, innerSv.VerticalMaxOffset - 10);
                    Pump(80);
                    if (caret.IsVisible)
                    {
                        Assert.True(caret.Location.y + caret.Height <= innerSv.Viewer.AbsoluteRenderBounds.bottom + 0.5f,
                            $"Expected clipped caret bottom ({caret.Location.y + caret.Height}) <= viewer bottom ({innerSv.Viewer.AbsoluteRenderBounds.bottom})");
                    }

                    void checkButtonCursor(string label, Wice.Button btn)
                    {
                        var b = btn.AbsoluteRenderBounds;
                        var cx = b.left + b.Width / 2;
                        var cy = b.top + b.Height / 2;
                        var lParam = new LPARAM { Value = (nint)(((int)cy << 16) | ((int)cx & 0xFFFF)) };
                        WiceCommons.SendMessageW(win.Handle, MessageDecoder.WM_MOUSEMOVE, WPARAM.Null, lParam);
                        Pump(30);

                        var stack = win.GetIntersectingVisuals(D2D_RECT_F.Sized(cx, cy, 1, 1));
                        output.WriteLine($"[{label}] point=({cx:F0},{cy:F0}) stack top 6: " +
                            string.Join(" | ", stack.Take(6).Select(v => $"{v.GetType().Name}(cursor={v.Cursor},vo={v.ViewOrder})")));

                        Assert.DoesNotContain(stack, v => v is FastTextBox);
                        var firstWithCursor = stack.FirstOrDefault(v => win.CanReceiveInput(v) && v.Cursor != null);
                        output.WriteLine($"[{label}] first visual with cursor = {firstWithCursor?.GetType().Name} -> {firstWithCursor?.Cursor}");
                        Assert.Equal(DirectN.Extensions.Utilities.Cursor.Hand, firstWithCursor?.Cursor);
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
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "Cursor test timed out.");

        Application.ExitAllOnLastWindowRemoved = originalExitAll;
        Application.ShowFatalErrorsOnUnhandledException = originalShowFatal;
        if (failure != null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    [Fact]
    public void FastTextBox_VirtualizedEditing_TypingNavigationSelectionAndUndoRedo_WorksOnLargeDocument()
    {
        RunOnStaWindow(900, 500, win =>
        {
            var sv = new ScrollViewer
            {
                Width = 700,
                Height = 320,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            win.Children.Add(sv);

            var ftb = new FastTextBox
            {
                IsEditable = true,
                AcceptsTab = true,
                AcceptsReturn = true,
                FontFamilyName = "Consolas",
                FallbackLineCountThreshold = 100,
                DeferredParsingLineCountThreshold = 10_000,
                Padding = 8
            };
            sv.Viewer.Child = ftb;

            const int initialLines = 15_000;
            ftb.Text = BuildLines(initialLines);
            WaitUntilReady(ftb);
            Pump(60);

            Assert.Equal(initialLines, ftb.LineCount);
            Assert.True(ftb.IsReady);

            // Jump deep into the document (line 10,000) and verify auto-scroll.
            ftb.Focus();
            ftb.SetCaretPosition(10_000, 0);
            Pump(60);

            Assert.Equal(10_000, ftb.CaretLine);
            Assert.Equal(0, ftb.CaretColumn);
            Assert.True(sv.VerticalOffset > 1000, $"Expected ScrollViewer to auto-scroll to line 10,000, got offset {sv.VerticalOffset}");

            // Type characters via WM_CHAR on line 10,000.
            var origLine = ftb.GetLineText(10_000);
            SendText(win, "ABC ");
            Pump(40);
            Assert.Equal("ABC " + origLine, ftb.GetLineText(10_000));
            Assert.Equal(10_000, ftb.CaretLine);
            Assert.Equal(4, ftb.CaretColumn);

            // Press Enter to split the line.
            SendKey(win, VIRTUAL_KEY.VK_RETURN);
            Pump(40);
            Assert.Equal(initialLines + 1, ftb.LineCount);
            Assert.Equal("ABC ", ftb.GetLineText(10_000));
            Assert.Equal(origLine, ftb.GetLineText(10_001));
            Assert.Equal(10_001, ftb.CaretLine);
            Assert.Equal(0, ftb.CaretColumn);

            // Press Backspace at column 0 to merge lines back together.
            SendKey(win, VIRTUAL_KEY.VK_BACK);
            Pump(40);
            Assert.Equal(initialLines, ftb.LineCount);
            Assert.Equal("ABC " + origLine, ftb.GetLineText(10_000));
            Assert.Equal(10_000, ftb.CaretLine);
            Assert.Equal(4, ftb.CaretColumn);

            // Select across two lines and replace with a single word.
            ftb.SetCaretPosition(10_000, 0);
            ftb.SetCaretPosition(10_001, 5, extendSelection: true);
            var selected = ftb.GetSelectionText();
            Assert.StartsWith("ABC " + origLine, selected);
            Assert.Contains(Environment.NewLine, selected);

            SendText(win, "REPLACED");
            Pump(40);
            Assert.Equal(initialLines - 1, ftb.LineCount);
            Assert.StartsWith("REPLACED", ftb.GetLineText(10_000));

            // Undo all the way back to the original untouched line 10,000 and verify Redo.
            Assert.True(ftb.CanUndo);
            while (ftb.Undo())
            {
            }

            Assert.Equal(initialLines, ftb.LineCount);
            Assert.Equal(origLine, ftb.GetLineText(10_000));
            Assert.True(ftb.CanRedo);

            while (ftb.Redo())
            {
            }

            Assert.Equal(initialLines - 1, ftb.LineCount);
            Assert.StartsWith("REPLACED", ftb.GetLineText(10_000));

            // Delete forward across line boundary.
            ftb.SetCaretPosition(500, ftb.GetLineText(500).Length);
            var line500 = ftb.GetLineText(500);
            var line501 = ftb.GetLineText(501);
            SendKey(win, VIRTUAL_KEY.VK_DELETE);
            Pump(30);
            Assert.Equal(line500 + line501, ftb.GetLineText(500));

            // Tab insertion when AcceptsTab is true.
            ftb.SetCaretPosition(500, 0);
            SendKey(win, VIRTUAL_KEY.VK_TAB);
            Pump(30);
            Assert.StartsWith("\t", ftb.GetLineText(500));
        });
    }

    [Fact]
    public void FastTextBox_MouseClickInScrolledViewport_HitsScrolledLine()
    {
        RunOnStaWindow(900, 500, win =>
        {
            var sv = new ScrollViewer
            {
                Width = 700,
                Height = 300
            };
            win.Children.Add(sv);

            var ftb = new FastTextBox
            {
                IsEditable = true,
                FontFamilyName = "Consolas",
                FallbackLineCountThreshold = 100,
                DeferredParsingLineCountThreshold = 20_000,
                Padding = 8
            };
            sv.Viewer.Child = ftb;
            ftb.Text = BuildLines(2_000);
            WaitUntilReady(ftb);
            Pump(60);

            var lineHeight = ftb.RenderMetrics.height;
            Assert.True(lineHeight > 0);

            // Scroll to around line 500 and click inside the viewport.
            sv.VerticalOffset = 500 * lineHeight;
            Pump(80);
            Assert.True(ftb.CurrentLineNumber >= 490 && ftb.CurrentLineNumber <= 510, $"Unexpected top line {ftb.CurrentLineNumber}");

            var viewerBounds = sv.Viewer.AbsoluteRenderBounds;
            var clickX = (int)(viewerBounds.left + 40);
            var clickY = (int)(viewerBounds.top + 8 + lineHeight * 2.5f);
            ClickAt(win, clickX, clickY);
            Pump(50);

            Assert.True(ftb.IsFocused);
            Assert.InRange(ftb.CaretLine, ftb.CurrentLineNumber + 1, ftb.CurrentLineNumber + 4);
            Assert.True(ftb.CaretColumn > 0);
        });
    }

    [Fact]
    public void FastTextBox_ReadOnlyByDefault_IgnoresEditsButAllowsSelection()
    {
        RunOnStaWindow(800, 400, win =>
        {
            var sv = new ScrollViewer { Width = 600, Height = 260 };
            win.Children.Add(sv);

            var ftb = new FastTextBox
            {
                IsFocusable = true,
                FallbackLineCountThreshold = 50,
                DeferredParsingLineCountThreshold = 10_000
            };
            sv.Viewer.Child = ftb;
            ftb.Text = BuildLines(200);
            WaitUntilReady(ftb);
            Pump(50);

            Assert.False(ftb.IsEditable);
            var line0 = ftb.GetLineText(0);

            ftb.Focus();
            ftb.SetCaretPosition(0, 0);
            SendText(win, "IGNORED");
            SendKey(win, VIRTUAL_KEY.VK_RETURN);
            SendKey(win, VIRTUAL_KEY.VK_BACK);
            Pump(40);

            Assert.Equal(200, ftb.LineCount);
            Assert.Equal(line0, ftb.GetLineText(0));

            // Selection still works in read-only mode.
            ftb.SetCaretPosition(0, 0);
            ftb.SetCaretPosition(0, 4, extendSelection: true);
            Assert.Equal(line0.Substring(0, 4), ftb.GetSelectionText());
        });
    }

    [Fact]
    public void FastTextBox_FallbackMode_SupportsEditing()
    {
        RunOnStaWindow(800, 400, win =>
        {
            var ftb = new FastTextBox
            {
                IsEditable = true,
                Width = 500,
                Height = 200,
                FallbackLineCountThreshold = 500
            };
            win.Children.Add(ftb);
            ftb.Text = "Hello world";
            Pump(80);

            ftb.Focus();
            ftb.Select(TextBoxSetSelection.Last);
            SendText(win, "!");
            Pump(40);

            Assert.Equal("Hello world!", ftb.Text);
        });
    }

    [Fact]
    public void FastTextBox_100EditsIn50000Lines_StaysFast()
    {
        RunOnStaWindow(900, 500, win =>
        {
            var sv = new ScrollViewer { Width = 700, Height = 300 };
            win.Children.Add(sv);

            var ftb = new FastTextBox
            {
                IsEditable = true,
                FallbackLineCountThreshold = 100,
                DeferredParsingLineCountThreshold = 60_000
            };
            sv.Viewer.Child = ftb;
            ftb.Text = BuildLines(50_000);
            WaitUntilReady(ftb);
            Pump(60);

            ftb.Focus();
            ftb.SetCaretPosition(25_000, 5);
            Pump(40);

            var sw = Stopwatch.StartNew();
            for (var i = 0; i < 100; i++)
            {
                ftb.InsertText("x");
            }
            sw.Stop();

            Assert.True(sw.ElapsedMilliseconds < 250, $"100 edits in 50,000 lines took {sw.ElapsedMilliseconds} ms (expected < 250 ms)");
            Assert.Contains(new string('x', 100), ftb.GetLineText(25_000));
        });
    }

    private static string BuildLines(int count)
    {
        var sb = new StringBuilder(count * 36);
        for (var i = 0; i < count; i++)
        {
            sb.Append("Line ");
            sb.Append(i.ToString("D5"));
            sb.Append(": sample text content");
            if (i + 1 < count)
            {
                sb.AppendLine();
            }
        }
        return sb.ToString();
    }

    private static void WaitUntilReady(FastTextBox ftb)
    {
        var sw = Stopwatch.StartNew();
        while ((!ftb.IsReady || ftb.IsLoading) && sw.ElapsedMilliseconds < 5000)
        {
            Pump(15);
        }
        Assert.True(ftb.IsReady && !ftb.IsLoading, "FastTextBox did not finish loading in time.");
    }

    private static void SendText(WiceWindow win, string text)
    {
        foreach (var ch in text)
        {
            WiceCommons.SendMessageW(win.Handle, MessageDecoder.WM_CHAR, new WPARAM { Value = ch }, new LPARAM { Value = 1 });
        }
    }

    private static void SendKey(WiceWindow win, VIRTUAL_KEY vk)
    {
        WiceCommons.SendMessageW(win.Handle, MessageDecoder.WM_KEYDOWN, new WPARAM { Value = (nuint)vk }, new LPARAM { Value = 1 });
        WiceCommons.SendMessageW(win.Handle, MessageDecoder.WM_KEYUP, new WPARAM { Value = (nuint)vk }, new LPARAM { Value = unchecked((nint)0xC0000001) });
    }

    private static void ClickAt(WiceWindow win, int x, int y)
    {
        var lParam = new LPARAM { Value = (nint)((y << 16) | (x & 0xFFFF)) };
        WiceCommons.SendMessageW(win.Handle, MessageDecoder.WM_LBUTTONDOWN, new WPARAM { Value = (nuint)MODIFIERKEYS_FLAGS.MK_LBUTTON }, lParam);
        WiceCommons.SendMessageW(win.Handle, MessageDecoder.WM_LBUTTONUP, WPARAM.Null, lParam);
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
                var win = new WiceWindow { Title = "FastTextBoxEditingTest" };
                try
                {
                    win.ResizeClient(width, height);
                    win.Show();
                    Pump(60);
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
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "FastTextBox editing UI test thread timed out.");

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
