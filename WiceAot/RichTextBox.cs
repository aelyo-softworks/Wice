namespace Wice;

/// <summary>
/// A visual Rich Text Box that renders and optionally edits rich text content using a COM-backed text services host.
/// </summary>
public partial class RichTextBox : RenderVisual, IDisposable, IImmVisual
{
    /// <summary>
    /// Identifies the <see cref="IsEditable"/> visual property.
    /// </summary>
    public static VisualProperty IsEditableProperty { get; } = VisualProperty.Add(typeof(RichTextBox), nameof(IsEditable), VisualPropertyInvalidateModes.None, false);

    /// <summary>
    /// Identifies the <see cref="AcceptsTab"/> visual property.
    /// </summary>
    public static VisualProperty AcceptsTabProperty { get; } = VisualProperty.Add(typeof(RichTextBox), nameof(AcceptsTab), VisualPropertyInvalidateModes.None, false);

    /// <summary>
    /// Identifies the <see cref="AcceptsReturn"/> visual property.
    /// </summary>
    public static VisualProperty AcceptsReturnProperty { get; } = VisualProperty.Add(typeof(RichTextBox), nameof(AcceptsReturn), VisualPropertyInvalidateModes.None, true);

    private bool _disposedValue;
    private bool _leftButtonDown;
    private bool _suppressTextChanged;
    private int _suppressHostInvalidateDepth;
    private D2D_SIZE_F _maxConstraintSize = new(ushort.MaxValue, ushort.MaxValue);
    private TXTNATURALSIZE _naturalSize = TXTNATURALSIZE.TXTNS_FITTOCONTENT2;
    private float _zoomFactor = 1;
    private int _appliedZoomNum;
    private int _appliedZoomDen;

    /// <summary>
    /// Occurs when the text content changes through user editing.
    /// </summary>
    public event EventHandler? TextChanged;

    /// <summary>
    /// Occurs when the text selection or caret position changes.
    /// </summary>
    public event EventHandler? SelectionChanged;

    /// <summary>
    /// Initializes a new instance of the <see cref="RichTextBox"/> class.
    /// </summary>
    /// <param name="generator">
    /// The text services generator to use. When <see cref="TextServicesGenerator.Default"/>,
    /// the default generator is resolved via <see cref="GetDefaultTextServicesGenerator"/>.
    /// </param>
    public RichTextBox(TextServicesGenerator generator = TextServicesGenerator.Default)
    {
        if (generator == TextServicesGenerator.Default)
        {
            generator = GetDefaultTextServicesGenerator();
        }

        Generator = generator;

        _host = CreateTextHost(generator, this);
        if (_host == null)
            throw new InvalidOperationException("Text host could not be created. Ensure the chosen generator is supported.");

#if NETFRAMEWORK
        _host.TextColor = 0;
#endif
        BackgroundColor = D3DCOLORVALUE.Transparent;
    }

    private readonly RichTextBoxTextHost _host;

    /// <summary>
    /// Gets the underlying text host instance.
    /// </summary>
    public TextHost Host => _host;

    /// <summary>
    /// Creates the text host used by this <see cref="RichTextBox"/>.
    /// </summary>
    /// <param name="generator">The text services generator to use.</param>
    /// <param name="richTextBox">The owning <see cref="RichTextBox"/>.</param>
    /// <returns>A concrete <see cref="RichTextBoxTextHost"/> instance.</returns>
    protected virtual RichTextBoxTextHost CreateTextHost(TextServicesGenerator generator, RichTextBox richTextBox) => new(generator, richTextBox);

    /// <summary>
    /// Text host implementation bound to a <see cref="RichTextBox"/> with DX-based layout/sizing helpers.
    /// </summary>
#if !NETFRAMEWORK
    [System.Runtime.InteropServices.Marshalling.GeneratedComClass]
#endif
    protected partial class RichTextBoxTextHost : TextHost
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="RichTextBoxTextHost"/> class.
        /// </summary>
        /// <param name="generator">The text services generator to use.</param>
        /// <param name="richTextBox">The owning <see cref="RichTextBox"/>.</param>
        public RichTextBoxTextHost(TextServicesGenerator generator, RichTextBox richTextBox) : base(generator)
        {
            ExceptionExtensions.ThrowIfNull(richTextBox, nameof(richTextBox));
            RichTextBox = richTextBox;
        }

        private bool _activated;
        private bool _ownsCaret;
        private int _caretWidth;
        private int _caretHeight;
        private readonly Dictionary<uint, WindowTimer> _timers = [];
#if NETFRAMEWORK
        private nint _paraFormatPtr;
#else
        private ComBuffer<PARAFORMAT2>? _paraFormatBuffer;
#endif

#if NETFRAMEWORK
        protected HWND WindowHandle { get; set; }
        public RECT ClientRect { get; protected set; }
        protected POINT CaretPos { get; set; }
        protected bool ShowCaret { get; set; }
#endif

        /// <summary>
        /// Gets the owning <see cref="RichTextBox"/>.
        /// </summary>
        public RichTextBox RichTextBox { get; }

        internal void SetWindowHandle(HWND handle) => WindowHandle = handle;

        internal void KillAllTimers()
        {
            if (_timers.Count == 0)
                return;

            foreach (var timer in _timers.Values)
            {
                timer.SafeDispose();
            }

            _timers.Clear();
        }

        internal void HideCaret()
        {
            if (!_ownsCaret)
                return;

            _ownsCaret = false;
            var caret = RichTextBox?.Window?.Caret;
            if (caret != null && caret.IsShown)
            {
                caret.IsShown = false;
            }
        }

        internal void UpdateCaret(bool resetBlink = false)
        {
            var rtb = RichTextBox;
            var caret = rtb?.Window?.Caret;
            if (caret == null)
                return;

            if (!ShowCaret || !rtb!.IsFocused || !rtb.IsEditable || !rtb.IsEnabled)
            {
                HideCaret();
                return;
            }

            var arr = rtb.AbsoluteRenderRect;
            if (arr.IsInvalid)
                return;

            var width = _caretWidth > 0 ? _caretWidth : caret.FinalWidth;
            var height = _caretHeight > 0 ? _caretHeight : Math.Max(1f, ClientRect.Height);
            caret.Width = Math.Max(1f, width);
            caret.Height = Math.Max(1f, height);

            var x = arr.left + CaretPos.x;
            var y = arr.top + CaretPos.y;
            caret.Location = new D2D_POINT_2F(x, y);
            _ownsCaret = true;

            if (!caret.IsShown)
            {
                caret.IsShown = true;
            }
            else if (resetBlink)
            {
                caret.IsVisible = true;
                caret.StartBlinking();
            }

            rtb.Window?.NativeIfCreated?.SetImmCompositionWindowPosition(new POINT((int)x, (int)y));
        }

        internal bool TryGetCaretWindowPosition(out POINT position)
        {
            position = default;
            var arr = RichTextBox?.AbsoluteRenderRect ?? D2D_RECT_F.Invalid;
            if (arr.IsInvalid)
                return false;

            position = new POINT((int)(arr.left + CaretPos.x), (int)(arr.top + CaretPos.y));
            return true;
        }

        /// <inheritdoc/>
        public override void Activate(RECT rect)
        {
            if (!_activated)
            {
                ClientRect = rect;
                base.Activate(rect);
                _activated = true;
                return;
            }

            if (ClientRect == rect)
                return;

            // notify RichEdit of client rect and extent resize without rerunning in place activation,
            // which would reset focus, caret, and IME composition state.
            ClientRect = rect;
            ChangeBitNotify(TXTBIT.TXTBIT_CLIENTRECTCHANGE | TXTBIT.TXTBIT_EXTENTCHANGE);
        }

#if NETFRAMEWORK
        /// <inheritdoc/>
        public override HRESULT TxGetParaFormat(out nint ppPF)
        {
            if (_paraFormatPtr == 0)
            {
                var size = Marshal.SizeOf<PARAFORMAT2>();
                var format = new PARAFORMAT2
                {
                    cbSize = size,
                    dwMask = PFM.PFM_ALIGNMENT,
                    wAlignment = Aligment
                };
                _paraFormatPtr = Marshal.AllocHGlobal(size);
                Marshal.StructureToPtr(format, _paraFormatPtr, false);
            }

            ppPF = _paraFormatPtr;
            return WiceCommons.S_OK;
        }

        /// <inheritdoc/>
        public override HRESULT TxGetCharFormat(out nint ppCF)
        {
            var hr = base.TxGetCharFormat(out ppCF);
            if (hr.IsSuccess && ppCF != 0 && (RichTextBox?.BackgroundColor == null || RichTextBox.BackgroundColor.Value.BA == 0))
            {
                var offset = (int)Marshal.OffsetOf<CHARFORMAT2W>(nameof(CHARFORMAT2W.dwEffects));
                var effects = Marshal.ReadInt32(ppCF, offset);
                Marshal.WriteInt32(ppCF, offset, effects | (int)CFE.CFE_AUTOBACKCOLOR);
            }

            return hr;
        }

        /// <inheritdoc/>
        public override HRESULT TxGetClientRect(ref RECT prc)
        {
            prc = ClientRect;
            return WiceCommons.S_OK;
        }

        /// <inheritdoc/>
        public override HRESULT TxGetExtent(out SIZE lpExtent)
        {
            // ClientRect, TxGetNaturalSize2(HDC.Null) and TxDrawD2D operate at 96 DPI,
            // while EM_SETZOOM handles DPI scaling of the logical content.
            const double hiMetricPerInch = 2540.0;
            lpExtent = new SIZE(
                (int)Math.Round(ClientRect.Width * hiMetricPerInch / WiceCommons.USER_DEFAULT_SCREEN_DPI),
                (int)Math.Round(ClientRect.Height * hiMetricPerInch / WiceCommons.USER_DEFAULT_SCREEN_DPI));
            return WiceCommons.S_OK;
        }

        /// <inheritdoc/>
        public override void Draw(ID2D1RenderTarget target, RECT rc, RECT? updateRect = null, TXTVIEW view = TXTVIEW.TXTVIEW_ACTIVE)
        {
            ExceptionExtensions.ThrowIfNull(target, nameof(target));
            var lprcBounds = rc;
            if (!updateRect.HasValue)
            {
                Services.TxDrawD2D(target, ref lprcBounds, IntPtr.Zero, view).ThrowOnError();
                return;
            }

            var lprcUpdate = updateRect.Value;
            unsafe
            {
                Services.TxDrawD2D(target, ref lprcBounds, (IntPtr)(&lprcUpdate), view).ThrowOnError();
            }
        }

        /// <inheritdoc/>
        public override bool TxCreateCaret(nint hbmp, int xWidth, int yHeight)
        {
            _caretWidth = xWidth;
            _caretHeight = yHeight;
            UpdateCaret();
            return true;
        }

        /// <inheritdoc/>
        public override bool TxSetCaretPos(int x, int y)
        {
            CaretPos = new POINT(x, y);
            UpdateCaret(resetBlink: true);
            return true;
        }

        /// <inheritdoc/>
        public override bool TxShowCaret(bool fShow)
        {
            ShowCaret = fShow;
            UpdateCaret(resetBlink: fShow);
            return true;
        }

        /// <inheritdoc/>
        public override HRESULT TxDestroyCaret()
        {
            ShowCaret = false;
            HideCaret();
            return WiceCommons.S_OK;
        }

        /// <inheritdoc/>
        public override void TxSetCapture(bool fCapture)
        {
            if (RichTextBox == null)
                return;

            if (fCapture)
            {
                RichTextBox.Window?.CaptureMouse(RichTextBox);
            }
            else
            {
                Window.ReleaseMouseCapture();
            }
        }

        /// <inheritdoc/>
        public override nint TxSetCursor2(nint hcur, bool bText)
        {
            var rtb = RichTextBox;
            if (rtb == null)
                return 0;

            var previous = rtb.Cursor?.Handle ?? IntPtr.Zero;
            Cursor? resolved;
            if (hcur != 0)
            {
                resolved = ResolveCursor(hcur, rtb.Cursor, bText && rtb.IsEditable);
            }
            else if (bText && rtb.IsEditable)
            {
                resolved = Cursor.IBeam;
            }
            else
            {
                resolved = null;
            }

            if (!Equals(rtb.Cursor, resolved))
            {
                rtb.Cursor = resolved;
            }

            return previous;
        }

        private static Cursor? ResolveCursor(nint handle, Cursor? current, bool fallbackToIBeam)
        {
            if (current != null && current.Handle == handle)
                return current;

            if (handle == Cursor.IBeam.Handle)
                return Cursor.IBeam;

            if (handle == Cursor.Arrow.Handle)
                return Cursor.Arrow;

            if (handle == Cursor.Hand.Handle)
                return Cursor.Hand;

            if (handle == Cursor.Wait.Handle)
                return Cursor.Wait;

            return fallbackToIBeam ? Cursor.IBeam : null;
        }

        /// <inheritdoc/>
        public override HRESULT TxNotify(int iNotify, nint pv)
        {
            var rtb = RichTextBox;
            if (rtb == null)
                return WiceCommons.S_OK;

            switch ((uint)iNotify)
            {
                case WiceCommons.EN_CHANGE:
                    rtb.OnHostTextChanged();
                    break;

                case WiceCommons.EN_SELCHANGE:
                    rtb.OnHostSelectionChanged();
                    break;
            }

            return WiceCommons.S_OK;
        }

        /// <inheritdoc/>
        public override HRESULT TxGetEastAsianFlags(out ES pFlags)
        {
            pFlags = RichTextBox != null && RichTextBox.IsEditable ? 0 : ES.ES_NOIME;
            return WiceCommons.S_OK;
        }

        /// <inheritdoc/>
        public override int TxImmGetContext()
        {
            if (WindowHandle == 0 || RichTextBox == null || !RichTextBox.IsEditable)
                return 0;

            return (int)WiceCommons.ImmGetContext(WindowHandle).Value;
        }

        /// <inheritdoc/>
        public override void TxImmReleaseContext(int himc)
        {
            if (WindowHandle != 0 && himc != 0)
            {
                WiceCommons.ImmReleaseContext(WindowHandle, new HIMC { Value = himc });
            }
        }

        /// <inheritdoc/>
        public override bool TxClientToScreen(ref POINT lppt)
        {
            if (RichTextBox == null)
                return false;

            var arr = RichTextBox.AbsoluteRenderRect;
            if (arr.IsInvalid)
                return false;

            var window = RichTextBox.Window;
            if (window == null)
                return false;

            var pt = new POINT(lppt.x + (int)arr.left, lppt.y + (int)arr.top);
            lppt = window.ClientToScreen(pt);
            return true;
        }

        /// <inheritdoc/>
        public override bool TxScreenToClient(ref POINT lppt)
        {
            if (RichTextBox == null)
                return false;

            var window = RichTextBox.Window;
            if (window == null)
                return false;

            var pt = window.ScreenToClient(lppt);
            lppt = RichTextBox.GetRelativePosition(pt.x, pt.y);
            return true;
        }

        /// <inheritdoc/>
        public override HRESULT TxGetWindowStyles(out WS pdwStyle, out WS_EX pdwExStyle)
        {
            var window = RichTextBox?.Window;
            if (window == null)
            {
                pdwStyle = 0;
                pdwExStyle = 0;
                return WiceCommons.E_FAIL;
            }

            pdwStyle = (WS)window.Style;
            pdwExStyle = (WS_EX)window.ExtendedStyle;
            return WiceCommons.S_OK;
        }

        /// <inheritdoc/>
        public override void TxViewChange(bool fUpdate)
        {
            if (RichTextBox != null && RichTextBox._suppressHostInvalidateDepth == 0)
            {
                RichTextBox.Invalidate(VisualPropertyInvalidateModes.Render);
            }
        }

        /// <inheritdoc/>
        public override void TxInvalidateRect(nint prc, bool fMode)
        {
            if (RichTextBox != null && RichTextBox._suppressHostInvalidateDepth == 0)
            {
                RichTextBox.Invalidate(VisualPropertyInvalidateModes.Render);
            }
        }
#else
        /// <inheritdoc/>
        public override bool TxCreateCaret(HBITMAP hbmp, int xWidth, int yHeight)
        {
            _caretWidth = xWidth;
            _caretHeight = yHeight;
            UpdateCaret();
            return true;
        }

        /// <inheritdoc/>
        public override bool TxSetCaretPos(int x, int y)
        {
            base.TxSetCaretPos(x, y);
            UpdateCaret(resetBlink: true);
            return true;
        }

        /// <inheritdoc/>
        public override bool TxShowCaret(BOOL fShow)
        {
            base.TxShowCaret(fShow);
            UpdateCaret(resetBlink: fShow);
            return true;
        }

        /// <inheritdoc/>
        public override HRESULT TxDestroyCaret()
        {
            base.TxShowCaret(false);
            HideCaret();
            return Constants.S_OK;
        }

        /// <inheritdoc/>
        public override void TxSetCapture(BOOL fCapture)
        {
            if (RichTextBox == null)
                return;

            if (fCapture)
            {
                RichTextBox.Window?.CaptureMouse(RichTextBox);
            }
            else
            {
                Window.ReleaseMouseCapture();
            }
        }

        /// <inheritdoc/>
        public override nint TxSetCursor2(HCURSOR hcur, BOOL bText)
        {
            var rtb = RichTextBox;
            if (rtb == null)
                return 0;

            var previous = rtb.Cursor?.Handle.Value ?? 0;
            Cursor? resolved;
            if (hcur.Value != 0)
            {
                resolved = ResolveCursor(hcur, rtb.Cursor);
            }
            else if (bText && rtb.IsEditable)
            {
                resolved = Cursor.IBeam;
            }
            else
            {
                resolved = null;
            }

            if (!Equals(rtb.Cursor, resolved))
            {
                rtb.Cursor = resolved;
            }

            return previous;
        }

        private static Cursor? ResolveCursor(HCURSOR handle, Cursor? current)
        {
            if (current != null && current.Handle == handle)
                return current;

            if (handle == Cursor.IBeam.Handle)
                return Cursor.IBeam;

            if (handle == Cursor.Arrow.Handle)
                return Cursor.Arrow;

            if (handle == Cursor.Hand.Handle)
                return Cursor.Hand;

            if (handle == Cursor.Wait.Handle)
                return Cursor.Wait;

            return Cursor.FromHandle(handle.Value);
        }

        /// <inheritdoc/>
        public override HRESULT TxNotify(uint iNotify, nint pv)
        {
            var rtb = RichTextBox;
            if (rtb == null)
                return Constants.S_OK;

            switch (iNotify)
            {
                case WiceCommons.EN_CHANGE:
                    rtb.OnHostTextChanged();
                    break;

                case WiceCommons.EN_SELCHANGE:
                    rtb.OnHostSelectionChanged();
                    break;
            }

            return Constants.S_OK;
        }

        /// <inheritdoc/>
        public override unsafe HRESULT TxGetEastAsianFlags(nint pFlags)
        {
            if (pFlags == 0)
                return Constants.E_INVALIDARG;

            *(ES*)pFlags = RichTextBox != null && RichTextBox.IsEditable ? 0 : ES.ES_NOIME;
            return Constants.S_OK;
        }

        /// <inheritdoc/>
        public override nint TxImmGetContext()
        {
            if (WindowHandle == 0 || RichTextBox == null || !RichTextBox.IsEditable)
                return 0;

            return WiceCommons.ImmGetContext(WindowHandle).Value;
        }

        /// <inheritdoc/>
        public override void TxImmReleaseContext(HIMC himc)
        {
            if (WindowHandle != 0 && himc.Value != 0)
            {
                WiceCommons.ImmReleaseContext(WindowHandle, himc);
            }
        }

        /// <inheritdoc/>
        public override void ResetParaFormat([CallerMemberName] string? memberName = null)
        {
            Interlocked.Exchange(ref _paraFormatBuffer, null)?.Dispose();
            base.ResetParaFormat(memberName);
        }

        /// <inheritdoc/>
        public override unsafe HRESULT TxGetParaFormat(nint ppPF)
        {
            if (ppPF == 0)
                return Constants.E_INVALIDARG;

            // override TextHost.TxGetParaFormat which sets PFM_ALL2 with a non-zero wBorderWidth,
            // causing RichEdit to emit spurious dashed paragraph borders in exported RTF.
            if (_paraFormatBuffer == null)
            {
                var format = new PARAFORMAT2();
                format.Base.cbSize = (uint)sizeof(PARAFORMAT2);
                format.Base.dwMask = PARAFORMAT_MASK.PFM_ALIGNMENT;
                format.Base.wAlignment = Aligment;
                _paraFormatBuffer = new ComBuffer<PARAFORMAT2>(format);
            }

            *(nint*)ppPF = _paraFormatBuffer.DangerousGetHandle();
            return Constants.S_OK;
        }

        /// <inheritdoc/>
        public override unsafe HRESULT TxGetCharFormat(nint ppCF)
        {
            var hr = base.TxGetCharFormat(ppCF);
            if (hr.IsSuccess && ppCF != 0 && (RichTextBox?.BackgroundColor == null || RichTextBox.BackgroundColor.Value.BA == 0))
            {
                var ptr = *(nint*)ppCF;
                if (ptr != 0)
                {
                    var cf = (CHARFORMAT2W*)ptr;
                    cf->Base.dwEffects |= CFE_EFFECTS.CFE_AUTOBACKCOLOR;
                }
            }

            return hr;
        }

        /// <inheritdoc/>
        public override unsafe HRESULT TxGetExtent(nint lpExtent)
        {
            if (lpExtent == 0)
                return Constants.E_INVALIDARG;

            // ClientRect, TxGetNaturalSize2(HDC.Null) and TxDrawD2D operate at 96 DPI,
            // while EM_SETZOOM handles DPI scaling of the logical content.
            var value = ClientRect.Size;
            value.cx = value.cx.PixelToHiMetric(WiceCommons.USER_DEFAULT_SCREEN_DPI);
            value.cy = value.cy.PixelToHiMetric(WiceCommons.USER_DEFAULT_SCREEN_DPI);
            *(SIZE*)lpExtent = value;
            return Constants.S_OK;
        }

        /// <inheritdoc/>
        public override void Draw(ID2D1RenderTarget target, RECT rc, RECT? updateRect = null, TXTVIEW view = TXTVIEW.TXTVIEW_ACTIVE)
        {
            ExceptionExtensions.ThrowIfNull(target, nameof(target));

            // pass physical-pixel bounds directly to the 96-DPI D2D device context,
            // avoiding primary-monitor PixelToDip scaling in TextHost.Draw.
            var lprcBounds = new RECTL
            {
                left = rc.left,
                right = rc.right,
                top = rc.top,
                bottom = rc.bottom
            };
            if (!updateRect.HasValue)
            {
                Services.Object.TxDrawD2D(target, ref lprcBounds, ref Unsafe.NullRef<RECT>(), (int)view).ThrowOnError();
                return;
            }

            var lprcUpdate = updateRect.Value;
            Services.Object.TxDrawD2D(target, ref lprcBounds, ref lprcUpdate, (int)view).ThrowOnError();
        }

        /// <inheritdoc/>
        public override uint TxGetSysColor(SYS_COLOR_INDEX nIndex) => Functions.GetSysColor(nIndex);

        /// <inheritdoc/>
        public unsafe override bool TxClientToScreen(nint lppt)
        {
            if (lppt == 0 || RichTextBox == null)
                return false;

            var arr = RichTextBox.AbsoluteRenderRect;
            if (arr.IsInvalid)
                return false;

            var window = RichTextBox.Window;
            if (window == null)
                return false;

            var pt = *(POINT*)lppt;
            pt = new POINT(pt.x + arr.left, pt.y + arr.top);
            pt = window.ClientToScreen(pt);
            *(POINT*)lppt = pt;
            return true;
        }

        /// <inheritdoc/>
        public unsafe override bool TxScreenToClient(nint lppt)
        {
            if (lppt == 0 || RichTextBox == null)
                return false;

            var window = RichTextBox.Window;
            if (window == null)
                return false;

            var pt = *(POINT*)lppt;
            pt = window.ScreenToClient(pt);
            var pos = RichTextBox.GetRelativePosition(pt.x, pt.y);
            *(POINT*)lppt = pos;
            return true;
        }

        /// <inheritdoc/>
        public unsafe override HRESULT TxGetWindowStyles(nint pdwStyle, nint pdwExStyle)
        {
            var window = RichTextBox?.Window;
            if (window == null)
                return Constants.E_FAIL;

            if (pdwStyle != 0)
            {
                *(WINDOW_STYLE*)pdwStyle = window.Style;
            }

            if (pdwExStyle != 0)
            {
                *(WINDOW_EX_STYLE*)pdwExStyle = window.ExtendedStyle;
            }
            return WiceCommons.S_OK;
        }

        /// <inheritdoc/>
        public override void TxViewChange(BOOL fUpdate)
        {
            if (RichTextBox != null && RichTextBox._suppressHostInvalidateDepth == 0)
            {
                RichTextBox.Invalidate(VisualPropertyInvalidateModes.Render);
            }
        }

        /// <inheritdoc/>
        public override unsafe void TxInvalidateRect(nint prc, BOOL fMode)
        {
            if (RichTextBox != null && RichTextBox._suppressHostInvalidateDepth == 0)
            {
                RichTextBox.Invalidate(VisualPropertyInvalidateModes.Render);
            }
        }
#endif

        /// <inheritdoc/>
        public override void TxSetFocus()
        {
            if (RichTextBox != null && RichTextBox.IsFocusable)
            {
                RichTextBox.Focus();
            }
        }

        /// <inheritdoc/>
#if NETFRAMEWORK
        public override bool TxSetTimer(int idTimer, int uTimeout) => SetHostTimer((uint)idTimer, (uint)Math.Max(0, uTimeout));

        /// <inheritdoc/>
        public override void TxKillTimer(int idTimer) => KillHostTimer((uint)idTimer);
#else
        public override bool TxSetTimer(uint idTimer, uint uTimeout) => SetHostTimer(idTimer, uTimeout);

        /// <inheritdoc/>
        public override void TxKillTimer(uint idTimer) => KillHostTimer(idTimer);
#endif

        private bool SetHostTimer(uint idTimer, uint uTimeout)
        {
            var window = RichTextBox?.Window;
            if (window == null)
                return false;

            var interval = (int)Math.Min(Math.Max(uTimeout, 10u), int.MaxValue);
            if (_timers.TryGetValue(idTimer, out var existing))
            {
                existing.Change(interval, interval);
                return true;
            }

            var timer = new WindowTimer(window, () =>
            {
                if (RichTextBox != null && !RichTextBox._disposedValue)
                {
                    RichTextBox.SendMessage((uint)MessageDecoder.WM_TIMER, new WPARAM { Value = idTimer }, LPARAM.Null);
                }
            }, interval, interval);
            _timers[idTimer] = timer;
            return true;
        }

        private void KillHostTimer(uint idTimer)
        {
            if (_timers.TryGetValue(idTimer, out var timer))
            {
                _timers.Remove(idTimer);
                timer.SafeDispose();
            }
        }

        /// <inheritdoc/>
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                HideCaret();
                KillAllTimers();
#if !NETFRAMEWORK
                Interlocked.Exchange(ref _paraFormatBuffer, null)?.Dispose();
#endif
            }

#if NETFRAMEWORK
            var pfPtr = Interlocked.Exchange(ref _paraFormatPtr, IntPtr.Zero);
            if (pfPtr != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(pfPtr);
            }
#endif
            base.Dispose(disposing);
        }
    }

#if NETFRAMEWORK
    /// <summary>
    /// Gets the underlying host document (dynamic due to differing generator implementations).
    /// </summary>
    [Category(CategoryLive)]
    public dynamic Document => _host?.Document;

    /// <summary>
    /// Gets the version string of the active text services generator.
    /// </summary>
    [Category(CategoryBehavior)]
    public string GeneratorVersion => Document.Generator;
#else
    /// <summary>
    /// Gets the underlying COM text document interface when available.
    /// </summary>
    [Category(CategoryLive)]
    public IComObject<ITextDocument2>? Document => _host?.Document;

    /// <summary>
    /// Gets the version string of the active text services generator.
    /// </summary>
    [Category(CategoryBehavior)]
    public string GeneratorVersion => _host?.Generator ?? string.Empty;
#endif

    /// <summary>
    /// Gets or sets a value indicating whether the user can edit the content of this <see cref="RichTextBox"/>.
    /// </summary>
    [Category(CategoryBehavior)]
    public bool IsEditable { get => (bool)GetPropertyValue(IsEditableProperty)!; set => SetPropertyValue(IsEditableProperty, value); }

    /// <summary>
    /// Gets or sets a value indicating whether pressing the Tab key inserts a tab character instead of moving focus.
    /// </summary>
    [Category(CategoryBehavior)]
    public bool AcceptsTab { get => (bool)GetPropertyValue(AcceptsTabProperty)!; set => SetPropertyValue(AcceptsTabProperty, value); }

    /// <summary>
    /// Gets or sets a value indicating whether pressing the Enter key inserts a new line.
    /// </summary>
    [Category(CategoryBehavior)]
    public bool AcceptsReturn { get => (bool)GetPropertyValue(AcceptsReturnProperty)!; set => SetPropertyValue(AcceptsReturnProperty, value); }

    /// <summary>
    /// Gets the configured text services generator used by this control.
    /// </summary>
    [Category(CategoryBehavior)]
    public TextServicesGenerator Generator { get; }

    /// <summary>
    /// Gets or sets the default text color used by the host.
    /// </summary>
    [Category(CategoryRender)]
    public virtual D3DCOLORVALUE TextColor
    {
        get => TextHost.ToColor((_host?.TextColor).GetValueOrDefault());
        set
        {
            var host = _host;
            if (host == null)
                return;

            OnPropertyChanging();
            host.TextColor = TextHost.ToColor(value);
            Invalidate(VisualPropertyInvalidateModes.Render);
        }
    }

    /// <summary>
    /// Gets or sets layout-related options for the underlying text host (word-wrap, selection, etc.).
    /// </summary>
    [Category(CategoryLayout)]
    public virtual TextHostOptions Options
    {
#if NETFRAMEWORK
        get => (_host?.Options).GetValueOrDefault();
#else
        get => _host?.Options ?? TextHostOptions.Default;
#endif
        set
        {
            var host = _host;
            if (host == null)
                return;

            OnPropertyChanging();
            host.Options = value;
            Invalidate();
        }
    }

    /// <summary>
    /// Gets or sets the plain text content.
    /// </summary>
    [Category(CategoryBehavior)]
    public virtual string Text
    {
        get => _host?.Text ?? string.Empty;
        set
        {
            var host = _host;
            if (host == null)
                return;

            OnPropertyChanging();
            _suppressTextChanged = true;
            try
            {
                host.Text = value;
            }
            finally
            {
                _suppressTextChanged = false;
            }
            Invalidate();
        }
    }

    /// <summary>
    /// Gets or sets the RTF content.
    /// </summary>
    [Category(CategoryBehavior)]
    public virtual string RtfText
    {
        get => _host?.RtfText ?? string.Empty;
        set
        {
            var host = _host;
            if (host == null)
                return;

            OnPropertyChanging();
            _suppressTextChanged = true;
            try
            {
                host.RtfText = value;
            }
            finally
            {
                _suppressTextChanged = false;
            }
            Invalidate();
        }
    }

    /// <summary>
    /// Gets or sets the HTML content (uses native Office RichEdit export when available, with a TOM fallback on Windows RichEdit; setting is only supported with the Office generator).
    /// </summary>
    [Category(CategoryBehavior)]
    public virtual string HtmlText
    {
        get => ExportHtml();
        set
        {
            var host = _host;
            if (host == null)
                return;

            OnPropertyChanging();
            _suppressTextChanged = true;
            try
            {
                host.HtmlText = value;
            }
            finally
            {
                _suppressTextChanged = false;
            }
            Invalidate();
        }
    }

    /// <summary>
    /// Gets or sets the default font family name (e.g., "Calibri").
    /// </summary>
    [Category(CategoryLayout)]
    public virtual string FontName
    {
        get => _host?.FaceName ?? string.Empty;
        set
        {
            var host = _host;
            if (host == null)
                return;

            OnPropertyChanging();
            host.FaceName = value;
            Invalidate();
        }
    }

    /// <summary>
    /// Gets or sets the default font size in DIPs.
    /// </summary>
    [Category(CategoryLayout)]
    public virtual int FontSize
    {
        get => _host?.Height ?? 0;
        set
        {
            var host = _host;
            if (host == null)
                return;

            OnPropertyChanging();
            host.Height = value;
            Invalidate();
        }
    }

    /// <summary>
    /// Gets or sets a uniform zoom factor applied via RichEdit's native <c>EM_SETZOOM</c> (used for HiDPI scaling).
    /// </summary>
    [Category(CategoryLayout)]
    public virtual float ZoomFactor
    {
        get => _zoomFactor;
        set
        {
            if (!value.IsValid() || value <= 0)
                throw new ArgumentOutOfRangeException(nameof(value));

            if (_zoomFactor == value)
                return;

            OnPropertyChanging();
            _zoomFactor = value;
            ApplyZoom(force: true);
            Invalidate(VisualPropertyInvalidateModes.Measure);
        }
    }

    private void ApplyZoom(bool force = false)
    {
        if (_host == null)
            return;

        // RichEdit EM_SETZOOM accepts numerator and denominator in [1..65535] with ratio in [1/64..64], or (0, 0) for 100%.
        int num;
        int den;
        var zf = _zoomFactor;
        if (Math.Abs(zf - 1f) < 0.0005f)
        {
            num = 0;
            den = 0;
        }
        else
        {
            var clamped = Math.Max(1f / 64f, Math.Min(64f, zf));
            den = 960;
            num = Math.Max(1, Math.Min(65535, (int)Math.Round(clamped * den)));
        }

        if (!force && num == _appliedZoomNum && den == _appliedZoomDen)
            return;

        // skip redundant EM_SETZOOM calls when RichEdit already holds the requested ratio.
        unsafe
        {
            int curNum = 0;
            int curDen = 0;
            SendMessage(WiceCommons.EM_GETZOOM, new WPARAM { Value = (nuint)(&curNum) }, new LPARAM { Value = (nint)(&curDen) });
            if (curNum == num && curDen == den)
            {
                _appliedZoomNum = num;
                _appliedZoomDen = den;
                return;
            }
        }

        _suppressHostInvalidateDepth++;
        try
        {
            SendMessage(WiceCommons.EM_SETZOOM, new WPARAM { Value = (nuint)num }, new LPARAM { Value = den });
        }
        finally
        {
            _suppressHostInvalidateDepth--;
        }
        _appliedZoomNum = num;
        _appliedZoomDen = den;
    }

    /// <summary>
    /// Gets or sets the natural size computation mode used to measure text.
    /// </summary>
    [Category(CategoryLayout)]
    public virtual TXTNATURALSIZE NaturalSize
    {
        get => _naturalSize;
        set
        {
            if (_naturalSize == value)
                return;

            OnPropertyChanging();
            _naturalSize = value;
            Invalidate(VisualPropertyInvalidateModes.Measure);
        }
    }

    /// <summary>
    /// Gets or sets a maximum constraint used during measure, protecting the host from invalid values.
    /// </summary>
    [Category(CategoryLayout)]
    public virtual D2D_SIZE_F MaxConstraintSize
    {
        get => _maxConstraintSize;
        set
        {
            if (_maxConstraintSize == value)
                return;

            OnPropertyChanging();
            _maxConstraintSize = value;
            Invalidate(VisualPropertyInvalidateModes.Measure);
        }
    }

    /// <summary>
    /// Gets or sets the default font weight.
    /// </summary>
    [Category(CategoryLayout)]
    public virtual ushort FontWeight
    {
#if NETFRAMEWORK
        get => (ushort)(_host?.Weight ?? 0);
#else
        get => _host?.Weight ?? 0;
#endif
        set
        {
            var host = _host;
            if (host == null)
                return;

            OnPropertyChanging();
#if NETFRAMEWORK
            host.Weight = (short)value;
#else
            host.Weight = value;
#endif
            Invalidate();
        }
    }

#if !NETFRAMEWORK
    /// <summary>
    /// Gets or sets the background style (opaque or transparent) used by the host.
    /// </summary>
    [Category(CategoryLayout)]
    public virtual TXTBACKSTYLE BackStyle
    {
        get => _host?.BackStyle ?? TXTBACKSTYLE.TXTBACK_TRANSPARENT;
        set
        {
            var host = _host;
            if (host == null)
                return;

            OnPropertyChanging();
            host.BackStyle = value;
            Invalidate();
        }
    }

    /// <summary>
    /// Gets text using TOM flags.
    /// </summary>
    /// <param name="flags">TOM flags controlling which text to retrieve.</param>
    /// <returns>The requested text, or null if the host is unavailable.</returns>
    public virtual string? GetText(tomConstants flags) => _host?.GetText(flags);

    /// <summary>
    /// Sets text using TOM flags.
    /// </summary>
    /// <param name="flags">TOM flags controlling which text to set.</param>
    /// <param name="text">The text to set.</param>
    public virtual void SetText(tomConstants flags, string text)
    {
        if (_host == null)
            throw new InvalidOperationException("Text host is not initialized.");

        OnPropertyChanging();
        _suppressTextChanged = true;
        try
        {
            _host.SetText(flags, text);
        }
        finally
        {
            _suppressTextChanged = false;
        }
        OnPropertyChanged(nameof(Text));
        CheckRunningAsMainThread();
        base.Invalidate(VisualPropertyInvalidateModes.Measure);
    }
#endif

    /// <summary>
    /// Gets the current selection character range.
    /// </summary>
    /// <param name="start">Receives the starting character index.</param>
    /// <param name="end">Receives the ending character index.</param>
    public unsafe void GetSelectionRange(out int start, out int end)
    {
        var range = stackalloc int[2];
        SendMessage(WiceCommons.EM_EXGETSEL, WPARAM.Null, new LPARAM { Value = (nint)range });
        start = range[0];
        end = range[1];
    }

    /// <summary>
    /// Sets the current selection character range.
    /// </summary>
    /// <param name="start">The starting character index.</param>
    /// <param name="end">The ending character index (use -1 for the end of the document).</param>
    public unsafe void SetSelectionRange(int start, int end)
    {
        var range = stackalloc int[2];
        range[0] = start;
        range[1] = end;
        SendMessage(WiceCommons.EM_EXSETSEL, WPARAM.Null, new LPARAM { Value = (nint)range });
    }

    /// <summary>
    /// Selects all text in the document.
    /// </summary>
    public void SelectAll() => SetSelectionRange(0, -1);

    /// <summary>
    /// Gets a value indicating whether a redo operation can be performed.
    /// </summary>
    public bool CanRedo
    {
        get
        {
            SendMessage(WiceCommons.EM_CANREDO, WPARAM.Null, LPARAM.Null, out var result);
            return result.Value != 0;
        }
    }

    /// <summary>
    /// Redoes the last undone edit operation.
    /// </summary>
    public virtual void Redo()
    {
        if (!IsEditable)
            return;

        SendMessage(WiceCommons.EM_REDO);
    }

    /// <summary>
    /// Exports the content of this <see cref="RichTextBox"/> in the specified <paramref name="format"/>.
    /// </summary>
    /// <param name="format">The target export format.</param>
    /// <returns>The exported string representation.</returns>
    public virtual string Export(RichTextBoxSaveFormat format) => format switch
    {
        RichTextBoxSaveFormat.Text => ExportPlainText(),
        RichTextBoxSaveFormat.Rtf => RtfText.TrimEnd('\0'),
        RichTextBoxSaveFormat.Html => ExportHtml(),
        _ => throw new ArgumentOutOfRangeException(nameof(format)),
    };

    /// <summary>
    /// Saves the content of this <see cref="RichTextBox"/> to a file.
    /// </summary>
    /// <param name="filePath">The destination file path.</param>
    /// <param name="format">
    /// The target format. When null, inferred from <paramref name="filePath"/> extension (.rtf, .html/.htm, or plain text).
    /// </param>
    /// <param name="encoding">Optional text encoding. Defaults to UTF-8 without BOM for RTF and HTML, and UTF-8 for plain text.</param>
    public virtual void Save(string filePath, RichTextBoxSaveFormat? format = null, Encoding? encoding = null)
    {
        ExceptionExtensions.ThrowIfNull(filePath, nameof(filePath));
        if (string.IsNullOrWhiteSpace(filePath))
            throw new ArgumentException("File path cannot be empty.", nameof(filePath));

        var resolvedFormat = format ?? InferSaveFormat(filePath);
        var dir = System.IO.Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        using var stream = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.None);
        Save(stream, resolvedFormat, encoding);
    }

    /// <summary>
    /// Saves the content of this <see cref="RichTextBox"/> to a stream without closing it.
    /// </summary>
    /// <param name="stream">The writable destination stream.</param>
    /// <param name="format">The target export format.</param>
    /// <param name="encoding">Optional text encoding. Defaults to UTF-8 without BOM for RTF and HTML, and UTF-8 for plain text.</param>
    public virtual void Save(Stream stream, RichTextBoxSaveFormat format = RichTextBoxSaveFormat.Rtf, Encoding? encoding = null)
    {
        ExceptionExtensions.ThrowIfNull(stream, nameof(stream));

        var enc = encoding ?? (format == RichTextBoxSaveFormat.Text ? Encoding.UTF8 : new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        using var writer = new StreamWriter(stream, enc, 1024, leaveOpen: true);
        writer.Write(Export(format));
    }

    private static RichTextBoxSaveFormat InferSaveFormat(string filePath)
    {
        var ext = System.IO.Path.GetExtension(filePath);
        if (string.Equals(ext, ".rtf", StringComparison.OrdinalIgnoreCase))
            return RichTextBoxSaveFormat.Rtf;

        if (string.Equals(ext, ".html", StringComparison.OrdinalIgnoreCase) || string.Equals(ext, ".htm", StringComparison.OrdinalIgnoreCase))
            return RichTextBoxSaveFormat.Html;

        return RichTextBoxSaveFormat.Text;
    }

    private string ExportPlainText()
    {
        var text = Text;
        if (string.IsNullOrEmpty(text))
            return string.Empty;

        // RichEdit appends a trailing paragraph terminator to the story.
        if (text.EndsWith("\r\n", StringComparison.Ordinal))
        {
            text = text.Substring(0, text.Length - 2);
        }
        else if (text[text.Length - 1] == '\r')
        {
            text = text.Substring(0, text.Length - 1);
        }

        return text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", Environment.NewLine);
    }

    private string ExportHtml()
    {
        var nativeHtml = _host?.HtmlText;

        // Windows msftedit ignores tomConvertHtml and returns plain text,
        // so accept native output only when it contains actual HTML markup.
        if (!string.IsNullOrEmpty(nativeHtml) && nativeHtml.IndexOf("<html", StringComparison.OrdinalIgnoreCase) >= 0)
            return nativeHtml.TrimEnd('\0');

        return ExportHtmlFromTom();
    }

    private string ExportHtmlFromTom()
    {
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html><html><head><meta charset=\"utf-8\"></head><body><p>");

#if NETFRAMEWORK
        dynamic doc = Document;
        if (doc != null)
        {
            const int tomStory = 6;
            const int tomCharFormat = 13;
            const int tomTrue = -1;
            const int tomAutoColor = -9999997;

            dynamic story = doc.Range(0, 0);
            story.MoveEnd(tomStory, 1);
            int storyEnd = story.End;
            var pos = 0;
            dynamic run = doc.Range(0, 0);
            while (pos < storyEnd)
            {
                run.SetRange(pos, pos);
                run.MoveEnd(tomCharFormat, 1);
                int runEnd = run.End;
                if (runEnd <= pos)
                {
                    runEnd = pos + 1;
                    run.SetRange(pos, runEnd);
                }

                string runText = run.Text ?? string.Empty;
                if (runEnd >= storyEnd && runText.EndsWith("\r", StringComparison.Ordinal))
                {
                    runText = runText.Substring(0, runText.Length - 1);
                }

                dynamic font = run.Font;
                string fontName = font.Name ?? string.Empty;
                float fontSize = font.Size;
                bool bold = (int)font.Bold == tomTrue;
                bool italic = (int)font.Italic == tomTrue;
                bool underline = (int)font.Underline != 0;
                bool strike = (int)font.StrikeThrough == tomTrue;
                int foreColor = font.ForeColor;
                int backColor = font.BackColor;

                AppendHtmlRun(
                    sb,
                    runText,
                    fontName,
                    fontSize,
                    bold,
                    italic,
                    underline,
                    strike,
                    foreColor != tomAutoColor && foreColor >= 0 ? foreColor : null,
                    backColor != tomAutoColor && backColor >= 0 && backColor != 0x00FFFFFF ? backColor : null);

                pos = runEnd;
            }
        }
#else
        var doc = Document?.Object;
        if (doc != null)
        {
            doc.Range2(0, 0, out var storyObj).ThrowOnError();
            using var story = new ComObject<ITextRange2>(storyObj);
            story.Object.MoveEnd((int)tomConstants.tomStory, 1, out _).ThrowOnError();
            story.Object.GetEnd(out var storyEnd).ThrowOnError();

            doc.Range2(0, 0, out var runObj).ThrowOnError();
            using var run = new ComObject<ITextRange2>(runObj);
            var pos = 0;
            while (pos < storyEnd)
            {
                run.Object.SetRange(pos, pos).ThrowOnError();
                run.Object.MoveEnd((int)tomConstants.tomCharFormat, 1, out _);
                run.Object.GetEnd(out var runEnd).ThrowOnError();
                if (runEnd <= pos)
                {
                    runEnd = pos + 1;
                    run.Object.SetRange(pos, runEnd).ThrowOnError();
                }

                run.Object.GetText(out var textBstr);
                var runText = textBstr.ToString() ?? string.Empty;
                BSTR.Dispose(ref textBstr);
                if (runEnd >= storyEnd && runText.EndsWith("\r", StringComparison.Ordinal))
                {
                    runText = runText[..^1];
                }

                run.Object.GetFont(out var fontObj).ThrowOnError();
                using var font = new ComObject<ITextFont>(fontObj);

                font.Object.GetName(out var nameBstr);
                var fontName = nameBstr.ToString() ?? string.Empty;
                BSTR.Dispose(ref nameBstr);

                font.Object.GetSize(out var fontSize);
                font.Object.GetBold(out var bold);
                font.Object.GetItalic(out var italic);
                font.Object.GetUnderline(out var underline);
                font.Object.GetStrikeThrough(out var strike);
                font.Object.GetForeColor(out var foreColor);
                font.Object.GetBackColor(out var backColor);

                AppendHtmlRun(
                    sb,
                    runText,
                    fontName,
                    fontSize,
                    bold == (int)tomConstants.tomTrue,
                    italic == (int)tomConstants.tomTrue,
                    underline != (int)tomConstants.tomNone && underline != 0,
                    strike == (int)tomConstants.tomTrue,
                    foreColor != (int)tomConstants.tomAutoColor && foreColor >= 0 ? foreColor : null,
                    backColor != (int)tomConstants.tomAutoColor && backColor >= 0 && backColor != 0x00FFFFFF ? backColor : null);

                pos = runEnd;
            }
        }
#endif

        sb.Append("</p></body></html>");
        return sb.ToString();
    }

    private static void AppendHtmlRun(
        StringBuilder sb,
        string text,
        string fontName,
        float fontSize,
        bool bold,
        bool italic,
        bool underline,
        bool strike,
        int? foreColor,
        int? backColor)
    {
        if (string.IsNullOrEmpty(text))
            return;

        var style = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(fontName))
        {
            style.Append("font-family:'").Append(System.Net.WebUtility.HtmlEncode(fontName)).Append("';");
        }

        if (fontSize > 0)
        {
            style.Append("font-size:").Append(fontSize.ToString("0.##", CultureInfo.InvariantCulture)).Append("pt;");
        }

        if (bold)
        {
            style.Append("font-weight:bold;");
        }

        if (italic)
        {
            style.Append("font-style:italic;");
        }

        if (underline && strike)
        {
            style.Append("text-decoration:underline line-through;");
        }
        else if (underline)
        {
            style.Append("text-decoration:underline;");
        }
        else if (strike)
        {
            style.Append("text-decoration:line-through;");
        }

        if (foreColor.HasValue)
        {
            var c = foreColor.Value;
            style.Append($"color:#{c & 0xFF:X2}{(c >> 8) & 0xFF:X2}{(c >> 16) & 0xFF:X2};");
        }

        if (backColor.HasValue)
        {
            var c = backColor.Value;
            style.Append($"background-color:#{c & 0xFF:X2}{(c >> 8) & 0xFF:X2}{(c >> 16) & 0xFF:X2};");
        }

        var styleAttr = style.Length > 0 ? style.ToString() : null;
        var segmentStart = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (ch == '\r' || ch == '\n' || ch == '\v')
            {
                AppendHtmlSpan(sb, text, segmentStart, i - segmentStart, styleAttr);
                if (ch == '\v')
                {
                    sb.Append("<br>");
                }
                else
                {
                    if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                    {
                        i++;
                    }

                    sb.Append("</p><p>");
                }

                segmentStart = i + 1;
            }
        }

        AppendHtmlSpan(sb, text, segmentStart, text.Length - segmentStart, styleAttr);
    }

    private static void AppendHtmlSpan(StringBuilder sb, string text, int start, int length, string? style)
    {
        if (length <= 0)
            return;

        var encoded = System.Net.WebUtility.HtmlEncode(text.Substring(start, length));
        if (style != null)
        {
            sb.Append("<span style=\"").Append(style).Append("\">").Append(encoded).Append("</span>");
        }
        else
        {
            sb.Append(encoded);
        }
    }

    /// <summary>
    /// Undoes the last edit operation.
    /// </summary>
    public virtual void Undo()
    {
        if (!IsEditable)
            return;

        SendMessage((uint)MessageDecoder.WM_UNDO);
    }

    /// <summary>
    /// Cuts the current selection to the clipboard.
    /// </summary>
    public virtual void Cut()
    {
        if (!IsEditable)
            return;

        SendMessage((uint)MessageDecoder.WM_CUT);
    }

    /// <summary>
    /// Copies the current selection to the clipboard.
    /// </summary>
    public virtual void Copy() => SendMessage((uint)MessageDecoder.WM_COPY);

    /// <summary>
    /// Pastes content from the clipboard at the current selection.
    /// </summary>
    public virtual void Paste()
    {
        if (!IsEditable)
            return;

        SendMessage((uint)MessageDecoder.WM_PASTE);
    }

    /// <summary>
    /// Deletes the current selection without copying it to the clipboard.
    /// </summary>
    public virtual void ClearSelection()
    {
        if (!IsEditable)
            return;

        SendMessage((uint)MessageDecoder.WM_CLEAR);
    }

    /// <summary>
    /// Toggles bold formatting on the current selection or insertion point.
    /// </summary>
    public virtual void ToggleBold()
    {
#if NETFRAMEWORK
        ToggleCharEffect((uint)CFM.CFM_BOLD, (uint)CFE.CFE_BOLD);
#else
        ToggleCharEffect((uint)CFM_MASK.CFM_BOLD, (uint)CFE_EFFECTS.CFE_BOLD);
#endif
    }

    /// <summary>
    /// Toggles italic formatting on the current selection or insertion point.
    /// </summary>
    public virtual void ToggleItalic()
    {
#if NETFRAMEWORK
        ToggleCharEffect((uint)CFM.CFM_ITALIC, (uint)CFE.CFE_ITALIC);
#else
        ToggleCharEffect((uint)CFM_MASK.CFM_ITALIC, (uint)CFE_EFFECTS.CFE_ITALIC);
#endif
    }

    /// <summary>
    /// Toggles underline formatting on the current selection or insertion point.
    /// </summary>
    public virtual void ToggleUnderline()
    {
#if NETFRAMEWORK
        ToggleCharEffect((uint)CFM.CFM_UNDERLINE, (uint)CFE.CFE_UNDERLINE);
#else
        ToggleCharEffect((uint)CFM_MASK.CFM_UNDERLINE, (uint)CFE_EFFECTS.CFE_UNDERLINE);
#endif
    }

    private unsafe void ToggleCharEffect(uint mask, uint effect)
    {
        if (!IsEditable)
            return;

#if NETFRAMEWORK
        var size = Marshal.SizeOf<CHARFORMAT2W>();
        var ptr = Marshal.AllocHGlobal(size);
        try
        {
            var cf = new CHARFORMAT2W
            {
                cbSize = size,
                dwMask = (CFM)mask
            };
            Marshal.StructureToPtr(cf, ptr, false);
            SendMessage(WiceCommons.EM_GETCHARFORMAT, new WPARAM { Value = WiceCommons.SCF_SELECTION }, new LPARAM { Value = ptr });
            cf = Marshal.PtrToStructure<CHARFORMAT2W>(ptr);
            var isSet = ((uint)cf.dwEffects & effect) != 0 && ((uint)cf.dwMask & mask) != 0;
            cf = new CHARFORMAT2W
            {
                cbSize = size,
                dwMask = (CFM)mask,
                dwEffects = isSet ? 0 : (CFE)effect
            };
            Marshal.StructureToPtr(cf, ptr, false);
            SendMessage(WiceCommons.EM_SETCHARFORMAT, new WPARAM { Value = WiceCommons.SCF_SELECTION }, new LPARAM { Value = ptr });
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
#else
        var cf = new CHARFORMAT2W();
        cf.Base.cbSize = (uint)sizeof(CHARFORMAT2W);
        cf.Base.dwMask = (CFM_MASK)mask;
        SendMessage(WiceCommons.EM_GETCHARFORMAT, new WPARAM { Value = WiceCommons.SCF_SELECTION }, new LPARAM { Value = (nint)(&cf) });
        var isSet = ((uint)cf.Base.dwEffects & effect) != 0 && ((uint)cf.Base.dwMask & mask) != 0;
        cf = new CHARFORMAT2W();
        cf.Base.cbSize = (uint)sizeof(CHARFORMAT2W);
        cf.Base.dwMask = (CFM_MASK)mask;
        cf.Base.dwEffects = isSet ? 0 : (CFE_EFFECTS)effect;
        SendMessage(WiceCommons.EM_SETCHARFORMAT, new WPARAM { Value = WiceCommons.SCF_SELECTION }, new LPARAM { Value = (nint)(&cf) });
#endif
    }

    /// <summary>
    /// Sends a message to the underlying text services host.
    /// </summary>
    /// <param name="msg">The message identifier.</param>
    /// <returns>HRESULT indicating success or failure.</returns>
    public HRESULT SendMessage(uint msg) => SendMessage(msg, WPARAM.Null, LPARAM.Null);

    /// <summary>
    /// Sends a message to the underlying text services host.
    /// </summary>
    /// <param name="msg">The message identifier.</param>
    /// <param name="lParam">Message LParam.</param>
    /// <returns>HRESULT indicating success or failure.</returns>
    public HRESULT SendMessage(uint msg, LPARAM lParam) => SendMessage(msg, 0, lParam);

    /// <summary>
    /// Sends a message to the underlying text services host.
    /// </summary>
    /// <param name="msg">The message identifier.</param>
    /// <param name="wParam">Message WParam.</param>
    /// <returns>HRESULT indicating success or failure.</returns>
    public HRESULT SendMessage(uint msg, WPARAM wParam) => SendMessage(msg, wParam, 0);

    /// <summary>
    /// Sends a message to the underlying text services host.
    /// </summary>
    /// <param name="msg">The message identifier.</param>
    /// <param name="wParam">Message WParam.</param>
    /// <param name="lParam">Message LParam.</param>
    /// <returns>HRESULT indicating success or failure.</returns>
    public HRESULT SendMessage(uint msg, WPARAM wParam, LPARAM lParam) => SendMessage(msg, wParam, lParam, out _);

    /// <summary>
    /// Sends a message to the underlying text services host and retrieves the result.
    /// </summary>
    /// <param name="msg">The message identifier.</param>
    /// <param name="wParam">Message WParam.</param>
    /// <param name="lParam">Message LParam.</param>
    /// <param name="result">Receives the message result.</param>
    /// <returns>HRESULT indicating success or failure.</returns>
    public HRESULT SendMessage(uint msg, WPARAM wParam, LPARAM lParam, out LRESULT result
    )
    {
        result = default;
        if (_host == null)
            return WiceCommons.E_FAIL;

#if NETFRAMEWORK
        var hr = _host.Services.TxSendMessage((int)msg, wParam, lParam, out var res);
        result = res;
        return hr;
#else
        return _host.SendMessage(msg, wParam, lParam, out result);
#endif
    }

    /// <summary>
    /// Invalidates the visual and notifies property change hooks.
    /// </summary>
    /// <param name="modes">Which invalidation modes to trigger (defaults to Measure).</param>
    /// <param name="propertyName">The property name triggering the invalidation.</param>
    protected virtual void Invalidate(VisualPropertyInvalidateModes modes = VisualPropertyInvalidateModes.Measure, [CallerMemberName] string? propertyName = null)
    {
        OnPropertyChanged(propertyName);
        CheckRunningAsMainThread();
        base.Invalidate(modes);
    }

    /// <inheritdoc/>
    protected override void OnAttachedToComposition(object? sender, EventArgs e)
    {
        base.OnAttachedToComposition(sender, e);
        _host?.SetWindowHandle(Window?.Handle ?? 0);
        if (IsEditable)
        {
            ConfigureEventMask();
        }

        OnThemeDpiEvent(Window, ThemeDpiEventArgs.FromWindow(Window));
        Window!.ThemeDpiEvent += OnThemeDpiEvent;
    }

    /// <inheritdoc/>
    protected override void OnDetachingFromComposition(object? sender, EventArgs e)
    {
        base.OnDetachingFromComposition(sender, e);
        Window!.ThemeDpiEvent -= OnThemeDpiEvent;
        if (_leftButtonDown)
        {
            _leftButtonDown = false;
            Window.ReleaseMouseCapture();
        }

        _host?.HideCaret();
        _host?.KillAllTimers();
        _host?.SetWindowHandle(0);
    }

    /// <summary>
    /// Raises the <see cref="TextChanged"/> event.
    /// </summary>
    protected virtual void OnTextChanged(object? sender, EventArgs e) => TextChanged?.Invoke(sender, e);

    /// <summary>
    /// Raises the <see cref="SelectionChanged"/> event.
    /// </summary>
    protected virtual void OnSelectionChanged(object? sender, EventArgs e) => SelectionChanged?.Invoke(sender, e);

    private void ConfigureEventMask()
    {
        if (_host == null)
            return;

        var mask = WiceCommons.ENM_CHANGE | WiceCommons.ENM_SELCHANGE;
        SendMessage(WiceCommons.EM_SETEVENTMASK, WPARAM.Null, new LPARAM { Value = (nint)mask });
    }

    private void OnHostTextChanged()
    {
        if (_suppressTextChanged)
            return;

        OnTextChanged(this, EventArgs.Empty);
        Invalidate(VisualPropertyInvalidateModes.Measure, nameof(Text));
    }

    private void OnHostSelectionChanged()
    {
        OnSelectionChanged(this, EventArgs.Empty);
        Invalidate(VisualPropertyInvalidateModes.Render);
    }

    /// <inheritdoc/>
    protected override void OnFocusedChanged(object? sender, ValueEventArgs<bool> e)
    {
        base.OnFocusedChanged(sender, e);
        if (e.Value)
        {
            if (IsEditable && IsEnabled)
            {
                SendMessage((uint)MessageDecoder.WM_SETFOCUS);
                ScheduleCaretUpdate(resetBlink: true);
            }
        }
        else
        {
            _leftButtonDown = false;
            SendMessage((uint)MessageDecoder.WM_KILLFOCUS);
            _host?.HideCaret();
        }
    }

    private void ScheduleCaretUpdate(bool resetBlink = false)
    {
        if (!IsFocused || !IsEditable || !IsEnabled)
            return;

        if (!AbsoluteRenderRect.IsInvalid)
        {
            _host?.UpdateCaret(resetBlink);
            return;
        }

        DoWhenRendered(() => _host?.UpdateCaret(resetBlink));
    }

    /// <inheritdoc/>
    protected override void OnArranged(object? sender, EventArgs e)
    {
        base.OnArranged(sender, e);
        if (IsFocused && IsEditable && IsEnabled)
        {
            DoWhenRendered(() => _host?.UpdateCaret());
        }
    }

    /// <inheritdoc/>
    protected override void OnKeyDown(object? sender, KeyEventArgs e)
    {
        base.OnKeyDown(sender, e);
        if (e.Handled || !IsEnabled || !IsFocused || !IsEditable)
            return;

        if (e.WithMenu && !e.WithControl)
            return;

        if (e.Key == VIRTUAL_KEY.VK_ESCAPE)
            return;

        if (e.Key == VIRTUAL_KEY.VK_TAB && (!AcceptsTab || e.WithControl))
            return;

        if (e.Key == VIRTUAL_KEY.VK_RETURN && !AcceptsReturn)
            return;

        if (e.WithControl && !e.WithMenu && HandleControlShortcut(e.Key, e.WithShift))
        {
            e.Handled = true;
            return;
        }

        if (e.WithShift && !e.WithControl && !e.WithMenu)
        {
            if (e.Key == VIRTUAL_KEY.VK_INSERT)
            {
                Paste();
                e.Handled = true;
                return;
            }

            if (e.Key == VIRTUAL_KEY.VK_DELETE)
            {
                Cut();
                e.Handled = true;
                return;
            }
        }

        SendMessage((uint)MessageDecoder.WM_KEYDOWN, new WPARAM { Value = (nuint)e.Key }, new LPARAM { Value = (nint)e.RawStates });
        e.Handled = true;
    }

    private bool HandleControlShortcut(VIRTUAL_KEY key, bool withShift)
    {
        switch (key)
        {
            case VIRTUAL_KEY.VK_A:
                SelectAll();
                return true;

            case VIRTUAL_KEY.VK_B:
                ToggleBold();
                return true;

            case VIRTUAL_KEY.VK_I:
                ToggleItalic();
                return true;

            case VIRTUAL_KEY.VK_U:
                ToggleUnderline();
                return true;

            case VIRTUAL_KEY.VK_Z:
                if (withShift)
                {
                    Redo();
                }
                else
                {
                    Undo();
                }
                return true;

            case VIRTUAL_KEY.VK_Y:
                Redo();
                return true;

            case VIRTUAL_KEY.VK_C:
            case VIRTUAL_KEY.VK_INSERT:
                Copy();
                return true;

            case VIRTUAL_KEY.VK_X:
                Cut();
                return true;

            case VIRTUAL_KEY.VK_V:
                Paste();
                return true;
        }

        return false;
    }

    /// <inheritdoc/>
    protected override void OnKeyUp(object? sender, KeyEventArgs e)
    {
        base.OnKeyUp(sender, e);
        if (e.Handled || !IsEnabled || !IsFocused || !IsEditable)
            return;

        if (e.WithMenu && !e.WithControl)
            return;

        SendMessage((uint)MessageDecoder.WM_KEYUP, new WPARAM { Value = (nuint)e.Key }, new LPARAM { Value = (nint)e.RawStates });
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnKeyPress(object? sender, KeyPressEventArgs e)
    {
        base.OnKeyPress(sender, e);
        if (e.Handled || !IsEnabled || !IsFocused || !IsEditable)
            return;

        // suppress ASCII control characters generated by Ctrl+<key> shortcuts already handled in OnKeyDown.
        if (e.WithControl && !e.WithMenu && e.UTF32Character < ' ')
        {
            e.Handled = true;
            return;
        }

        if (e.UTF32Character == '\t' && !AcceptsTab)
            return;

        if (e.UTF32Character == '\r' && !AcceptsReturn)
            return;

        if (e.UTF32Character == 0x1B)
            return;

        foreach (var ch in e.Characters)
        {
            SendMessage((uint)MessageDecoder.WM_CHAR, new WPARAM { Value = ch }, new LPARAM { Value = 1 });
        }

        e.Handled = true;
    }

    private WPARAM GetMouseWParam(MouseEventArgs e, bool forceLeft = false, bool forceRight = false)
    {
        var flags = (MODIFIERKEYS_FLAGS)(uint)e.Keys;
        if (NativeWindow.IsKeyPressed(VIRTUAL_KEY.VK_SHIFT))
        {
            flags |= MODIFIERKEYS_FLAGS.MK_SHIFT;
        }

        if (NativeWindow.IsKeyPressed(VIRTUAL_KEY.VK_CONTROL))
        {
            flags |= MODIFIERKEYS_FLAGS.MK_CONTROL;
        }

        if (forceLeft || _leftButtonDown || NativeWindow.IsKeyPressed(VIRTUAL_KEY.VK_LBUTTON))
        {
            flags |= MODIFIERKEYS_FLAGS.MK_LBUTTON;
        }

        if (forceRight || NativeWindow.IsKeyPressed(VIRTUAL_KEY.VK_RBUTTON))
        {
            flags |= MODIFIERKEYS_FLAGS.MK_RBUTTON;
        }

        return new WPARAM { Value = (nuint)flags };
    }

    private static LPARAM MakePointLParam(POINT pt) => new() { Value = (nint)((ushort)(short)pt.x | ((uint)(ushort)(short)pt.y << 16)) };

    /// <inheritdoc/>
    protected override void OnMouseButtonDown(object? sender, MouseButtonEventArgs e)
    {
        base.OnMouseButtonDown(sender, e);
        if (e.Handled || !IsEnabled || !IsEditable)
            return;

        var pt = e.GetPosition(this);
        var lParam = MakePointLParam(pt);
        switch (e.Button)
        {
            case MouseButton.Left:
                _leftButtonDown = true;
                SendMessage(WiceCommons.WM_LBUTTONDOWN, GetMouseWParam(e, forceLeft: true), lParam);
                e.Handled = true;
                break;

            case MouseButton.Right:
                SendMessage(WiceCommons.WM_RBUTTONDOWN, GetMouseWParam(e, forceRight: true), lParam);
                e.Handled = true;
                break;
        }
    }

    /// <inheritdoc/>
    protected override void OnMouseButtonUp(object? sender, MouseButtonEventArgs e)
    {
        base.OnMouseButtonUp(sender, e);
        if (e.Handled || !IsEnabled || !IsEditable)
            return;

        var pt = e.GetPosition(this);
        var lParam = MakePointLParam(pt);
        switch (e.Button)
        {
            case MouseButton.Left:
                _leftButtonDown = false;
                SendMessage(WiceCommons.WM_LBUTTONUP, GetMouseWParam(e), lParam);
                e.Handled = true;
                break;

            case MouseButton.Right:
                SendMessage(WiceCommons.WM_RBUTTONUP, GetMouseWParam(e), lParam);
                e.Handled = true;
                break;
        }
    }

    /// <inheritdoc/>
    protected override void OnMouseButtonDoubleClick(object? sender, MouseButtonEventArgs e)
    {
        base.OnMouseButtonDoubleClick(sender, e);
        if (e.Handled || !IsEnabled || !IsEditable)
            return;

        if (e.Button != MouseButton.Left)
            return;

        var pt = e.GetPosition(this);
        SendMessage((uint)MessageDecoder.WM_LBUTTONDBLCLK, GetMouseWParam(e, forceLeft: true), MakePointLParam(pt));
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnMouseMove(object? sender, MouseEventArgs e)
    {
        base.OnMouseMove(sender, e);
        if (e.Handled || !IsEnabled || !IsEditable)
            return;

        var pt = e.GetPosition(this);
        SendMessage(WiceCommons.WM_MOUSEMOVE, GetMouseWParam(e), MakePointLParam(pt));
        var host = _host;
        if (host != null)
        {
            var clientRect = host.ClientRect;
#if NETFRAMEWORK
            host.Services.OnTxSetCursor(
                DVASPECT.DVASPECT_CONTENT,
                -1,
                IntPtr.Zero,
                IntPtr.Zero,
                IntPtr.Zero,
                IntPtr.Zero,
                ref clientRect,
                pt.x,
                pt.y);
#else
            host.Services.Object.OnTxSetCursor(
                DVASPECT.DVASPECT_CONTENT,
                -1,
                0,
                ref Unsafe.NullRef<DVTARGETDEVICE>(),
                HDC.Null,
                HDC.Null,
                ref clientRect,
                pt.x,
                pt.y);
#endif
        }
    }

    bool IImmVisual.SetImmCompositionWindowPosition(Window window) => SetImmCompositionWindowPosition(window);

    /// <summary>
    /// Positions the IME composition window at the current caret location when editable.
    /// </summary>
    protected virtual bool SetImmCompositionWindowPosition(Window window)
    {
        if (!IsEditable)
            return true;

        if (_host != null && _host.TryGetCaretWindowPosition(out var pos))
        {
            var native = window.NativeIfCreated;
            if (native != null)
                return native.SetImmCompositionWindowPosition(pos);
        }

        return false;
    }

    /// <summary>
    /// Responds to DPI changes by updating <see cref="ZoomFactor"/> via RichEdit's native <c>EM_SETZOOM</c>
    /// (which scales plain text, RTF, TOM documents, inline images, and word wrapping uniformly).
    /// </summary>
    /// <param name="sender">Event source.</param>
    /// <param name="e">DPI change data.</param>
    protected virtual void OnThemeDpiEvent(object? sender, ThemeDpiEventArgs e)
    {
        var dpi = e.NewDpi > 0 ? e.NewDpi : (Window?.Theme.CurrentDpi ?? WiceCommons.USER_DEFAULT_SCREEN_DPI);
        ZoomFactor = dpi / (float)WiceCommons.USER_DEFAULT_SCREEN_DPI;
    }

    /// <inheritdoc/>
    protected override D2D_SIZE_F MeasureCore(D2D_SIZE_F constraint)
    {
        var host = _host;
        if (host == null)
            return base.MeasureCore(constraint);

        // re-assert EM_SETZOOM in case Document.Open or external TOM calls reset RichEdit's zoom state.
        ApplyZoom(force: true);

        var padding = Padding;
        var leftPadding = padding.left.IsSet() && padding.left > 0;
        if (leftPadding && constraint.width.IsSet())
        {
            constraint.width = Math.Max(0, constraint.width - padding.left);
        }

        var topPadding = padding.top.IsSet() && padding.top > 0;
        if (topPadding && constraint.height.IsSet())
        {
            constraint.height = Math.Max(0, constraint.height - padding.top);
        }

        var rightPadding = padding.right.IsSet() && padding.right > 0;
        if (rightPadding && constraint.width.IsSet())
        {
            constraint.width = Math.Max(0, constraint.width - padding.right);
        }

        var bottomPadding = padding.bottom.IsSet() && padding.bottom > 0;
        if (bottomPadding && constraint.height.IsSet())
        {
            constraint.height = Math.Max(0, constraint.height - padding.bottom);
        }

        // not sure why but if we don't set these to ushort.MaxValue, the text host will not work properly
        var max = MaxConstraintSize;
        if (constraint.width >= max.width)
        {
            constraint.width = max.width;
        }

        if (constraint.height >= max.height)
        {
            constraint.height = max.height;
        }

        D2D_SIZE_F size;
        _suppressHostInvalidateDepth++;
        try
        {
            size = host.GetNaturalSize(NaturalSize, constraint).ToD2D_SIZE_F();
        }
        finally
        {
            _suppressHostInvalidateDepth--;
        }

        if (leftPadding)
        {
            size.width += padding.left;
        }

        if (topPadding)
        {
            size.height += padding.top;
        }

        if (rightPadding)
        {
            size.width += padding.right;
        }

        if (bottomPadding)
        {
            size.height += padding.bottom;
        }

        return size;
    }

    private RECT GetRect(D2D_RECT_F finalRect)
    {
        var padding = Padding;
        var rc = new D2D_RECT_F();
        if (padding.left.IsSet() && padding.left > 0)
        {
            rc.left = padding.left;
        }

        if (padding.top.IsSet() && padding.top > 0)
        {
            rc.top = padding.top;
        }

        if (padding.right.IsSet() && padding.right > 0)
        {
            rc.Width = Math.Max(0, finalRect.Width - padding.right - rc.left);
        }
        else
        {
            rc.Width = Math.Max(0, finalRect.Width - rc.left);
        }

        if (padding.bottom.IsSet() && padding.bottom > 0)
        {
            rc.Height = Math.Max(0, finalRect.Height - padding.bottom - rc.top);
        }
        else
        {
            rc.Height = Math.Max(0, finalRect.Height - rc.top);
        }

        return rc.ToRECT();
    }

    /// <inheritdoc/>
    protected override void ArrangeCore(D2D_RECT_F finalRect)
    {
        base.ArrangeCore(finalRect);
        var host = _host;
        if (host == null)
            return;

        var rc = GetRect(finalRect);
        _suppressHostInvalidateDepth++;
        try
        {
            host.Activate(rc);
        }
        finally
        {
            _suppressHostInvalidateDepth--;
        }
    }

    /// <inheritdoc/>
    protected internal override void RenderCore(RenderContext context)
    {
        base.RenderCore(context);
        var host = _host;
        if (host == null)
            return;

        ApplyZoom();

        // use RelativeRenderRect (excluding Margin) so lprcBounds matches ArrangeCore's ClientRect and TxGetExtent.
        var rc = GetRect(RelativeRenderRect);
        _suppressHostInvalidateDepth++;
        try
        {
            host.Draw(context.DeviceContext.Object, rc, rc);
        }
        finally
        {
            _suppressHostInvalidateDepth--;
        }
    }

    /// <inheritdoc/>
    protected override bool SetPropertyValue(BaseObjectProperty property, object? value, BaseObjectSetOptions? options = null)
    {
        if (!base.SetPropertyValue(property, value, options))
            return false;

        if (property == BackgroundColorProperty)
        {
            var host = _host;
            host?.BackColor = TextHost.ToColor((D3DCOLORVALUE)value!);
            return true;
        }

        if (property == IsEditableProperty)
        {
            if (IsEditable)
            {
                // ensure OLE is initialized on this STA thread so RichEdit clipboard operations (Ctrl+C/X/V) succeed.
                WiceCommons.OleInitialize(0);
                IsFocusable = true;
                Cursor ??= Cursor.IBeam;
                ConfigureEventMask();
                if (IsFocused && IsEnabled)
                {
                    SendMessage((uint)MessageDecoder.WM_SETFOCUS);
                    ScheduleCaretUpdate(resetBlink: true);
                }
            }
            else
            {
                _leftButtonDown = false;
                _host?.HideCaret();
            }
            return true;
        }

        if (property == IsEnabledProperty)
        {
            if (!IsEnabled)
            {
                _leftButtonDown = false;
                _host?.HideCaret();
            }
            return true;
        }

        return true;
    }

    /// <summary>
    /// Disposes the underlying host. Must be called on the same thread that created the host.
    /// </summary>
    /// <param name="disposing">true to dispose managed resources.</param>
    protected virtual void Dispose(bool disposing)
    {
        if (!_disposedValue)
        {
            if (disposing)
            {
                // dispose managed state (managed objects)
                try
                {
                    _host?.Dispose();
                }
                catch
                {
                    // continue. should be removed when DirectN is upgraded
                }
            }

            // free unmanaged resources (unmanaged objects) and override finalizer
            // set large fields to null
            _disposedValue = true;
        }
    }

    /// <summary>
    /// Disposes the visual and suppresses finalization.
    /// </summary>
    public void Dispose() { Dispose(disposing: true); GC.SuppressFinalize(this); }

    // allow command line change
#if NETFRAMEWORK
    /// <summary>
    /// Gets the default text services generator, optionally overridden by command line argument "TextServicesGenerator".
    /// </summary>
    public static TextServicesGenerator GetDefaultTextServicesGenerator() => CommandLine.GetArgument(nameof(TextServicesGenerator), TextServicesGenerator.Default);
#else
    /// <summary>
    /// Gets the default text services generator, optionally overridden by command line argument "TextServicesGenerator".
    /// </summary>
    public static TextServicesGenerator GetDefaultTextServicesGenerator() => CommandLine.Current.GetArgument(nameof(TextServicesGenerator), TextServicesGenerator.Default);
#endif

    private static readonly Lazy<string> _defaultTextServicesGeneratorVersion = new(GetDefaultTextServicesGeneratorVersion);

    /// <summary>
    /// Creates a temporary <see cref="RichTextBox"/> to query the generator version string.
    /// </summary>
    /// <returns>The generator version string.</returns>
    public static string GetDefaultTextServicesGeneratorVersion()
    {
        using var rtb = new RichTextBox();
        return rtb.GeneratorVersion;
    }

    /// <summary>
    /// Gets the default text services generator version, computed once lazily.
    /// </summary>
    public static string DefaultTextServicesGeneratorVersion => _defaultTextServicesGeneratorVersion.Value;
}
