using System.Runtime.ExceptionServices;
using DirectN;
using DirectN.Extensions;
using DirectN.Extensions.Com;
using Wice;
using Wice.Interop;
using Xunit;
using Xunit.Abstractions;

namespace WiceAot.UnitTests;

public class PdfViewTests(ITestOutputHelper output)
{
    private const string SamplePdfPath = @"E:\Aelyo\Github\Wice\WiceAot.Samples.Gallery\Resources\sample.pdf";

    private sealed class InspectablePdfView : PdfView
    {
        public int RenderCoreCount { get; private set; }
        public D2D_RECT_F LastRenderRect { get; private set; }

        public void InvokeRenderCore(RenderContext context) => RenderCore(context);

        protected override void RenderCore(RenderContext context)
        {
            RenderCoreCount++;
            LastRenderRect = GetDestinationRectangle();
            base.RenderCore(context);
        }
    }

    [Fact]
    public void PdfView_FirstLoadInScrollViewer_AndPixelOutput()
    {
        Assert.True(File.Exists(SamplePdfPath), "Sample PDF missing.");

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
                    win.ResizeClient(1000, 800);
                    _ = win.Native;
                    _ = win.CompositionDevice;

                    // Replicate SampleListVisual -> ScrollViewer -> Dock -> Border -> Dock -> PdfView
                    var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
                    win.Children.Add(sv);

                    var outerDock = new Dock { HorizontalAlignment = Alignment.Near, VerticalAlignment = Alignment.Near };
                    sv.Child = outerDock;

                    var border = new Border();
                    Dock.SetDockType(border, DockType.Top);
                    outerDock.Children.Add(border);

                    var innerDock = new Dock();
                    border.Children.Add(innerDock);

                    var loaded = new ManualResetEventSlim(false);
                    var pdfView = new InspectablePdfView
                    {
                        HorizontalAlignment = Alignment.Center,
                        Height = 600,
                        Margin = D2D_RECT_F.Thickness(10),
                    };
                    pdfView.DocumentLoaded += (s, e) => loaded.Set();
                    Dock.SetDockType(pdfView, DockType.Top);

                    // Pump one initial layout pass BEFORE setting SourceStream (simulating async load completing after initial layout)
                    innerDock.Children.Add(pdfView);
                    Pump(win, 50);
                    output.WriteLine($"Before load: desired={pdfView.DesiredSize}, arranged={pdfView.ArrangedRect}, relRender={pdfView.RelativeRenderRect}, renderCount={pdfView.RenderCoreCount}");

                    using var fs = File.OpenRead(SamplePdfPath);
                    pdfView.SourceStream = fs;

                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    while (sw.Elapsed < TimeSpan.FromSeconds(5))
                    {
                        Pump(win, 10);
                        if (loaded.IsSet && pdfView.RenderCoreCount > 0 && pdfView.LastRenderRect.Width > 0)
                            break;
                    }
                    // Pump a little more to make sure layout settled
                    Pump(win, 50);

                    output.WriteLine($"After stream load: loaded={loaded.IsSet}, pages={pdfView.PagesCount}, desired={pdfView.DesiredSize}, arranged={pdfView.ArrangedRect}, relRender={pdfView.RelativeRenderRect}, renderCount={pdfView.RenderCoreCount}, lastRc={pdfView.LastRenderRect}, loadErr={pdfView.LoadError}");

                    // Now test loading via SourceFilePath (simulating "Load PDF File...")
                    loaded.Reset();
                    var countBeforeFile = pdfView.RenderCoreCount;
                    pdfView.SourceFilePath = SamplePdfPath;

                    sw.Restart();
                    while (sw.Elapsed < TimeSpan.FromSeconds(5))
                    {
                        Pump(win, 10);
                        if (loaded.IsSet && pdfView.RenderCoreCount > countBeforeFile && pdfView.LastRenderRect.Width > 0)
                            break;
                    }
                    Pump(win, 50);
                    output.WriteLine($"After file load: loaded={loaded.IsSet}, pages={pdfView.PagesCount}, desired={pdfView.DesiredSize}, arranged={pdfView.ArrangedRect}, relRender={pdfView.RelativeRenderRect}, renderCount={pdfView.RenderCoreCount}, lastRc={pdfView.LastRenderRect}, loadErr={pdfView.LoadError}");

                    // Check actual pixels rendered by RenderCore to an offscreen WIC bitmap!
                    var nonZeroPixels = RenderPdfToWicAndCountNonZeroPixels(app, pdfView, 424, 600);
                    output.WriteLine($"Offscreen WIC non-zero pixel bytes on first render: {nonZeroPixels}");

                    Assert.True(loaded.IsSet, "DocumentLoaded should fire.");
                    Assert.True(pdfView.PagesCount > 0);
                    Assert.True(pdfView.LastRenderRect.Width > 0 && pdfView.LastRenderRect.Height > 0, $"Render rect empty: {pdfView.LastRenderRect}");
                    Assert.True(nonZeroPixels > 0, "Rendered PDF bitmap had zero non-transparent pixels!");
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

    private static void Pump(Window win, int ms)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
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

    private static int RenderPdfToWicAndCountNonZeroPixels(Application app, InspectablePdfView pdfView, uint w, uint h)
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
            RenderContext.WithRenderContext(dc, ctx => pdfView.InvokeRenderCore(ctx));
        }
        finally
        {
            dc.Object.EndDraw(0, 0).ThrowOnError();
        }

        var bytes = new byte[w * h * 4];
        var handle = System.Runtime.InteropServices.GCHandle.Alloc(bytes, System.Runtime.InteropServices.GCHandleType.Pinned);
        try
        {
            wicBmp.Object.CopyPixels(0, w * 4, (uint)bytes.Length, handle.AddrOfPinnedObject()).ThrowOnError();
        }
        finally
        {
            handle.Free();
        }
        var nonZero = 0;
        for (var i = 0; i < bytes.Length; i++)
        {
            if (bytes[i] != 0)
                nonZero++;
        }
        return nonZero;
    }
}
