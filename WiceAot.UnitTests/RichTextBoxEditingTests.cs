using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using DirectN;
using DirectN.Extensions;
using DirectN.Extensions.Com;
using Wice;
using Wice.Interop;
using Wice.Samples.Gallery;
using Wice.Samples.Gallery.Pages;
using Wice.Samples.Gallery.Samples;
using Xunit;
using Xunit.Abstractions;
using MessageDecoder = DirectN.Extensions.Utilities.MessageDecoder;
using TextHostOptions = DirectN.Extensions.Utilities.TextHostOptions;
using TextServicesGenerator = DirectN.Extensions.Utilities.TextServicesGenerator;

namespace WiceAot.UnitTests;

[Collection("UI Sequential")]
public class RichTextBoxEditingTests(ITestOutputHelper output)
{
    [Fact]
    public void RichTextBox_Editable_TypingDeletionUndoRedoAndAutoGrow_WorksAcrossGenerators()
    {
        RunOnStaWindowThread(app =>
        {
            var testedAny = false;

            foreach (var gen in new[] { TextServicesGenerator.Default, TextServicesGenerator.Office })
            {
                RichTextBox? rtb;
                try
                {
                    rtb = new RichTextBox(gen);
                }
                catch
                {
                    continue;
                }

                testedAny = true;
                var win = new Window();
                try
                {
                    win.ResizeClient(800, 500);
                    _ = win.Native;
                    _ = win.CompositionDevice;

                    SendDpiChanged(win, 96, 800, 500);
                    Pump(30);

                    var textChangedCount = 0;
                    var selectionChangedCount = 0;
                    rtb.IsEditable = true;
                    rtb.Options = TextHostOptions.Multiline | TextHostOptions.WordWrap;
                    rtb.FontSize = 11;
                    rtb.Padding = 10;
                    rtb.Width = 400;
                    rtb.TextChanged += (s, e) => textChangedCount++;
                    rtb.SelectionChanged += (s, e) => selectionChangedCount++;
                    Canvas.SetLeft(rtb, 20);
                    Canvas.SetTop(rtb, 30);

                    win.Children.Add(rtb);
                    Pump(50);

                    // click inside padded content area to focus and show caret.
                    var arr = rtb.AbsoluteRenderRect;
                    Assert.False(arr.IsInvalid);
                    var clickX = (int)(arr.left + 14);
                    var clickY = (int)(arr.top + 14);
                    SendLeftClick(win, clickX, clickY);
                    Pump(50);

                    Assert.True(rtb.IsFocused, $"[{gen}] RichTextBox should be focused after click.");
                    Assert.NotNull(win.Caret);
                    Assert.True(win.Caret.IsShown, $"[{gen}] Window caret should be shown when editable RichTextBox is focused.");

                    var caretStartX = win.Caret.Location.x;
                    var caretStartY = win.Caret.Location.y;
                    var caretHeight96 = win.Caret.Height;
                    Assert.True(caretStartX >= arr.left + 8 && caretStartX <= arr.left + 30, $"[{gen}] Caret X {caretStartX} out of expected padded bounds near {arr.left + 10}.");
                    Assert.True(caretStartY >= arr.top + 8 && caretStartY <= arr.top + 30, $"[{gen}] Caret Y {caretStartY} out of expected padded bounds near {arr.top + 10}.");
                    Assert.True(caretHeight96 >= 10, $"[{gen}] Caret height {caretHeight96} should reflect 11pt font.");

                    // type characters through real WM_CHAR messages.
                    SendText(win, "Hello");
                    Pump(50);

                    var plain1 = NormalizeText(rtb.Text);
                    Assert.Equal("Hello", plain1);
                    Assert.True(textChangedCount >= 5, $"[{gen}] TextChanged should fire on edits, got {textChangedCount}.");
                    Assert.True(win.Caret.Location.x > caretStartX + 10, $"[{gen}] Caret should advance right after typing.");

                    var singleLineHeight = rtb.DesiredSize.height;

                    // press Enter and type second line to verify multiline input and auto-grow.
                    SendKeyAndChar(win, VIRTUAL_KEY.VK_RETURN, '\r');
                    SendText(win, "World");
                    Pump(50);

                    var plain2 = NormalizeText(rtb.Text);
                    Assert.Equal("Hello\nWorld", plain2);
                    Assert.True(rtb.DesiredSize.height > singleLineHeight + 5, $"[{gen}] Desired height should grow after Enter ({singleLineHeight} -> {rtb.DesiredSize.height}).");

                    // press Backspace via full WM_KEYDOWN + WM_CHAR + WM_KEYUP to ensure single deletion.
                    SendKeyAndChar(win, VIRTUAL_KEY.VK_BACK, '\b');
                    Pump(50);

                    var plainAfterBackspace = NormalizeText(rtb.Text);
                    Assert.Equal("Hello\nWorl", plainAfterBackspace);

                    // verify Undo and Redo.
                    rtb.Undo();
                    Pump(30);
                    var plainAfterUndo = NormalizeText(rtb.Text);
                    Assert.NotEqual(plainAfterBackspace, plainAfterUndo);

                    if (rtb.CanRedo)
                    {
                        rtb.Redo();
                        Pump(30);
                        Assert.Equal(plainAfterBackspace, NormalizeText(rtb.Text));
                    }

                    // verify SelectAll and GetSelectionRange.
                    rtb.SelectAll();
                    Pump(30);
                    rtb.GetSelectionRange(out var selStart, out var selEnd);
                    Assert.Equal(0, selStart);
                    Assert.True(selEnd >= 10, $"[{gen}] SelectAll should select full text, got [{selStart}, {selEnd}].");

                    // verify double-click selects the clicked word.
                    SendDoubleClick(win, clickX + 6, clickY);
                    Pump(50);
                    rtb.GetSelectionRange(out var dblStart, out var dblEnd);
                    Assert.True(dblEnd > dblStart, $"[{gen}] Double-click should select a word, got [{dblStart}, {dblEnd}].");

                    // verify mouse capture on left button down and Shift+Click range selection.
                    rtb.SetSelectionRange(0, 0);
                    Pump(20);
                    var dragStart = MakePointLParam(clickX, clickY);
                    var dragEnd = MakePointLParam(clickX + 45, clickY);
                    WiceCommons.SendMessageW(win.Handle, WiceCommons.WM_LBUTTONDOWN, new WPARAM { Value = (nuint)MODIFIERKEYS_FLAGS.MK_LBUTTON }, dragStart);
                    Assert.True(Window.IsMouseCaptured(rtb), $"[{gen}] Left button down should capture mouse via TxSetCapture.");
                    WiceCommons.SendMessageW(win.Handle, WiceCommons.WM_LBUTTONUP, WPARAM.Null, dragStart);
                    Assert.False(Window.IsMouseCaptured(rtb), $"[{gen}] Left button up should release mouse capture.");

                    WiceCommons.SendMessageW(win.Handle, WiceCommons.WM_LBUTTONDOWN, new WPARAM { Value = (nuint)(MODIFIERKEYS_FLAGS.MK_LBUTTON | MODIFIERKEYS_FLAGS.MK_SHIFT) }, dragEnd);
                    WiceCommons.SendMessageW(win.Handle, WiceCommons.WM_LBUTTONUP, WPARAM.Null, dragEnd);
                    Pump(20);
                    rtb.GetSelectionRange(out var shiftStart, out var shiftEnd);
                    Assert.True(shiftEnd > shiftStart, $"[{gen}] Shift+Click should select text, got [{shiftStart}, {shiftEnd}].");

                    // verify ClearSelection and Undo restore.
                    var beforeClear = NormalizeText(rtb.Text);
                    rtb.ClearSelection();
                    Pump(30);
                    Assert.True(NormalizeText(rtb.Text).Length < beforeClear.Length, $"[{gen}] ClearSelection should remove selected text.");
                    rtb.Undo();
                    Pump(30);
                    Assert.Equal(beforeClear, NormalizeText(rtb.Text));

                    // verify AcceptsTab gates Tab insertion.
                    rtb.SetSelectionRange(0, 0);
                    SendKeyAndChar(win, VIRTUAL_KEY.VK_TAB, '\t');
                    Pump(30);
                    Assert.Equal(beforeClear, NormalizeText(rtb.Text));

                    rtb.AcceptsTab = true;
                    SendKeyAndChar(win, VIRTUAL_KEY.VK_TAB, '\t');
                    Pump(30);
                    Assert.StartsWith("\t", NormalizeText(rtb.Text));

                    // verify DPI change to 120 DPI (125%) scales caret height and preserves typing.
                    SendDpiChanged(win, 120, 1000, 625);
                    Pump(50);
                    SendLeftClick(win, clickX, clickY);
                    Pump(50);
                    var caretHeight120 = win.Caret.Height;
                    Assert.True(caretHeight120 > caretHeight96 * 1.1f, $"[{gen}] Caret height should scale at 125% DPI ({caretHeight96} -> {caretHeight120}).");

                    // verify losing focus hides the window caret.
                    var other = new TextBox { IsFocusable = true, Text = "Other" };
                    win.Children.Add(other);
                    Pump(30);
                    other.Focus();
                    Pump(30);
                    Assert.False(rtb.IsFocused);
                    Assert.False(win.Caret.IsShown, $"[{gen}] Caret should hide when editable RichTextBox loses focus.");

                    output.WriteLine($"[{gen} / {rtb.GeneratorVersion.TrimEnd('\0')}] passed: textChanged={textChangedCount}, selChanged={selectionChangedCount}, singleH={singleLineHeight:F0}, multiH={rtb.DesiredSize.height:F0}, caretH 96={caretHeight96:F1} -> 120={caretHeight120:F1}");
                }
                finally
                {
                    win.Destroy();
                    Pump(30);
                }
            }

            Assert.True(testedAny, "At least the Default Windows RichEdit generator must be available.");
        });
    }

    [Fact]
    public void RichTextBox_GalleryScrollToBottom_DoesNotHangAndReportsSizes()
    {
        RunOnStaWindowThread(app =>
        {
            using var win = new GalleryWindow();
            try
            {
                win.ResizeClient(1400, 900);
                Pump(80);

                var textHeader = win.AllChildren.OfType<SymbolHeader>().First(h => h.Data is Page p && p.HeaderText == "Text");
                textHeader.IsSelected = true;
                Pump(50);

                var textPage = (Page)textHeader.Data!;
                var rtbBtn = textPage.AllChildren.OfType<SampleButton>().First(b => b.AllChildren.OfType<TextBox>().Any(t => t.Text.Contains("RichTextBox")));
                var rtbBtnRect = rtbBtn.AbsoluteRenderRect;
                SendLeftClick(win, (int)(rtbBtnRect.left + rtbBtnRect.Width / 2), (int)(rtbBtnRect.top + rtbBtnRect.Height / 2));
                Pump(100);

                var sampleListVisual = win.AllChildren.OfType<SampleListVisual>().First();
                var rtbs = sampleListVisual.AllChildren.OfType<RichTextBox>().ToList();
                var arrangedCounts = new int[rtbs.Count];
                var measuredCounts = new int[rtbs.Count];
                for (var i = 0; i < rtbs.Count; i++)
                {
                    var idx = i;
                    rtbs[i].Measured += (s, e) => measuredCounts[idx]++;
                    rtbs[i].Arranged += (s, e) => arrangedCounts[idx]++;
                    output.WriteLine($"Initial RTB[{i}]: editable={rtbs[i].IsEditable}, fontSize={rtbs[i].FontSize}, zoom={rtbs[i].ZoomFactor}, desired={rtbs[i].DesiredSize}, arr={rtbs[i].ArrangedRect}");
                }

                // scroll all the way down in steps, checking message queue drainage.
                var sv = sampleListVisual.AllChildren.OfType<ScrollViewer>().First();
                output.WriteLine($"ScrollViewer: VerticalMaxOffset={sv.VerticalMaxOffset}");

                for (var step = 1; step <= 5; step++)
                {
                    var offset = sv.VerticalMaxOffset * step / 5f;
                    sv.VerticalOffset = offset;
                    var msgs = PumpAndCount(100);
                    output.WriteLine($"Scroll step {step} (offset={offset:F0}): msgs={msgs}, measured=[{string.Join(",", measuredCounts)}], arranged=[{string.Join(",", arrangedCounts)}]");
                }

                // check idle after scrolling to bottom.
                Array.Clear(measuredCounts);
                Array.Clear(arrangedCounts);
                var idleMsgs = PumpAndCount(200);
                output.WriteLine($"Idle 200ms at bottom: msgs={idleMsgs}, measured=[{string.Join(",", measuredCounts)}], arranged=[{string.Join(",", arrangedCounts)}]");
                Assert.True(measuredCounts.All(c => c < 5), $"Infinite measure loop detected: [{string.Join(",", measuredCounts)}]");
            }
            finally
            {
                win.Destroy();
                Pump(30);
            }
        });
    }

    private sealed class DpiProbeRichTextBox(TextServicesGenerator gen) : RichTextBox(gen)
    {
        public void InvokeRenderCore(RenderContext context) => RenderCore(context);
    }

    [Fact]
    public void RichTextBox_MarginDoesNotStretchRenderedText()
    {
        RunOnStaWindowThread(app =>
        {
            foreach (var gen in new[] { TextServicesGenerator.Default, TextServicesGenerator.Office })
            {
                DpiProbeRichTextBox? rtb;
                try { rtb = new DpiProbeRichTextBox(gen); } catch { continue; }

                var win = new Window();
                try
                {
                    win.ResizeClient(1000, 600);
                    _ = win.Native;
                    _ = win.CompositionDevice;

                    // Dock.Top with Margin=10 and Padding=10 reproduces SimpleRichTextBoxSample geometry.
                    var dock = new Dock();
                    win.Children.Add(dock);
                    rtb.FontSize = 10;
                    rtb.Padding = 10;
                    rtb.Margin = 10;
                    rtb.Text = "Hello World";
                    Dock.SetDockType(rtb, DockType.Top);
                    dock.Children.Add(rtb);
                    Pump(50);

                    var inkWithMargin = MeasureInk(app, rtb, 1000, 120);

                    rtb.Margin = 0;
                    Pump(50);

                    var inkNoMargin = MeasureInk(app, rtb, 1000, 120);
                    output.WriteLine($"[{gen}] inkWithMargin={inkWithMargin.Width}x{inkWithMargin.Height} | inkNoMargin={inkNoMargin.Width}x{inkNoMargin.Height}");
                    Assert.InRange(inkWithMargin.Width, inkNoMargin.Width - 2, inkNoMargin.Width + 2);
                    Assert.InRange(inkWithMargin.Height, inkNoMargin.Height - 2, inkNoMargin.Height + 2);
                }
                finally
                {
                    win.Destroy();
                    Pump(30);
                }
            }
        });
    }

    private static RECT MeasureInk(Application app, DpiProbeRichTextBox rtb, uint bmpW, uint bmpH)
    {
        using var wicBitmap = WicImagingFactory.CreateBitmap(bmpW, bmpH, Constants.GUID_WICPixelFormat32bppPBGRA, WICBitmapCreateCacheOption.WICBitmapCacheOnLoad);
        var props = new D2D1_RENDER_TARGET_PROPERTIES
        {
            pixelFormat = new D2D1_PIXEL_FORMAT { format = DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM, alphaMode = D2D1_ALPHA_MODE.D2D1_ALPHA_MODE_PREMULTIPLIED }
        };
        using var rt = app.ResourceManager.D2DFactory.CreateWicBitmapRenderTarget(wicBitmap, props);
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

        using var bmpLock = wicBitmap.Lock(WICBitmapLockFlags.WICBitmapLockRead);
        bmpLock.Object.GetStride(out var stride).ThrowOnError();
        bmpLock.Object.GetDataPointer(out _, out var dataPtr).ThrowOnError();

        var minX = (int)bmpW;
        var minY = (int)bmpH;
        var maxX = -1;
        var maxY = -1;
        for (var y = 0; y < bmpH; y++)
        {
            var rowPtr = dataPtr + (int)(y * stride);
            for (var x = 0; x < bmpW; x++)
            {
                var pixel = Marshal.ReadInt32(rowPtr, x * 4);
                var alpha = (pixel >> 24) & 0xFF;
                if (alpha > 10)
                {
                    if (x < minX) minX = x;
                    if (y < minY) minY = y;
                    if (x > maxX) maxX = x;
                    if (y > maxY) maxY = y;
                }
            }
        }

        return maxX >= minX ? new RECT(minX, minY, maxX + 1, maxY + 1) : default;
    }

    private static int PumpAndCount(int ms)
    {
        var count = 0;
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms)
        {
            while (WiceCommons.PeekMessageW(out var msg, HWND.Null, 0, 0, PEEK_MESSAGE_REMOVE_TYPE.PM_REMOVE))
            {
                count++;
                if (msg.message == MessageDecoder.WM_QUIT)
                    return count;

                WiceCommons.TranslateMessage(in msg);
                WiceCommons.DispatchMessageW(in msg);
                if (count > 5000)
                    return count;
            }
            Thread.Sleep(5);
        }
        return count;
    }

    [Fact]
    public void RichTextBox_ControlShortcuts_WorkAcrossGenerators()
    {
        RunOnStaWindowThread(app =>
        {
            var savedClipboard = DirectN.Extensions.Utilities.Clipboard.GetText();
            try
            {
                foreach (var gen in new[] { TextServicesGenerator.Default, TextServicesGenerator.Office })
                {
                    RichTextBox? rtb;
                    try
                    {
                        rtb = new RichTextBox(gen);
                    }
                    catch
                    {
                        continue;
                    }

                    var win = new Window();
                    try
                    {
                        win.ResizeClient(800, 400);
                        _ = win.Native;
                        _ = win.CompositionDevice;

                        rtb.IsEditable = true;
                        rtb.FontSize = 11;
                        rtb.Padding = 10;
                        rtb.Width = 400;
                        win.Children.Add(rtb);
                        Pump(50);

                        var arr = rtb.AbsoluteRenderRect;
                        SendLeftClick(win, (int)(arr.left + 14), (int)(arr.top + 14));
                        Pump(30);

                        SendText(win, "Alpha Beta");
                        Pump(30);
                        Assert.Equal("Alpha Beta", NormalizeText(rtb.Text));

                        // Ctrl+A selects all.
                        win.SendKeyEvent(new KeyEventArgs(VIRTUAL_KEY.VK_A, 1) { WithControl = true });
                        Pump(20);
                        rtb.GetSelectionRange(out var selStart, out var selEnd);
                        Assert.Equal(0, selStart);
                        Assert.True(selEnd >= 10, $"[{gen}] Ctrl+A should select all, got [{selStart}, {selEnd}].");

                        // Ctrl+B / Ctrl+I / Ctrl+U toggle RTF bold, italic, underline.
                        win.SendKeyEvent(new KeyEventArgs(VIRTUAL_KEY.VK_B, 1) { WithControl = true });
                        win.SendKeyEvent(new KeyEventArgs(VIRTUAL_KEY.VK_I, 1) { WithControl = true });
                        win.SendKeyEvent(new KeyEventArgs(VIRTUAL_KEY.VK_U, 1) { WithControl = true });
                        Pump(30);
                        var rtfFormatted = rtb.RtfText;
                        Assert.Contains(@"\b", rtfFormatted);
                        Assert.Contains(@"\i", rtfFormatted);
                        Assert.Contains(@"\ul", rtfFormatted);

                        // toggle bold off again via Ctrl+B.
                        win.SendKeyEvent(new KeyEventArgs(VIRTUAL_KEY.VK_B, 1) { WithControl = true });
                        Pump(30);
                        var rtfUnbold = rtb.RtfText;
                        Assert.DoesNotContain(@"\b ", rtfUnbold);

                        // Ctrl+C then collapse to end then Ctrl+V duplicates text.
                        win.SendKeyEvent(new KeyEventArgs(VIRTUAL_KEY.VK_A, 1) { WithControl = true });
                        win.SendKeyEvent(new KeyEventArgs(VIRTUAL_KEY.VK_C, 1) { WithControl = true });
                        Pump(20);
                        rtb.SetSelectionRange(10, 10);
                        win.SendKeyEvent(new KeyEventArgs(VIRTUAL_KEY.VK_V, 1) { WithControl = true });
                        Pump(30);
                        Assert.Equal("Alpha BetaAlpha Beta", NormalizeText(rtb.Text));

                        // Ctrl+Z undoes paste, Ctrl+Y redoes paste.
                        win.SendKeyEvent(new KeyEventArgs(VIRTUAL_KEY.VK_Z, 1) { WithControl = true });
                        Pump(30);
                        Assert.Equal("Alpha Beta", NormalizeText(rtb.Text));

                        win.SendKeyEvent(new KeyEventArgs(VIRTUAL_KEY.VK_Y, 1) { WithControl = true });
                        Pump(30);
                        Assert.Equal("Alpha BetaAlpha Beta", NormalizeText(rtb.Text));

                        // Ctrl+X cuts selected range.
                        rtb.SetSelectionRange(0, 10);
                        win.SendKeyEvent(new KeyEventArgs(VIRTUAL_KEY.VK_X, 1) { WithControl = true });
                        Pump(30);
                        Assert.Equal("Alpha Beta", NormalizeText(rtb.Text));

                        output.WriteLine($"[{gen} / {rtb.GeneratorVersion.TrimEnd('\0')}] all Ctrl+<key> shortcuts passed (A/B/I/U/C/X/V/Z/Y).");
                    }
                    finally
                    {
                        win.Destroy();
                        Pump(30);
                    }
                }
            }
            finally
            {
                if (savedClipboard != null)
                {
                    try
                    {
                        DirectN.Extensions.Utilities.Clipboard.SetText(savedClipboard);
                    }
                    catch
                    {
                        // ignore transient clipboard lock held by clipboard viewers.
                    }
                }
            }
        });
    }

    [Fact]
    public void RichTextBox_SaveAndExport_TextRtfAndHtml_WorkAcrossGenerators()
    {
        RunOnStaWindowThread(app =>
        {
            var tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "WiceRtbSaveTest_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                foreach (var gen in new[] { TextServicesGenerator.Default, TextServicesGenerator.Office })
                {
                    RichTextBox? rtb;
                    try
                    {
                        rtb = new RichTextBox(gen);
                    }
                    catch
                    {
                        continue;
                    }

                    var win = new Window();
                    try
                    {
                        win.ResizeClient(600, 400);
                        _ = win.Native;
                        _ = win.CompositionDevice;

                        rtb.IsEditable = true;
                        rtb.RtfText = @"{\rtf1\ansi\deff0{\colortbl;\red0\green0\blue0;\red255\green0\blue0;}Hello \b Bold\b0  \i Italic\i0  \ul Under\ulnone  \cf2 Red\cf1\par Second <line> & more}";
                        win.Children.Add(rtb);
                        Pump(40);

                        // save to file with automatic format inference from extension.
                        var txtPath = System.IO.Path.Combine(tempDir, $"sample_{gen}.txt");
                        var rtfPath = System.IO.Path.Combine(tempDir, $"sample_{gen}.rtf");
                        var htmlPath = System.IO.Path.Combine(tempDir, $"sample_{gen}.html");

                        rtb.Save(txtPath);
                        rtb.Save(rtfPath);
                        rtb.Save(htmlPath);

                        var txt = File.ReadAllText(txtPath);
                        var rtf = File.ReadAllText(rtfPath);
                        var html = File.ReadAllText(htmlPath);

                        Assert.Contains("Hello Bold Italic Under Red", txt);
                        Assert.Contains("Second <line> & more", txt);
                        Assert.Contains(Environment.NewLine, txt);

                        Assert.StartsWith(@"{\rtf", rtf);
                        Assert.Contains(@"\b", rtf);
                        Assert.Contains(@"\i", rtf);
                        Assert.Contains(@"\ul", rtf);
                        Assert.DoesNotContain(@"\brdr", rtf);
                        Assert.DoesNotContain(@"\highlight2", rtf);
                        Assert.DoesNotContain("\0", rtf, StringComparison.Ordinal);

                        output.WriteLine($"[{gen} / {rtb.GeneratorVersion.TrimEnd('\0')}] RTF:\n{rtf}");
                        output.WriteLine($"[{gen} / {rtb.GeneratorVersion.TrimEnd('\0')}] HTML:\n{html}");
                        Assert.Contains("html", html, StringComparison.OrdinalIgnoreCase);
                        Assert.Contains("Bold", html);
                        Assert.Contains("Italic", html);
                        Assert.Contains("Under", html);
                        Assert.Contains("Red", html);
                        Assert.Contains("Second", html);
                        if (gen == TextServicesGenerator.Default)
                        {
                            Assert.Contains("&lt;line&gt;", html);
                            Assert.Contains("&amp;", html);
                        }

                        // verify Stream overload leaves the stream open.
                        using var ms = new MemoryStream();
                        rtb.Save(ms, RichTextBoxSaveFormat.Html);
                        Assert.True(ms.CanRead && ms.Length > 0, $"[{gen}] Stream should remain open and non-empty after Save.");

                        output.WriteLine($"[{gen} / {rtb.GeneratorVersion.TrimEnd('\0')}] Save OK: txt={txt.Length}c, rtf={rtf.Length}c, html={html.Length}c");
                    }
                    finally
                    {
                        win.Destroy();
                        Pump(30);
                    }
                }
            }
            finally
            {
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, recursive: true);
                }
            }
        });
    }

    [Fact]
    public void RichTextBox_ReadOnlyByDefault_IgnoresEditingInput()
    {
        RunOnStaWindowThread(app =>
        {
            var win = new Window();
            try
            {
                win.ResizeClient(600, 400);
                _ = win.Native;
                _ = win.CompositionDevice;

                var rtb = new RichTextBox
                {
                    FontSize = 11,
                    Padding = 10,
                    Text = "Locked"
                };
                Assert.False(rtb.IsEditable);

                win.Children.Add(rtb);
                Pump(50);

                var arr = rtb.AbsoluteRenderRect;
                SendLeftClick(win, (int)(arr.left + 12), (int)(arr.top + 12));
                SendText(win, "XYZ");
                Pump(50);

                Assert.False(rtb.IsFocused);
                Assert.Equal("Locked", NormalizeText(rtb.Text));
                Assert.False(win.Caret?.IsShown ?? false);
            }
            finally
            {
                win.Destroy();
                Pump(30);
            }
        });
    }

    private static string NormalizeText(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n').TrimEnd('\n');

    private static LPARAM MakePointLParam(int x, int y) => new() { Value = (nint)((ushort)(short)x | ((uint)(ushort)(short)y << 16)) };

    private static void SendLeftClick(Window win, int x, int y)
    {
        var lp = MakePointLParam(x, y);
        WiceCommons.SendMessageW(win.Handle, WiceCommons.WM_LBUTTONDOWN, new WPARAM { Value = (nuint)MODIFIERKEYS_FLAGS.MK_LBUTTON }, lp);
        WiceCommons.SendMessageW(win.Handle, WiceCommons.WM_LBUTTONUP, WPARAM.Null, lp);
    }

    private static void SendDoubleClick(Window win, int x, int y)
    {
        var lp = MakePointLParam(x, y);
        WiceCommons.SendMessageW(win.Handle, MessageDecoder.WM_LBUTTONDBLCLK, new WPARAM { Value = (nuint)MODIFIERKEYS_FLAGS.MK_LBUTTON }, lp);
        WiceCommons.SendMessageW(win.Handle, WiceCommons.WM_LBUTTONUP, WPARAM.Null, lp);
    }

    private static void SendText(Window win, string text)
    {
        foreach (var ch in text)
        {
            WiceCommons.SendMessageW(win.Handle, MessageDecoder.WM_CHAR, new WPARAM { Value = ch }, new LPARAM { Value = 1 });
        }
    }

    private static void SendKeyAndChar(Window win, VIRTUAL_KEY vk, char ch)
    {
        WiceCommons.SendMessageW(win.Handle, MessageDecoder.WM_KEYDOWN, new WPARAM { Value = (nuint)vk }, new LPARAM { Value = 1 });
        WiceCommons.SendMessageW(win.Handle, MessageDecoder.WM_CHAR, new WPARAM { Value = ch }, new LPARAM { Value = 1 });
        WiceCommons.SendMessageW(win.Handle, MessageDecoder.WM_KEYUP, new WPARAM { Value = (nuint)vk }, new LPARAM { Value = unchecked((nint)0xC0000001u) });
    }

    private static void SendDpiChanged(Window win, uint dpi, int width, int height)
    {
        var rect = new RECT(0, 0, width, height);
        var ptr = Marshal.AllocHGlobal(Marshal.SizeOf<RECT>());
        try
        {
            Marshal.StructureToPtr(rect, ptr, false);
            var wp = new WPARAM { Value = dpi | (dpi << 16) };
            WiceCommons.SendMessageW(win.Handle, MessageDecoder.WM_DPICHANGED, wp, new LPARAM { Value = ptr });
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
    }

    private static void RunOnStaWindowThread(Action<Application> testAction)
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
                testAction(app);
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
        Assert.True(thread.Join(TimeSpan.FromSeconds(60)), "STA UI test timed out.");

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
        while (sw.ElapsedMilliseconds < ms)
        {
            while (WiceCommons.PeekMessageW(out var msg, HWND.Null, 0, 0, PEEK_MESSAGE_REMOVE_TYPE.PM_REMOVE))
            {
                if (msg.message == MessageDecoder.WM_QUIT)
                    return;

                WiceCommons.TranslateMessage(in msg);
                WiceCommons.DispatchMessageW(in msg);
            }
            Thread.Sleep(5);
        }
    }
}
