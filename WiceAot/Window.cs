namespace Wice;

/// <summary>
/// Represents a window that serves as the top-level visual container for rendering and user interaction.
/// </summary>
public partial class Window : Canvas, ITitleBarParent
{
    private static Lazy<uint> _maximumBitmapSize = new(GetMaximumBitmapSize, true);

    /// <summary>
    /// Gets the maximum allowable size, in pixels, for a bitmap image.
    /// </summary>
    public static uint MaximumBitmapSize => _maximumBitmapSize.Value;

    /// <summary>
    /// Gets the <see cref="Visual"/> that currently captures mouse input, if any.
    /// </summary>
    public static Visual? MouseCaptorVisual => _mouseCaptorVisual;
    private static Visual? _mouseCaptorVisual;

    private readonly Lock _lock = new();

#if NETFRAMEWORK
    private System.Drawing.Icon _icon;
    private IComObject<ICompositionTarget> _compositionTarget;
#else
    private Icon? _icon;
    private CompositionTarget? _compositionTarget;
#endif

    private D2D_RECT_F _lastClientRect;
    private readonly ConcurrentDictionary<MouseButton, Timer> _repeatTimes = [];
    private readonly ConcurrentList<Task> _tasks = [];
    private static readonly WNDPROC _windowProc = SafeWindowProc;
    private D2D_RECT_F? _pendingCaretRect;
    private int _animating;
    private readonly Lazy<NativeWindow> _native;
    private int _renderQueued;
    private bool _isInSizeMove;
    private HWND _parentHandle;
    private WINDOW_EX_STYLE? _extendedStyle;
    private WINDOW_STYLE? _style;
    private string? _title;
    private HICON _iconHandle;
    private RECT _createRect;
    private WindowsFrameMode _frameMode;
    private RECT? _extendFrameIntoClientRect;
    private bool _compositorControllerAutoCommit;
    private Lazy<IComObject<ID3D11Device>> _d3D11Device;
    private Lazy<IComObject<ID2D1Device1>> _d2D1Device;
    private readonly Lazy<CompositorController> _compositorController;
    private readonly Lazy<CompositionGraphicsDevice> _compositionDevice;
    private ConcurrentQuadTree<Visual>? _visualsTree;
    private List<Visual> _mousedEnteredVisuals = [];
    private readonly ConcurrentDictionary<Visual, InvalidateMode> _invalidations = new();
    private bool _mouseTracking; // https://docs.microsoft.com/en-us/windows/win32/learnwin32/other-mouse-operations
    private readonly Scheduler _scheduler;
    private bool _frameExtended;
    private float _frameSize;
    private Timer? _tooltipTimer;
    private ulong _lastPointerDownTime;
    private int _lastPointerDownPositionX = int.MinValue;
    private int _lastPointerDownPositionY = int.MinValue;
    private D3DCOLORVALUE _frameColor;
    private readonly Lazy<Caret> _caret;
    private bool _showOverdraw;
    private bool _isResizable;
    private bool _hasFocus;
    private Visual? _focusedVisual;
    private Visual? _oldFocusedVisual;
    private int _invalidationsSuspended;
    private readonly ConcurrentDictionary<Visual, InvalidateMode> _suspendedInvalidations = new();
    private readonly HashSet<Visual> _ddEntered = [];

    /// <summary>
    /// Occurs when the handle for the window is created.
    /// </summary>
    public event EventHandler? HandleCreated;

    /// <summary>
    /// Occurs when the monitor configuration changes.
    /// </summary>
    public event EventHandler? MonitorChanged;

    /// <summary>
    /// Occurs when the window has been moved.
    /// </summary>
    public event EventHandler? Moved;

    /// <summary>
    /// Occurs when the window is being moved, providing the current bounds of the window during the move operation.
    /// </summary>
    public event EventHandler<ValueEventArgs<RECT>>? Moving;

    /// <summary>
    /// Occurs when the window is resized.
    /// </summary>
    public event EventHandler? Resized;

    /// <summary>
    /// Occurs when a window belonging to a different application than the active window is about to be activated
    /// </summary>
    public event EventHandler<ValueEventArgs<int>>? AppActivated;

    /// <summary>
    /// Occurs when the window is activated.
    /// </summary>
    public event EventHandler<ActivationEventArgs>? Activated;

    /// <summary>
    /// Occurs when a window belonging to a different application than the active window is about to be deactivated
    /// </summary>
    public event EventHandler<ValueEventArgs<int>>? AppDeactivated;

    /// <summary>
    /// Occurs when the window is deactivated.
    /// </summary>
    public event EventHandler<ActivationEventArgs>? Deactivated;

    /// <summary>
    /// Occurs when the window is destroyed.
    /// </summary>
    public event EventHandler? Destroyed;

    /// <summary>
    /// Occurs when the DPI (dots per inch) setting of the window changes.
    /// </summary>
    public event EventHandler<DpiChangedEventArgs>? DpiChanged;

    /// <summary>
    /// Occurs when the DPI theme settings change.
    /// </summary>
    public event EventHandler<ThemeDpiEventArgs>? ThemeDpiEvent;

    /// <summary>
    /// Occurs before the DPI setting of the parent window changes.
    /// </summary>
    public event EventHandler? DpiChangedBeforeParent;

    /// <summary>
    /// Occurs when the DPI setting for the parent window has changed
    /// </summary>
    public event EventHandler? DpiChangedAfterParent;

    /// <summary>
    /// Occurs when the position of the window is changing.
    /// </summary>
    public event EventHandler<ValueEventArgs<WINDOWPOS>>? PositionChanging;

    /// <summary>
    /// Occurs when the position of the window changes.
    /// </summary>
    public event EventHandler<ValueEventArgs<WINDOWPOS>>? PositionChanged;

    /// <summary>
    /// Occurs when the window is about to close, allowing subscribers to handle or cancel the closing operation.
    /// </summary>
    public event EventHandler<ClosingEventArgs>? Closing;

    /// <summary>
    /// Occurs during a drag-and-drop operation to determine whether the operation should continue, be canceled, or
    /// complete.
    /// </summary>
    public event EventHandler<DragDropQueryContinueEventArgs>? DragDropQueryContinue;

    /// <summary>
    /// Occurs when a drag-and-drop operation is in progress and feedback is provided to the user.
    /// </summary>
    public event EventHandler<DragDropGiveFeedback>? DragDropGiveFeedback;

    /// <summary>
    /// Occurs when a drag-and-drop operation targets this window.
    /// </summary>
    public event EventHandler<DragDropTargetEventArgs>? DragDropTarget;

    /// <summary>
    /// Occurs when a key is pressed while the focus is on the window.
    /// </summary>
    public event EventHandler<KeyEventArgs>? PreviewKeyDown;

    /// <summary>
    /// Occurs when a key is released while the focus is on this window.
    /// </summary>
    public event EventHandler<KeyEventArgs>? PreviewKeyUp;

    /// <summary>
    /// Occurs when a key is pressed while the window has focus.
    /// </summary>
    public event EventHandler<KeyPressEventArgs>? PreviewKeyPress;

    /// <summary>
    /// Occurs when a window message is received.
    /// </summary>
    public event EventHandler<WindowMessageEventArgs>? WindowMessage;

    /// <summary>
    /// Initializes a new instance of the <see cref="Window"/> class.
    /// </summary>
    public Window()
    {
        ManagedThreadId = Environment.CurrentManagedThreadId;

        _caret = new Lazy<Caret>(GetCaret, true);
        Window = this;
        _isResizable = true;

        _scheduler = new Scheduler(this);
        _compositorControllerAutoCommit = true;
        _native = new Lazy<NativeWindow>(GetNative);
        Theme = CreateTheme();
        _d3D11Device = new Lazy<IComObject<ID3D11Device>>(CreateD3D11Device);
        if (Application.UseDebugLayer)
        {
            EnableDebugTracking();
        }

        _d2D1Device = new Lazy<IComObject<ID2D1Device1>>(Create2D1Device);
        _compositorController = new Lazy<CompositorController>(CreateCompositorController);
        _compositionDevice = new Lazy<CompositionGraphicsDevice>(CreateCompositionDevice);

        FrameSize = 1;
        FrameColor = D3DCOLORVALUE.DimGray;
        BorderWidth = WiceCommons.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_CXFRAME) + WiceCommons.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_CXPADDEDBORDER);
        BorderHeight = WiceCommons.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_CYFRAME) + WiceCommons.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_CXPADDEDBORDER);
        CreateRect = new RECT(WiceCommons.CW_USEDEFAULT, WiceCommons.CW_USEDEFAULT, WiceCommons.CW_USEDEFAULT, WiceCommons.CW_USEDEFAULT);
        Application.AddWindow(this);
        IsFocusable = true;
    }

    /// <summary>
    /// Gets the unique identifier for the current managed thread.
    /// </summary>
    public int ManagedThreadId { get; }

    /// <summary>
    /// Gets the <see cref="CompositionGraphicsDevice"/> used for rendering composition visuals.
    /// </summary>
    [Browsable(false)]
    public CompositionGraphicsDevice CompositionDevice => _compositionDevice.Value;

    /// <summary>
    /// Gets the <see cref="Compositor"/> associated with the current <see cref="CompositorController"/>.
    /// </summary>
    [Browsable(false)]
    public new Compositor? Compositor => CompositorController?.Compositor;

    /// <summary>
    /// Gets the <see cref="CompositorController"/> instance used to manage and control compositor-related operations.
    /// </summary>
    [Browsable(false)]
    public CompositorController CompositorController => _compositorController.Value;

    /// <summary>
    /// Gets the Direct3D 11 device associated with the window.
    /// </summary>
    [Browsable(false)]
    public IComObject<ID3D11Device> D3D11Device => _d3D11Device.Value;

    /// <summary>
    /// Gets the Direct2D device associated with the window.
    /// </summary>
    [Browsable(false)]
    public IComObject<ID2D1Device1> D2D1Device => _d2D1Device.Value;

    /// <summary>
    /// Gets the theme configuration for the window.
    /// </summary>
    [Browsable(false)]
    public virtual Theme Theme { get; protected set; }

    /// <summary>
    /// Gets the <see cref="ContainerVisual"/> that represents the visual frame used for rendering this window.
    /// </summary>
    [Category(CategoryRender)]
    public ContainerVisual? FrameVisual { get; private set; }

    /// <summary>
    /// Gets a value indicating whether the top-level composition visual tree is used.
    /// </summary>
    [Browsable(false)]
    public virtual bool UseTopCompositionVisualTree => false;

    /// <summary>
    /// Gets the name of the window class.
    /// </summary>
    protected virtual string ClassName => GetType().FullName!;

    /// <summary>
    /// Gets the class styles used to define the behavior and appearance of the window class.
    /// </summary>
    protected virtual WNDCLASS_STYLES ClassStyles => WNDCLASS_STYLES.CS_HREDRAW | WNDCLASS_STYLES.CS_VREDRAW | WNDCLASS_STYLES.CS_DBLCLKS;

    /// <summary>
    /// Gets the brush used to paint the background of the window.
    /// </summary>
    protected virtual HBRUSH BackgroundBrush { get; } // GET_STOCK_OBJECT_FLAGS.STOCK_BRUSH_WINDOW; // default is white, we use transparent

    /// <summary>
    /// Gets the maximum number of child elements that can be associated with this instance.
    /// </summary>
    protected virtual int MaxChildrenCount => int.MaxValue;

    /// <summary>
    /// Gets a value indicating whether the window has a caret.
    /// </summary>
    protected virtual bool HasCaret => true;

    /// <summary>
    /// Gets a value indicating whether modal elements intersect with all bounds in the window.
    /// </summary>
    protected virtual bool ModalsIntersectWithAllBounds => false;

    /// <summary>
    /// Gets or sets a value indicating whether diagnostic keys are enabled.
    /// </summary>
    public virtual bool EnableDiagnosticKeys { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether mouse event traces are enabled.
    /// </summary>
    public virtual bool EnableMouseEventTraces { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether key event traces are enabled.
    /// </summary>
    public virtual bool EnableKeyEventTraces { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether focus event traces are enabled.
    /// </summary>
    public virtual bool EnableFocusEventTraces { get; set; }

    /// <summary>
    /// Gets the flags used to configure the creation of the Direct3D 11 device.
    /// </summary>
    protected virtual D3D11_CREATE_DEVICE_FLAG CreateDeviceFlags
    {
        get
        {
            var flags = D3D11_CREATE_DEVICE_FLAG.D3D11_CREATE_DEVICE_BGRA_SUPPORT; // for D2D cooperation
                                                                                   //flags |= D3D11_CREATE_DEVICE_FLAG.D3D11_CREATE_DEVICE_VIDEO_SUPPORT;
            if (Application.UseDebugLayer)
            {
                flags |= D3D11_CREATE_DEVICE_FLAG.D3D11_CREATE_DEVICE_DEBUG;
            }
            return flags;
        }
    }

    /// <summary>
    /// Gets a value indicating whether the animation is currently active.
    /// </summary>
    [Category(CategoryLive)]
    public bool IsAnimating => _animating != 0;

    /// <summary>
    /// Gets the width, in pixels, of the border surrounding the window.
    /// </summary>
    [Category(CategoryLayout)]
    public int BorderWidth { get; }

    /// <summary>
    /// Gets the height of the border in pixels surrounding the window.
    /// </summary>
    [Category(CategoryLayout)]
    public int BorderHeight { get; }

    /// <summary>
    /// Gets the dots per inch (DPI) value associated with the window.
    /// </summary>
    [Category(CategoryLayout)]
    public uint Dpi => NativeIfCreated?.Dpi ?? Monitor?.EffectiveDpi.width ?? WiceCommons.USER_DEFAULT_SCREEN_DPI;

    /// <summary>
    /// Gets the DPI awareness context of the window.
    /// </summary>
    [Category(CategoryLayout)]
    public DPI_AWARENESS_CONTEXT DpiAwareness => NativeIfCreated?.DpiAwareness ?? DPI_AWARENESS_CONTEXT.DPI_AWARENESS_CONTEXT_UNAWARE;

    /// <summary>
    /// Gets or sets a value indicating whether the window runs in the background.
    /// </summary>
    [Category(CategoryBehavior)]
    public bool IsBackground { get; set; } // true => doesn't prevent to quit

    internal bool AdaptToDpi => !WiceCommons.AreDpiAwarenessContextsEqual(DpiAwareness, DPI_AWARENESS_CONTEXT.DPI_AWARENESS_CONTEXT_UNAWARE);

    /// <summary>
    /// Gets the main title bar of the application window.
    /// </summary>
    [Browsable(false)]
    public TitleBar? MainTitleBar { get; internal set; }

    /// <summary>
    /// Gets the <see cref="TaskScheduler"/> associated with this instance.
    /// </summary>
    [Browsable(false)]
    public TaskScheduler TaskScheduler => _scheduler;

    /// <summary>
    /// Gets the underlying native window associated with this instance.
    /// </summary>
    [Category(CategoryLive)]
    public NativeWindow Native
    {
        get
        {
            var created = !_native.IsValueCreated;
            var value = _native.Value;
            if (created)
            {
                OnHandleCreated(this, EventArgs.Empty);
            }
            return value;
        }
    }

    /// <summary>
    /// Gets the underlying <see cref="NativeWindow"/> instance if it has been created; otherwise, returns <see
    /// langword="null"/>.
    /// </summary>
    [Browsable(false)]
    public NativeWindow? NativeIfCreated => _native.IsValueCreated ? _native.Value : null;

    /// <summary>
    /// Gets the handle to the monitor associated with the window.
    /// </summary>
    [Browsable(false)]
    public HMONITOR MonitorHandle { get; private set; }

    /// <summary>
    /// Gets the monitor associated with the window, if available.
    /// </summary>
    [Browsable(false)]
    public Monitor? Monitor => MonitorHandle != 0 ? new Monitor(MonitorHandle) : null;

    /// <summary>
    /// Gets the dimensions and position of the window as a <see cref="RECT"/> structure.
    /// </summary>
    [Category(CategoryLayout)]
    public RECT WindowRect => NativeIfCreated?.WindowRect ?? new();

    /// <summary>
    /// Gets the extended bounds of the window frame, including any non-client area extensions.
    /// </summary>
    [Category(CategoryLayout)]
    public RECT ExtendedFrameBounds => NativeIfCreated?.ExtendedFrameBounds ?? new();

    /// <summary>
    /// Gets the client area of the window.
    /// </summary>
    [Category(CategoryLayout)]
    public RECT ClientRect => NativeIfCreated?.ClientRect ?? new();

    /// <summary>
    /// Gets the currently active <see cref="IToolTip"/> instance, or <see langword="null"/> if no tooltip is active.
    /// </summary>
    [Browsable(false)]
    public IToolTip? CurrentToolTip { get; private set; }

    /// <summary>
    /// Gets the current caret associated with the window, if available.
    /// </summary>
    [Browsable(false)]
    public Caret? Caret => _caret.Value;

    /// <summary>
    /// Gets a value indicating whether the current view is maximized.
    /// </summary>
    [Category(CategoryLive)]
    public bool IsZoomed => NativeIfCreated?.IsZoomed() == true;

    /// <summary>
    /// Gets a value indicating whether the current view is minimized.
    /// </summary>
    [Category(CategoryLive)]
    public bool IsIconic => NativeIfCreated?.IsIconic() == true;

    /// <summary>
    /// Gets the native window handle.
    /// </summary>
    public HWND Handle => _native?.IsValueCreated == true ? _native.Value.Handle : HWND.Null;

    /// <summary>
    /// Gets the visual used to indicate focus on the control.
    /// </summary>
    [Browsable(false)]
    public FocusVisual? FocusVisual { get; private set; }

    /// <summary>
    /// Gets an enumerable collection of visuals that are marked as modal.
    /// </summary>
    [Browsable(false)]
    public virtual IEnumerable<Visual> ModalVisuals => Children.Where(v => v.IsModal());

    /// <summary>
    /// Gets a value indicating whether the window has input focus.
    /// </summary>
    [Category(CategoryLive)]
    public bool HasFocus { get => _hasFocus; private set => SetFocus(value); }

    /// <summary>
    /// Gets or sets a value indicating whether the creation process should occur on the monitor where the cursor is
    /// currently located.
    /// </summary>
    [Category(CategoryBehavior)]
    public virtual bool CreateOnCursorMonitor { get; set; }

    /// <summary>
    /// Gets or sets which corner of the window stays in place when the window resizes itself to its content,
    /// because <see cref="Canvas.MeasureToContent"/> is set. Resizes done by the user are not affected.
    /// </summary>
    [Category(CategoryBehavior)]
    public virtual ContentResizeAnchor ContentResizeAnchor { get; set; }

    /// <summary>
    /// Gets the visual element that represents the item being dragged during a drag operation.
    /// </summary>
    [Category(CategoryBehavior)]
    public Visual? DraggingVisual { get; internal set; }

    /// <summary>
    /// Gets the visual that currently has focus within the control.
    /// </summary>
    [Browsable(false)]
    public Visual? FocusedVisual
    {
        get => _focusedVisual;
        protected set
        {
            if (value == _focusedVisual)
                return;

            if (value is FocusVisual)
                throw new ArgumentException(null, nameof(value));

            var old = _focusedVisual;
            if (EnableFocusEventTraces)
            {
                Application.Trace($"FocusedVisual changed from {old} to {value}");
            }

            _focusedVisual = value;

            old?.IsFocusedChanged(false);

            if (_focusedVisual == null)
            {
                RemoveFocusVisual();
                OnPropertyChanged();
                return;
            }

            _focusedVisual.IsFocusedChanged(true);
            UpdateFocus(_focusedVisual, old);
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Gets or sets a value indicating whether the window can be resized by the user.
    /// </summary>
    [Category(CategoryBehavior)]
    public bool IsResizable
    {
        get => _isResizable;
        set
        {
            if (_isResizable == value)
                return;

            _isResizable = value;
            if (_native?.IsValueCreated == true || _style.HasValue)
            {
                if (_isResizable)
                {
                    Style |= WINDOW_STYLE.WS_THICKFRAME;
                }
                else
                {
                    Style &= ~WINDOW_STYLE.WS_THICKFRAME;
                }
            }
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Gets or sets the color of the frame used in rendering.
    /// </summary>
    [Category(CategoryRender)]
    public D3DCOLORVALUE FrameColor
    {
        get => _frameColor;
        set
        {
            if (FrameColor == value)
                return;

            _frameColor = value;
            Invalidate(VisualPropertyInvalidateModes.Measure, new InvalidateReason(GetType()));
            RequestRender();
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Gets or sets the size of the window frame.
    /// </summary>
    [Category(CategoryLayout)]
    public float FrameSize
    {
        get => _frameSize;
        set
        {
            if (_frameSize == value)
                return;

            _frameSize = value;
            Invalidate(VisualPropertyInvalidateModes.Measure, new InvalidateReason(GetType()));
            RequestRender();
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Gets or sets the area of the client rectangle into which the window frame is extended.
    /// </summary>
    [Category(CategoryLayout)]
    public virtual RECT? ExtendFrameIntoClientRect
    {
        get => _extendFrameIntoClientRect;
        set
        {
            if (_extendFrameIntoClientRect.Equals(value))
                return;

            CheckNativeCreated();
            _extendFrameIntoClientRect = value;
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Gets or sets the rectangle used to define the layout or bounds during creation.
    /// </summary>
    [Category(CategoryLayout)]
    public virtual RECT CreateRect
    {
        get => _createRect;
        set
        {
            if (_createRect.Equals(value))
                return;

            CheckNativeCreated();
            _createRect = value;
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Gets or sets the frame mode used for rendering the window's borders and title bar.
    /// </summary>
    [Category(CategoryLayout)]
    public virtual WindowsFrameMode WindowsFrameMode
    {
        get => _frameMode;
        set
        {
            if (_frameMode == value)
                return;

            CheckNativeCreated();
            _frameMode = value;
            _frameExtended = false;
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Gets or sets a value indicating whether the compositor controller automatically commits changes.
    /// </summary>
    [Browsable(false)]
    public bool CompositorControllerAutoCommit
    {
        get => _compositorControllerAutoCommit;
        set
        {
            if (_compositorControllerAutoCommit == value)
                return;

            _compositorControllerAutoCommit = value;
            if (_compositorControllerAutoCommit)
            {
                if (_compositorController?.IsValueCreated == true)
                {
                    _compositorController.Value.Commit();
                }
            }
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Gets or sets the style of the window.
    /// </summary>
    [Category(CategoryLayout)]
    public virtual WINDOW_STYLE Style
    {
        get
        {
            if (_native?.IsValueCreated == true)
                return _native.Value.Style;

            return _style.GetValueOrDefault();
        }
        set
        {
            _style = value;
            if (_native?.IsValueCreated == true)
            {
                _native.Value.Style = value;
                OnPropertyChanged();
                return;
            }
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Gets or sets the extended window styles.
    /// </summary>
    [Category(CategoryLayout)]
    public virtual WINDOW_EX_STYLE ExtendedStyle
    {
        get
        {
            if (_native?.IsValueCreated == true)
                return _native.Value.ExtendedStyle;

            return _extendedStyle.GetValueOrDefault();
        }
        set
        {
            _extendedStyle = value;
            if (_native?.IsValueCreated == true)
            {
                _native.Value.ExtendedStyle = value;
                OnPropertyChanged();
                return;
            }
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Gets or sets the handle of the parent window associated with this instance.
    /// </summary>
    [Browsable(false)]
    public virtual HWND ParentHandle
    {
        get
        {
            if (_native?.IsValueCreated == true)
                return _native.Value.ParentHandle;

            return _parentHandle;
        }
        set
        {
            _parentHandle = value;
            if (_native?.IsValueCreated == true)
            {
                var handle = _native.Value.ParentHandle;
                if (value.Value != handle.Value)
                {
                    _native.Value.ParentHandle = value;
                }

                if (_native.Value.ParentHandle.Value != handle.Value)
                {
                    OnPropertyChanged();
                }
                return;
            }
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Gets or sets the handle to the native icon associated with this window.
    /// </summary>
    [Browsable(false)]
    public virtual HICON IconHandle
    {
        get
        {
            if (_native?.IsValueCreated == true)
                return _native.Value.IconHandle;

            return _iconHandle;
        }
        set
        {
            _iconHandle = value;
            if (_native?.IsValueCreated == true)
            {
                _native.Value.IconHandle = value;
                OnPropertyChanged();
                return;
            }
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Gets or sets the window title.
    /// </summary>
    [Category(CategoryBehavior)]
    public virtual string Title
    {
        get
        {
            if (_native?.IsValueCreated == true)
                return _native.Value.Text;

            return _title ?? string.Empty;
        }
        set
        {
            _title = value;
            if (_native?.IsValueCreated == true)
            {
                _native.Value.Text = value;
                OnPropertyChanged();
                return;
            }
            OnPropertyChanged();
        }
    }

    private WINDOW_STYLE FinalStyle
    {
        get
        {
            if (_style.HasValue)
                return _style.Value;

            if (WindowsFrameMode == WindowsFrameMode.Standard)
            {
                var style = WINDOW_STYLE.WS_OVERLAPPEDWINDOW | WINDOW_STYLE.WS_SYSMENU;
                if (!IsResizable)
                {
                    style &= ~WINDOW_STYLE.WS_THICKFRAME;
                }
                return style;
            }

            if (WindowsFrameMode == WindowsFrameMode.None)
            {
                var style = WINDOW_STYLE.WS_POPUP | WINDOW_STYLE.WS_SYSMENU;
                if (IsResizable)
                {
                    style |= WINDOW_STYLE.WS_THICKFRAME;
                }
                return style;
            }

            var merged = WINDOW_STYLE.WS_POPUP | WINDOW_STYLE.WS_THICKFRAME | WINDOW_STYLE.WS_CAPTION | WINDOW_STYLE.WS_SYSMENU | WINDOW_STYLE.WS_MAXIMIZEBOX | WINDOW_STYLE.WS_MINIMIZEBOX;
            if (!IsResizable)
            {
                merged &= ~WINDOW_STYLE.WS_THICKFRAME;
            }
            return merged;
        }
    }

    private WINDOW_EX_STYLE FinalExtendedStyle
    {
        get
        {
            if (_extendedStyle.HasValue)
                return _extendedStyle.Value;

            return WINDOW_EX_STYLE.WS_EX_NOREDIRECTIONBITMAP;
        }
    }

    /// <inheritdoc/>
    public override string ToString() => Name ?? Title ?? base.ToString();

    private sealed partial class WindowBaseObjectCollection : BaseObjectCollection<Visual>
    {
        private readonly Window _window;

        public WindowBaseObjectCollection(Window window, int maxChildrenCount = int.MaxValue)
            : base(maxChildrenCount)
        {
            ExceptionExtensions.ThrowIfNull(window, nameof(window));
            _window = window;
        }

        protected override void ProtectedAdd(Visual item, bool checkMaxChildrenCount)
        {
            var check = true;
            if (item is Caret)
            {
                check = false;
            }

            if (item is FocusVisual)
            {
                check = false;
            }
            base.ProtectedAdd(item, check);
        }

        protected override void ProtectedRemoveAt(int index)
        {
            if (index < 0 || index >= Count)
                throw new ArgumentOutOfRangeException(nameof(index));

            var item = this[index];
            if (_window._caret.IsValueCreated && item == _window.Caret)
                throw new ArgumentException(null, nameof(index));

            base.ProtectedRemoveAt(index);
        }

        internal void RemoveInternal(Visual item) => base.ProtectedRemove(item);

        protected override bool ProtectedRemove(Visual item)
        {
            if (_window._caret.IsValueCreated && item == _window.Caret)
                throw new ArgumentException(null, nameof(item));

            return base.ProtectedRemove(item);
        }
    }

    /// <inheritdoc/>
    protected sealed override BaseObjectCollection<Visual> CreateChildren() => new WindowBaseObjectCollection(this, MaxChildrenCount);

    /// <summary>
    /// Converts a measurement in device-independent pixels (DIPs) to pixels based on the window DPI setting.
    /// </summary>
    /// <param name="dips">The measurement in device-independent pixels (DIPs) to convert.</param>
    /// <returns>The equivalent measurement in pixels.</returns>
    public int DipsToPixels(int dips) => (int)(dips * Dpi / WiceCommons.USER_DEFAULT_SCREEN_DPI);

    /// <summary>
    /// Converts a measurement in device-independent pixels (DIPs) to pixels based on the window DPI setting.
    /// </summary>
    /// <param name="dips">The measurement in device-independent pixels (DIPs) to convert.</param>
    /// <returns>The equivalent measurement in pixels.</returns>
    public uint DipsToPixels(uint dips) => dips * Dpi / WiceCommons.USER_DEFAULT_SCREEN_DPI;

    /// <summary>
    /// Converts a measurement in device-independent pixels (DIPs) to pixels based on the window DPI setting.
    /// </summary>
    /// <param name="dips">The measurement in device-independent pixels (DIPs) to convert.</param>
    /// <returns>The equivalent measurement in pixels.</returns>
    public float DipsToPixels(float dips) => dips * Dpi / WiceCommons.USER_DEFAULT_SCREEN_DPI;

    /// <summary>
    /// Converts a value in pixels to device-independent pixels (DIPs) based on the current screen DPI.
    /// </summary>
    /// <param name="pixels">The number of pixels to convert to DIPs.</param>
    /// <returns>The equivalent value in device-independent pixels (DIPs).</returns>
    public int PixelsToDips(int pixels) => (int)(pixels * WiceCommons.USER_DEFAULT_SCREEN_DPI / Dpi);

    /// <summary>
    /// Converts a value in pixels to device-independent pixels (DIPs) based on the current screen DPI.
    /// </summary>
    /// <param name="pixels">The number of pixels to convert to DIPs.</param>
    /// <returns>The equivalent value in device-independent pixels (DIPs).</returns>
    public uint PixelsToDips(uint pixels) => pixels * WiceCommons.USER_DEFAULT_SCREEN_DPI / Dpi;

    /// <summary>
    /// Converts a value in pixels to device-independent pixels (DIPs) based on the current screen DPI.
    /// </summary>
    /// <param name="pixels">The number of pixels to convert to DIPs.</param>
    /// <returns>The equivalent value in device-independent pixels (DIPs).</returns>
    public float PixelsToDips(float pixels) => pixels * WiceCommons.USER_DEFAULT_SCREEN_DPI / Dpi;

    private void RemoveFocusVisual()
    {
        if (FocusVisual != null)
        {
            Children.Remove(FocusVisual);
            FocusVisual = null;
        }
    }

    private void SetFocus(bool value)
    {
        if (_hasFocus == value)
            return;

        if (value && !IsFocusable)
            return;

        _hasFocus = value;
        OnPropertyChanged(nameof(HasFocus));

        var visual = FocusedVisual;
        if (_hasFocus)
        {
            if (_oldFocusedVisual != null)
            {
                FocusedVisual = _oldFocusedVisual;
            }
            else
            {
                visual ??= GetFocusable(FocusDirection.Next);

                if (visual != null)
                {
                    FocusedVisual = visual;
                }
                else
                {
                    FocusedVisual = null;
                }
            }
            return;
        }

        _oldFocusedVisual = FocusedVisual;
        FocusedVisual = null;
    }

    internal bool Focus(Visual visual)
    {
        if (!visual.IsFocusable)
            return false;

        if (!CanReceiveInput(visual))
            return false;

        FocusedVisual = visual;
        return FocusedVisual == visual;
    }

    // visual not null
    internal void SetFocusable(Visual visual, bool focusable)
    {
        if (visual.IsFocused)
        {
            // if visual was focused and is not focusable anymore, get next
            if (!focusable)
            {
                FocusedVisual = GetFocusable(FocusDirection.Next);
            }
            return;
        }

        // if window has focus and no visual has it, try next
        if (HasFocus && FocusedVisual == null)
        {
            FocusedVisual = GetFocusable(FocusDirection.Next);
        }
    }

    private void CheckNativeCreated()
    {
        if (_native?.IsValueCreated == true)
            throw new WiceException("0014: Native window has already been created.");
    }

    /// <summary>
    /// Retrieves a list of visuals that intersect with the specified point.
    /// </summary>
    /// <param name="point">The point, represented as a <see cref="D2D_POINT_2F"/>, to test for intersections.</param>
    /// <param name="comparer">An optional comparer used to sort the resulting visuals. If <see langword="null"/>, the visuals are returned in
    /// their default order.</param>
    /// <returns>A read-only list of <see cref="Visual"/> objects that intersect with the specified point. The list may be empty
    /// if no visuals intersect with the point.</returns>
    public IReadOnlyList<Visual> GetIntersectingVisuals(D2D_POINT_2F point, IComparer<Visual>? comparer = null) => GetIntersectingVisuals(D2D_RECT_F.Sized(point.x, point.y, 1, 1), comparer);

    private static readonly VisualDepthComparer _defaultDepthComparer = new();

    /// <summary>
    /// Retrieves a list of visuals that intersect with the specified bounds.
    /// </summary>
    /// <param name="bounds">The rectangular bounds to test for intersections, specified in device-independent pixels (DIPs).</param>
    /// <param name="comparer">An optional comparer used to sort the intersecting visuals. If <see langword="null"/>, a default depth-based
    /// comparer is used.</param>
    /// <returns>A read-only list of <see cref="Visual"/> objects that intersect with the specified bounds. The list is sorted
    /// based on the provided comparer or the default depth-based order.</returns>
    public virtual IReadOnlyList<Visual> GetIntersectingVisuals(D2D_RECT_F bounds, IComparer<Visual>? comparer = null)
    {
        EnsureViewOrders();

        var list = new List<Visual>();
        HashSet<Visual>? modals = null;
        if (ModalsIntersectWithAllBounds)
        {
            foreach (var visual in ModalVisuals)
            {
                modals ??= [];
                if (modals.Add(visual))
                {
                    list.Add(visual);
                }
            }
        }

        var qt = _visualsTree;
        if (qt != null)
        {
            var start = list.Count;
            qt.GetIntersectingNodes(bounds, list);
            if (modals != null && list.Count > start)
            {
                for (var i = list.Count - 1; i >= start; i--)
                {
                    if (modals.Contains(list[i]))
                    {
                        list.RemoveAt(i);
                    }
                }
            }
        }

        if (list.Count > 1)
        {
            list.Sort(comparer ?? _defaultDepthComparer);
        }
        return list;
    }

    /// <summary>
    /// Enables debug tracking for DirectX components, including leak tracking and message severity breakpoints.
    /// </summary>
    protected virtual void EnableDebugTracking()
    {
        using var obj = DXGIFunctions.DXGIGetDebugInterface1();
        if (obj != null)
        {
            obj.Object.EnableLeakTrackingForThread();
            using var dxgiQueue = obj.Cast<IDXGIInfoQueue>();
            if (dxgiQueue != null)
            {
                dxgiQueue.Object.SetBreakOnSeverity(WiceCommons.DXGI_DEBUG_ALL, DXGI_INFO_QUEUE_MESSAGE_SEVERITY.DXGI_INFO_QUEUE_MESSAGE_SEVERITY_ERROR, true).ThrowOnError();
                dxgiQueue.Object.SetBreakOnSeverity(WiceCommons.DXGI_DEBUG_ALL, DXGI_INFO_QUEUE_MESSAGE_SEVERITY.DXGI_INFO_QUEUE_MESSAGE_SEVERITY_CORRUPTION, true).ThrowOnError();
                dxgiQueue.Object.SetBreakOnSeverity(WiceCommons.DXGI_DEBUG_ALL, DXGI_INFO_QUEUE_MESSAGE_SEVERITY.DXGI_INFO_QUEUE_MESSAGE_SEVERITY_WARNING, true).ThrowOnError();
            }

            using var d3dQueue = obj.Cast<ID3D11InfoQueue>();
            if (d3dQueue != null)
            {
                d3dQueue.Object.SetBreakOnSeverity(D3D11_MESSAGE_SEVERITY.D3D11_MESSAGE_SEVERITY_ERROR, true).ThrowOnError();
                d3dQueue.Object.SetBreakOnSeverity(D3D11_MESSAGE_SEVERITY.D3D11_MESSAGE_SEVERITY_CORRUPTION, true).ThrowOnError();
                d3dQueue.Object.SetBreakOnSeverity(D3D11_MESSAGE_SEVERITY.D3D11_MESSAGE_SEVERITY_WARNING, true).ThrowOnError();
            }
        }
    }

    /// <summary>
    /// Creates and applies default tooltip content to the specified <see cref="ToolTip"/> control.
    /// </summary>
    /// <param name="tooltip">The <see cref="IToolTip"/> visual to which the content will be added. Cannot be <see langword="null"/>.</param>
    /// <param name="text">The text to display in the tooltip. If <see langword="null"/>, no text content will be added.</param>
    public static void CreateDefaultToolTipContent(IToolTip tooltip, string text)
    {
        ExceptionExtensions.ThrowIfNull(tooltip, nameof(tooltip));
        if (tooltip is not Visual tooltipVisual)
            throw new ArgumentException(null, nameof(tooltip));

        if (tooltipVisual.Compositor == null)
            throw new InvalidOperationException();

        var content = (tooltip as IContentParent)?.Content ?? tooltip as Visual;
        if (content == null)
            throw new InvalidOperationException();

        if (string.IsNullOrWhiteSpace(text))
            return;

        var theme = tooltipVisual.GetWindowTheme();
        var rr = new RoundedRectangle
        {
            RenderBrush = tooltipVisual.Compositor.CreateColorBrush(theme.ToolTipColor.ToColor())
        };
        content.Children.Add(rr);

        var tb = new TextBox
        {
            Text = text,
            FontStretch = DWRITE_FONT_STRETCH.DWRITE_FONT_STRETCH_ULTRA_CONDENSED,
            DrawOptions = D2D1_DRAW_TEXT_OPTIONS.D2D1_DRAW_TEXT_OPTIONS_ENABLE_COLOR_FONT,
            WordWrapping = DWRITE_WORD_WRAPPING.DWRITE_WORD_WRAPPING_WRAP
        };
        updateStyle();

        tb.SetTypography(Typography.WithLigatures.DWriteTypography?.Object);
        content.Children.Add(tb);

        if (tooltipVisual is Window window)
        {
            void onDpi(object? s, ThemeDpiEventArgs e) => updateStyle();
            window.ThemeDpiEvent += onDpi;
            tb.DoWhenDetachingFromComposition(() => window.ThemeDpiEvent -= onDpi);
        }

        void updateStyle()
        {
            rr.CornerRadius = new Vector2(theme.ToolTipCornerRadius);
            tb.Margin = theme.ToolTipMargin;
            tb.FontSize = theme.ToolTipBaseSize + theme.ToolTipMargin;
        }
    }

    /// <summary>
    /// Raises the <see cref="Activated"/> event.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">An <see cref="ActivationEventArgs"/> instance containing the event data.</param>
    protected virtual void OnActivated(object? sender, ActivationEventArgs e) => Activated?.Invoke(sender, e);

    /// <summary>
    /// Raises the <see cref="Deactivated"/> event.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">An <see cref="ActivationEventArgs"/> instance containing the event data.</param>
    protected virtual void OnDeactivated(object? sender, ActivationEventArgs e) => Deactivated?.Invoke(sender, e);

    /// <summary>
    /// Raises the <see cref="AppActivated"/> event when the application is activated.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">A <see cref="ValueEventArgs{T}"/> containing the activation value as an integer.</param>
    protected virtual void OnAppActivated(object? sender, ValueEventArgs<int> e) => AppActivated?.Invoke(sender, e);

    /// <summary>
    /// Invoked when the application is deactivated, allowing subscribers to handle the event.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">A <see cref="ValueEventArgs{T}"/> containing the event data, including an integer value representing the
    /// deactivation context.</param>
    protected virtual void OnAppDeactivated(object? sender, ValueEventArgs<int> e) => AppDeactivated?.Invoke(sender, e);

    /// <summary>
    /// Raises the <see cref="PositionChanging"/> event to notify subscribers that the position of the window is about to
    /// change.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">A <see cref="ValueEventArgs{WINDOWPOS}"/> instance containing the new position details.</param>
    protected virtual void OnPositionChanging(object? sender, ValueEventArgs<WINDOWPOS> e) => PositionChanging?.Invoke(sender, e);

    /// <summary>
    /// Raises the <see cref="PositionChanged"/> event to notify subscribers that the position of the window has changed.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">A <see cref="ValueEventArgs{WINDOWPOS}"/> instance containing the new position data.</param>
    protected virtual void OnPositionChanged(object? sender, ValueEventArgs<WINDOWPOS> e) => PositionChanged?.Invoke(sender, e);

    /// <summary>
    /// Raises the <see cref="Resized"/> event.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">An <see cref="EventArgs"/> instance containing the event data.</param>
    protected virtual void OnResized(object? sender, EventArgs e) => Resized?.Invoke(sender, e);

    /// <summary>
    /// Invoked when the window is destroyed, allowing derived classes to handle the destruction event.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">An <see cref="EventArgs"/> instance containing the event data.</param>
    protected virtual void OnDestroyed(object? sender, EventArgs e) => Destroyed?.Invoke(sender, e);

    /// <summary>
    /// Raises the <see cref="Moved"/> event.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">An <see cref="EventArgs"/> instance containing the event data.</param>
    protected virtual void OnMoved(object? sender, EventArgs e) => Moved?.Invoke(sender, e);

    /// <summary>
    /// Raises the <see cref="Moving"/> event to notify subscribers that a movement operation is occurring.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">A <see cref="ValueEventArgs{RECT}"/> instance containing the updated rectangle value associated with the
    /// movement.</param>
    protected virtual void OnMoving(object? sender, ValueEventArgs<RECT> e) => Moving?.Invoke(sender, e);

    /// <summary>
    /// Raises the <see cref="MonitorChanged"/> event.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">An <see cref="EventArgs"/> instance containing the event data.</param>
    protected virtual void OnMonitorChanged(object? sender, EventArgs e) => MonitorChanged?.Invoke(sender, e);

    /// <summary>
    /// Raises the <see cref="HandleCreated"/> event.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">An <see cref="EventArgs"/> instance containing the event data.</param>
    protected virtual void OnHandleCreated(object? sender, EventArgs e) => HandleCreated?.Invoke(sender, e);

    /// <summary>
    /// Raises the <see cref="DpiChangedAfterParent"/> event after the parent window's DPI change has been processed.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">An <see cref="EventArgs"/> instance containing the event data.</param>
    protected virtual void OnDpiChangedAfterParent(object sender, EventArgs e) => DpiChangedAfterParent?.Invoke(sender, e);

    /// <summary>
    /// Raises the <see cref="DpiChangedBeforeParent"/> event before the parent window's DPI change is processed.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">An <see cref="EventArgs"/> instance containing the event data.</param>
    protected virtual void OnDpiChangedBeforeParent(object sender, EventArgs e) => DpiChangedBeforeParent?.Invoke(sender, e);

    /// <summary>
    /// Invoked when the closing event is triggered.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">An instance of <see cref="ClosingEventArgs"/> containing event data.</param>
    protected virtual void OnClosing(object? sender, ClosingEventArgs e) => Closing?.Invoke(sender, e);

    /// <summary>
    /// Raises the <see cref="DpiChanged"/> event when the DPI setting of the application changes.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">A <see cref="DpiChangedEventArgs"/> instance containing the event data.</param>
    protected virtual void OnDpiChanged(object sender, DpiChangedEventArgs e) => DpiChanged?.Invoke(sender, e);

    /// <summary>
    /// Raises the <see cref="ThemeDpiEvent"/> event with the specified sender and event data.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="ThemeDpiEventArgs"/> containing the event data.</param>
    protected virtual internal void OnThemeDpiEvent(object? sender, ThemeDpiEventArgs e) => ThemeDpiEvent?.Invoke(sender, e);

    /// <summary>
    /// Displays or modifies the visibility state of the window.
    /// </summary>
    /// <param name="command">The command specifying how the window's visibility should be changed. The default is <see
    /// cref="SHOW_WINDOW_CMD.SW_SHOW"/>.</param>
    /// <returns><see langword="true"/> if the operation succeeds; otherwise, <see langword="false"/>.</returns>
    public virtual bool Show(SHOW_WINDOW_CMD command = SHOW_WINDOW_CMD.SW_SHOW) => Native.Show(command);

    /// <summary>
    /// Hides the window.
    /// </summary>
    /// <returns><see langword="true"/> if the operation succeeds; otherwise, <see langword="false"/>.</returns>
    public bool Hide() => Native.Show(SHOW_WINDOW_CMD.SW_HIDE);

    /// <summary>
    /// Moves the window to the specified coordinates.
    /// </summary>
    /// <param name="x">The x-coordinate to move the window to.</param>
    /// <param name="y">The y-coordinate to move the window to.</param>
    /// <returns><see langword="true"/> if the window was successfully moved; otherwise, <see langword="false"/>.</returns>
    public bool Move(int x, int y) => Native.Move(x, y);

    /// <summary>
    /// Centers the window on the screen.
    /// </summary>
    /// <returns><see langword="true"/> if the operation succeeds; otherwise, <see langword="false"/>.</returns>
    public bool Center() => Native.Center();

    /// <summary>
    /// Centers the window on the screen or relative to an alternate owner window.
    /// </summary>
    /// <param name="alternateOwner">The handle to an alternate owner window. If specified, the window will be centered relative to this owner.</param>
    /// <returns><see langword="true"/> if the window was successfully centered; otherwise, <see langword="false"/>.</returns>
    public bool Center(HWND alternateOwner) => Native.Center(alternateOwner);

    /// <summary>
    /// Attempts to bring the window to the foreground.
    /// </summary>
    /// <returns><see langword="true"/> if the operation successfully brings the window to the foreground; otherwise, <see
    /// langword="false"/>.</returns>
    public bool SetForeground() => Native.SetForeground();

    /// <summary>
    /// Retrieves the monitor associated with the window, based on the specified flags.
    /// </summary>
    /// <param name="flags">A value that specifies the criteria for retrieving the monitor.  The default is <see
    /// cref="MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONULL"/>.</param>
    /// <returns>The <see cref="Monitor"/> object associated with the specified flags, or <see langword="null"/>  if no monitor
    /// matches the criteria.</returns>
    public Monitor? GetMonitor(MONITOR_FROM_FLAGS flags = MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONULL) => Native?.GetMonitor(flags);

    /// <summary>
    /// Enables the blur effect behind the window.
    /// </summary>
    public void EnableBlurBehind() => Native.EnableBlurBehind();

    /// <summary>
    /// Resizes the window to the specified width and height.
    /// </summary>
    /// <param name="width">The new width of the window. Must be a positive integer.</param>
    /// <param name="height">The new height of the window. Must be a positive integer.</param>
    /// <returns><see langword="true"/> if the resize operation was successful; otherwise, <see langword="false"/>.</returns>
    public bool Resize(int width, int height) => Native.Resize(width, height);
#if !NETFRAMEWORK
    /// <summary>
    /// Brings the window to the top of the Z-order.
    /// </summary>
    /// <returns><see langword="true"/> if the operation succeeds; otherwise, <see langword="false"/>.</returns>
    public bool BringWindowToTop() => Native.BringWindowToTop();
#endif

    /// <summary>
    /// Moves the window to the specified coordinates and resizes it to the specified dimensions.
    /// </summary>
    /// <param name="x">The new x-coordinate of the window.</param>
    /// <param name="y">The new y-coordinate of the window.</param>
    /// <param name="width">The new width of the window. Must be greater than zero.</param>
    /// <param name="height">The new height of the window. Must be greater than zero.</param>
    /// <returns><see langword="true"/> if the operation succeeds; otherwise, <see langword="false"/>.</returns>
    public bool MoveAndResize(int x, int y, int width, int height) => Native.MoveAndResize(x, y, width, height);

    /// <summary>
    /// Moves and resizes the window to the specified rectangular bounds.
    /// </summary>
    /// <param name="rect">The new bounds for the window, specified as a <see cref="D2D_RECT_U"/> structure.</param>
    /// <returns><see langword="true"/> if the operation succeeds; otherwise, <see langword="false"/>.</returns>
    public bool MoveAndResize(D2D_RECT_U rect) => Native.MoveAndResize(rect);

    /// <summary>
    /// Moves and resizes the window to the specified rectangular bounds.
    /// </summary>
    /// <param name="rect">The new bounds for the window, specified as a <see cref="D2D_RECT_U"/> structure.</param>
    /// <returns><see langword="true"/> if the operation succeeds; otherwise, <see langword="false"/>.</returns>
    public bool MoveAndResize(D2D_RECT_F rect) => Native.MoveAndResize(rect);

    /// <summary>
    /// Moves and resizes the window to the specified rectangular bounds.
    /// </summary>
    /// <param name="rect">The new bounds for the window, specified as a <see cref="D2D_RECT_U"/> structure.</param>
    /// <returns><see langword="true"/> if the operation succeeds; otherwise, <see langword="false"/>.</returns>
    public bool MoveAndResize(RECT rect) => Native.MoveAndResize(rect);

    /// <summary>
    /// Converts a point from screen coordinates to client-area coordinates.
    /// </summary>
    /// <param name="pt">The point in screen coordinates to be converted.</param>
    /// <returns>A <see cref="POINT"/> structure representing the converted point in client-area coordinates.</returns>
    public POINT ScreenToClient(POINT pt) => Native.ScreenToClient(pt);

    /// <summary>
    /// Converts a point from client coordinates to screen coordinates.
    /// </summary>
    /// <param name="pt">The point in client coordinates to be converted.</param>
    /// <returns>A <see cref="POINT"/> structure representing the point in screen coordinates.</returns>
    public POINT ClientToScreen(POINT pt) => Native.ClientToScreen(pt);

    /// <summary>
    /// Converts a rectangle from client coordinates to screen coordinates.
    /// </summary>
    /// <param name="pt">The rectangle, specified in client coordinates, to be converted.</param>
    /// <returns>A <see cref="D2D_RECT_F"/> representing the rectangle in screen coordinates.</returns>
    public D2D_RECT_F ClientToScreen(D2D_RECT_F pt) => new(Native.ClientToScreen(pt.LeftTop), Native.ClientToScreen(pt.RightBottom));

    /// <summary>
    /// Converts a rectangle from screen coordinates to client coordinates.
    /// </summary>
    /// <param name="pt">The rectangle, specified in screen coordinates, to be converted.</param>
    /// <returns>A <see cref="D2D_RECT_F"/> representing the rectangle in client coordinates.</returns>
    public D2D_RECT_F ScreenToClient(D2D_RECT_F pt) => new(Native.ScreenToClient(pt.LeftTop), Native.ScreenToClient(pt.RightBottom));

    /// <summary>
    /// Converts a rectangle's coordinates from screen space to client space.
    /// </summary>
    /// <param name="pt">The rectangle, specified in screen coordinates, to be converted.</param>
    /// <returns>A <see cref="RECT"/> representing the rectangle in client coordinates.</returns>
    public RECT ScreenToClient(RECT pt)
    {
        var lt = Native.ScreenToClient(pt.LeftTop);
        var rb = Native.ScreenToClient(pt.RightBottom);
        return new(lt.x, lt.y, rb.x, rb.y);
    }

    /// <summary>
    /// Converts a rectangle from client coordinates to screen coordinates.
    /// </summary>
    /// <param name="pt">The rectangle, specified in client coordinates, to convert to screen coordinates.</param>
    /// <returns>A <see cref="RECT"/> structure representing the rectangle in screen coordinates.</returns>
    public RECT ClientToScreen(RECT pt)
    {
        var lt = Native.ClientToScreen(pt.LeftTop);
        var rb = Native.ClientToScreen(pt.RightBottom);
        return new(lt.x, lt.y, rb.x, rb.y);
    }

    /// <summary>
    /// Moves the window by the specified relative offsets along the X and Y axes.
    /// </summary>
    /// <param name="x">The horizontal offset, in pixels, to move the window. Positive values move the window to the right, and negative
    /// values move it to the left.</param>
    /// <param name="y">The vertical offset, in pixels, to move the window. Positive values move the window downward, and negative
    /// values move it upward.</param>
    public void RelativeMove(int x, int y)
    {
        var wr = WindowRect;
        Move(wr.left + x, wr.top + y);
    }

    /// <summary>
    /// Resizes the client area of the window to the specified dimensions.
    /// </summary>
    /// <param name="width">The desired width of the client area, in pixels.</param>
    /// <param name="height">The desired height of the client area, in pixels.</param>
    public void ResizeClient(int width, int height)
    {
        var wr = WindowRect;
        var cr = ClientRect;
        Native.Resize(width + (wr.Width - cr.Width), height + (wr.Height - cr.Height));
    }

    private void ResizeClientToContent(int width, int height)
    {
        var anchor = ContentResizeAnchor;
        if (anchor == ContentResizeAnchor.TopLeft || _isInSizeMove || IsIconic || IsZoomed || Monitor?.WorkingArea is not RECT work)
        {
            ResizeClient(width, height);
            return;
        }

        var wr = WindowRect;
        var cr = ClientRect;
        var windowWidth = width + (wr.Width - cr.Width);
        var windowHeight = height + (wr.Height - cr.Height);
        if (windowWidth == wr.Width && windowHeight == wr.Height)
            return;

        var right = anchor switch
        {
            ContentResizeAnchor.TopRight or ContentResizeAnchor.BottomRight => true,
            ContentResizeAnchor.NearestCorner => wr.left + wr.Width / 2 > work.left + work.Width / 2,
            _ => false,
        };

        var bottom = anchor switch
        {
            ContentResizeAnchor.BottomLeft or ContentResizeAnchor.BottomRight => true,
            ContentResizeAnchor.NearestCorner => wr.top + wr.Height / 2 > work.top + work.Height / 2,
            _ => false,
        };

        var x = right ? wr.right - windowWidth : wr.left;
        var y = bottom ? wr.bottom - windowHeight : wr.top;
        x = Math.Max(work.left, Math.Min(x, work.right - windowWidth));
        y = Math.Max(work.top, Math.Min(y, work.bottom - windowHeight));
        MoveAndResize(x, y, windowWidth, windowHeight);
    }

    /// <summary>
    /// Closes the window by sending a close message.
    /// </summary>
    /// <returns><see langword="true"/> if the close message was successfully sent; otherwise, <see langword="false"/>.</returns>
    public bool Close()
    {
        if (!_native.IsValueCreated)
            return false;

        return _native.Value.PostMessage(MessageDecoder.WM_CLOSE);
    }

    /// <summary>
    /// Releases resources associated with the window and performs cleanup operations.
    /// </summary>
    /// <returns><see langword="true"/> if the native resource was successfully destroyed; otherwise, <see langword="false"/>.</returns>
    public bool Destroy()
    {
        Interlocked.Exchange(ref _icon, null)?.Dispose();
        if (!_native.IsValueCreated)
            return false;

        return _native.Value.Destroy();
    }

    /// <summary>
    /// Executes the specified action on the main UI thread, either synchronously or as a new task.
    /// </summary>
    /// <param name="action">The action to execute. This parameter cannot be <see langword="null"/>.</param>
    /// <param name="startNew">A value indicating whether to start the action as a new task. If <see langword="false"/>,  and the current
    /// thread is the main thread, the action is executed synchronously.</param>
    /// <param name="options">The task creation options to use if a new task is started. Defaults to <see cref="TaskCreationOptions.None"/>.</param>
    /// <param name="cancellationToken">A cancellation token to observe while waiting for the task to complete. Defaults to <see
    /// cref="CancellationToken.None"/>.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation. If the action is executed synchronously,  the
    /// returned task is already completed.</returns>
    public virtual Task RunTaskOnMainThread(Action action, bool startNew = false, TaskCreationOptions options = TaskCreationOptions.None, CancellationToken cancellationToken = default)
    {
        ExceptionExtensions.ThrowIfNull(action, nameof(action));
        if (!startNew && IsRunningAsMainThread)
        {
            action();
            return Task.CompletedTask;
        }

        return Task.Factory.StartNew(action, cancellationToken, options, _scheduler);
    }

    /// <summary>
    /// Executes the specified function on the main thread and returns its result.
    /// </summary>
    /// <typeparam name="T">The type of the result returned by the function.</typeparam>
    /// <param name="action">The function to execute. This parameter cannot be <see langword="null"/>.</param>
    /// <param name="startNew">A value indicating whether to force the function to run as a new task, even if already on the main thread. If
    /// <see langword="false"/>, the function will execute immediately if the current thread is the main thread.</param>
    /// <param name="options">The task creation options to use when starting a new task. Defaults to <see cref="TaskCreationOptions.None"/>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests. Defaults to <see cref="CancellationToken.None"/>.</param>
    /// <returns>A task that represents the asynchronous operation. The task's result is the value returned by the function.</returns>
    public virtual async Task<T> RunTaskOnMainThread<T>(Func<T> action, bool startNew = false, TaskCreationOptions options = TaskCreationOptions.None, CancellationToken cancellationToken = default)
    {
        ExceptionExtensions.ThrowIfNull(action, nameof(action));
        if (!startNew && IsRunningAsMainThread)
            return action();

        return await Task.Factory.StartNew(action, cancellationToken, options, _scheduler);
    }

    /// <summary>
    /// Executes the specified asynchronous task on the main thread.
    /// </summary>
    /// <typeparam name="T">The type of the result produced by the asynchronous task.</typeparam>
    /// <param name="action">The asynchronous task to execute. This parameter cannot be <see langword="null"/>.</param>
    /// <param name="startNew">A value indicating whether to force the creation of a new task, even if the current thread is already the main
    /// thread. If <see langword="false"/>, the task will execute directly if the current thread is the main thread.</param>
    /// <param name="options">The task creation options to use when starting a new task. Defaults to <see cref="TaskCreationOptions.None"/>.</param>
    /// <param name="cancellationToken">A cancellation token that can be used to cancel the task. Defaults to <see cref="CancellationToken.None"/>.</param>
    /// <returns>A task that represents the asynchronous operation. The task's result is the value returned by the <paramref
    /// name="action"/>.</returns>
    public virtual Task<T> RunTaskOnMainThread<T>(Func<Task<T>> action, bool startNew = false, TaskCreationOptions options = TaskCreationOptions.None, CancellationToken cancellationToken = default)
    {
        ExceptionExtensions.ThrowIfNull(action, nameof(action));
        if (!startNew && IsRunningAsMainThread)
            return action();

        var task = Task.Factory.StartNew(action, cancellationToken, options, _scheduler);
        return task.Unwrap();
    }

    private string? _lastClipFrameKey;
    internal bool _viewOrdersDirty;

    internal void EnsureViewOrders()
    {
        if (!_viewOrdersDirty)
            return;

        _viewOrdersDirty = false;
        ResetViewOrders(0);
    }

    /// <summary>
    /// Clips the window frame to exclude the area occupied by the title bar buttons  (e.g., minimize, maximize, close)
    /// when the window is in merged frame mode.
    /// </summary>
    protected virtual void ClipFrame()
    {
        if (WindowsFrameMode == WindowsFrameMode.Merged)
        {
            // create a special clip so that min/max/close buttons are not blurred
            //
            // +---------+
            // |         | btns
            // |         +-----+
            // |               |
            // |               |
            // +---------------+
            //

            var titleBarInfo = Native.GetTITLEBARINFOEX();
            var buttonsWidth = titleBarInfo.rgrectCloseButton.Width + titleBarInfo.rgrectHelpButton.Width + titleBarInfo.rgrectMaximizeButton.Width + titleBarInfo.rgrectMinimizeButton.Width;
            var buttonsHeight = Math.Max(Math.Max(Math.Max(Math.Max(0, titleBarInfo.rgrectCloseButton.Height), titleBarInfo.rgrectHelpButton.Height), titleBarInfo.rgrectMaximizeButton.Height), titleBarInfo.rgrectMinimizeButton.Height);
            if (buttonsWidth > 0 && buttonsHeight > 0)
            {
                buttonsHeight++; // REVIEW: is this always 1?

                var rc = WindowRect.ToD2D_RECT_F();
                var key = "ClipFrame" + rc.Size.ToString() + "\0" + buttonsWidth + "\0" + buttonsHeight;
                if (_lastClipFrameKey == key && CompositionVisual?.Clip != null)
                    return;

                using var path = Application.CurrentResourceManager.D2DFactory.CreatePathGeometry();

                using (var sink = path.Open())
                {
                    using (var rect1 = Application.CurrentResourceManager.D2DFactory.CreateRectangleGeometry(new D2D_RECT_F(rc.Size).Deflate(1)))
                    using (var rect2 = Application.CurrentResourceManager.D2DFactory.CreateRectangleGeometry(new D2D_RECT_F(rc.Width - buttonsWidth, 0, new D2D_SIZE_F(buttonsWidth, buttonsHeight))))
                    {
                        rect1.Object.CombineWithGeometry(rect2.Object, D2D1_COMBINE_MODE.D2D1_COMBINE_MODE_EXCLUDE, IntPtr.Zero, 0, sink.Object).ThrowOnError();
                    }
                    sink.Object.Close();
                }

                var geoSource = new GeometrySource2D(key) { Geometry = path.Object };
                var geo = Compositor!.CreatePathGeometry(new CompositionPath(geoSource));
                var oldClip = CompositionVisual!.Clip;
                CompositionVisual.Clip = Compositor.CreateGeometricClip(geo);
                oldClip?.Dispose();
                _lastClipFrameKey = key;
            }
        }
    }

    /// <inheritdoc/>
    protected override void Render()
    {
        base.Render();
        ClipFrame();
    }

    /// <summary>
    /// Processes Windows messages sent to the window and provides an opportunity to handle them.
    /// </summary>
    /// <param name="msg">The message identifier indicating the type of message being sent.</param>
    /// <param name="wParam">Additional message information. The content of this parameter depends on the value of <paramref name="msg"/>.</param>
    /// <param name="lParam">Additional message information. The content of this parameter depends on the value of <paramref name="msg"/>.</param>
    /// <param name="handled">When this method returns, contains a value indicating whether the message was handled. Set to <see
    /// langword="true"/> if the message was handled; otherwise, <see langword="false"/>.</param>
    /// <returns>The result of the message processing. If the message is not handled, returns <see cref="LRESULT.Null"/>.</returns>
    protected virtual LRESULT WindowProc(uint msg, WPARAM wParam, LPARAM lParam, out bool handled)
    {
        var windowMessage = WindowMessage;
        if (windowMessage != null)
        {
            var e = new WindowMessageEventArgs(Handle, msg, wParam, lParam);
            OnWindowMessage(this, e);
            if (e.Handled)
            {
                handled = true;
                return e.Result;
            }
        }

        handled = false;
        return LRESULT.Null;
    }

    /// <summary>
    /// Ensures that the specified width and height do not exceed the maximum allowable bitmap size.
    /// </summary>
    /// <param name="width">The width of the bitmap. If it exceeds the maximum size, it will be clamped to the maximum value.</param>
    /// <param name="height">The height of the bitmap. If it exceeds the maximum size, it will be clamped to the maximum value.</param>
    public static void ClampMaxBitmapSize(ref float width, ref float height)
    {
        if (width > MaximumBitmapSize)
        {
            width = MaximumBitmapSize;
        }

        if (height > MaximumBitmapSize)
        {
            height = MaximumBitmapSize;
        }
    }

    /// <summary>
    /// Ensures that the dimensions of the specified vector do not exceed the maximum allowable bitmap size.
    /// </summary>
    /// <param name="bounds">A reference to a <see cref="Vector2"/> representing the dimensions to be clamped.  If either the X or Y
    /// component exceeds the maximum bitmap size, it will be adjusted to the maximum value.</param>
    public static void ClampMaxBitmapSize(ref Vector2 bounds)
    {
        if (bounds.X > MaximumBitmapSize)
        {
            bounds.X = MaximumBitmapSize;
        }

        if (bounds.Y > MaximumBitmapSize)
        {
            bounds.Y = MaximumBitmapSize;
        }
    }

    /// <summary>
    /// Clamps the X and Y components of the specified vector to the maximum allowable bitmap size.
    /// </summary>
    /// <param name="bounds">A reference to the <see cref="Vector3"/> whose X and Y components will be clamped.  The Z component remains
    /// unchanged.</param>
    public static void ClampMaxBitmapSize(ref Vector3 bounds)
    {
        if (bounds.X > MaximumBitmapSize)
        {
            bounds.X = MaximumBitmapSize;
        }

        if (bounds.Y > MaximumBitmapSize)
        {
            bounds.Y = MaximumBitmapSize;
        }
    }

    /// <summary>
    /// Ensures that the dimensions of the specified rectangle do not exceed the maximum allowable bitmap size.
    /// </summary>
    /// <param name="bounds">A reference to the rectangle whose dimensions will be clamped. If the width or height exceeds the maximum bitmap
    /// size, it will be adjusted to the maximum value.</param>
    public static void ClampMaxBitmapSize(ref D2D_RECT_F bounds)
    {
        if (bounds.Width > MaximumBitmapSize)
        {
            bounds.Width = MaximumBitmapSize;
        }

        if (bounds.Height > MaximumBitmapSize)
        {
            bounds.Height = MaximumBitmapSize;
        }
    }

    /// <summary>
    /// Ensures that the dimensions of a bitmap do not exceed the maximum allowable size.
    /// </summary>
    /// <param name="size">A reference to the <see cref="D2D_SIZE_F"/> structure representing the dimensions of the bitmap.  If the width
    /// or height exceeds the maximum allowable size, it will be clamped to that value.</param>
    public static void ClampMaxBitmapSize(ref D2D_SIZE_F size)
    {
        if (size.width > MaximumBitmapSize)
        {
            size.width = MaximumBitmapSize;
        }

        if (size.height > MaximumBitmapSize)
        {
            size.height = MaximumBitmapSize;
        }
    }

    /// <summary>
    /// Ensures that the dimensions of a bitmap do not exceed the maximum allowable size.
    /// </summary>
    /// <param name="size">A reference to a <see cref="D2D_SIZE_U"/> structure representing the dimensions of the bitmap. If either the
    /// width or height exceeds the maximum allowable size, it will be clamped to that value.</param>
    public static void ClampMaxBitmapSize(ref D2D_SIZE_U size)
    {
        if (size.width > MaximumBitmapSize)
        {
            size.width = MaximumBitmapSize;
        }

        if (size.height > MaximumBitmapSize)
        {
            size.height = MaximumBitmapSize;
        }
    }

    /// <summary>
    /// Adjusts the dimensions of a bitmap to ensure they do not exceed the maximum allowable size.
    /// </summary>
    /// <param name="size">A reference to a <c>SIZE</c> structure representing the dimensions of the bitmap. The <c>width</c> and
    /// <c>height</c> (or <c>cx</c> and <c>cy</c>) fields will be clamped to the maximum allowable size if they exceed
    /// it.</param>
    public static void ClampMaxBitmapSize(ref SIZE size)
    {
#if NETFRAMEWORK
        if (size.width > MaximumBitmapSize)
        {
            size.width = MaximumBitmapSize;
        }

        if (size.height > MaximumBitmapSize)
        {
            size.height = MaximumBitmapSize;
        }
#else
        if (size.cx > MaximumBitmapSize)
        {
            size.cx = (int)MaximumBitmapSize;
        }

        if (size.cy > MaximumBitmapSize)
        {
            size.cy = (int)MaximumBitmapSize;
        }
#endif
    }

    private Caret GetCaret()
    {
        var caret = CreateCaret();
        caret.IsVisible = false;
        Children.Add(caret);
        return caret;
    }

    private NativeWindow GetNative()
    {
        NativeWindow.RegisterWindowClass(ClassName, ClassStyles, Marshal.GetFunctionPointerForDelegate(_windowProc), BackgroundBrush);
        var native = CreateNativeWindow();
        native.FrameChanged();
        native.DragDropGiveFeedback += OnNativeDragDropGiveFeedback;
        native.DragDropQueryContinue += OnNativeDragDropQueryContinue;
        native.DragDropTarget += OnNativeDragDropTarget;
        MonitorHandle = native.GetMonitorHandle(MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONULL);
        if (Theme.Initialize(native))
        {
            RunTaskOnMainThread(() => Invalidate(VisualPropertyInvalidateModes.Measure));
        }

        if (_tasks.Count > 0)
        {
            native.PostMessage(WM_PROCESS_TASKS);
        }
        return native;
    }

    private void OnNativeDragDropTarget(object? sender, DragDropTargetEventArgs e) => DragDropTarget?.Invoke(this, e);
    private void OnNativeDragDropQueryContinue(object? sender, DragDropQueryContinueEventArgs e) => DragDropQueryContinue?.Invoke(this, e);
    private void OnNativeDragDropGiveFeedback(object? sender, DragDropGiveFeedback e) => DragDropGiveFeedback?.Invoke(this, e);

    /// <summary>
    /// Raises the <see cref="PreviewKeyDown"/> event.
    /// </summary>
    /// <param name="sender">The source of the event, typically the visual that received the key input.</param>
    /// <param name="e">A <see cref="KeyEventArgs"/> that contains the event data, including information about the key that was pressed.</param>
    protected virtual void OnPreviewKeyDown(object? sender, KeyEventArgs e) => PreviewKeyDown?.Invoke(sender, e);

    /// <summary>
    /// Raises the <see cref="PreviewKeyUp"/> event.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="KeyEventArgs"/> instance containing the event data.</param>
    protected virtual void OnPreviewKeyUp(object? sender, KeyEventArgs e) => PreviewKeyUp?.Invoke(sender, e);

    /// <summary>
    /// Raises the <see cref="PreviewKeyPress"/> event.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">A <see cref="KeyPressEventArgs"/> that contains the event data.</param>
    protected virtual void OnPreviewKeyPress(object? sender, KeyPressEventArgs e) => PreviewKeyPress?.Invoke(sender, e);

    /// <summary>
    /// Raises the <see cref="WindowMessage"/> event.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="WindowMessageEventArgs"/> containing the event data.</param>
    protected virtual void OnWindowMessage(object? sender, WindowMessageEventArgs e) => WindowMessage?.Invoke(sender, e);

    /// <summary>
    /// Sends a key event to the associated event handler.
    /// </summary>
    /// <param name="e">The <see cref="KeyEventArgs"/> instance containing the event data. This parameter cannot be <see
    /// langword="null"/>.</param>
    public virtual void SendKeyEvent(KeyEventArgs e)
    {
        ExceptionExtensions.ThrowIfNull(e, nameof(e));
        OnKeyEvent(e);
    }

    /// <summary>
    /// Sends a key press event to the associated event handlers.
    /// </summary>
    /// <param name="e">The <see cref="KeyPressEventArgs"/> instance containing the event data. This parameter cannot be <see
    /// langword="null"/>.</param>
    public virtual void SendKeyPressEvent(KeyPressEventArgs e)
    {
        ExceptionExtensions.ThrowIfNull(e, nameof(e));
        OnKeyPressEvent(e);
    }

    /// <summary>
    /// Initiates a drag-and-drop operation using the specified visual, data object, and allowed effects.
    /// </summary>
    /// <param name="visual">The <see cref="Visual"/> that serves as the source of the drag-and-drop operation. This parameter cannot be <see
    /// langword="null"/>.</param>
    /// <param name="dataObject">The <see cref="IDataObject"/> containing the data to be dragged. This parameter cannot be <see
    /// langword="null"/>.</param>
    /// <param name="allowedEffects">A bitwise combination of <see cref="DROPEFFECT"/> values that specifies the permitted drag-and-drop operations.</param>
    /// <returns>The <see cref="DROPEFFECT"/> value indicating the result of the drag-and-drop operation.</returns>
    public virtual DROPEFFECT DoDragDrop(Visual visual, IDataObject dataObject, DROPEFFECT allowedEffects)
    {
        ExceptionExtensions.ThrowIfNull(visual, nameof(visual));
        ExceptionExtensions.ThrowIfNull(dataObject, nameof(dataObject));
        try
        {
            WiceCommons.DoDragDrop(dataObject, Native, allowedEffects, out var effect).ThrowOnError();
            return effect;
        }
        catch (Exception ex)
        {
            throw new WiceException("0028: Cannot enable drag & drop operations. Make sure the thread is initialized as an STA thread.", ex);
        }
    }

    internal void RegisterForDragDrop()
    {
        if (!Native.IsDropTarget)
        {
            Native.DragDrop += OnNativeDragDrop;
            Native.IsDropTarget = true;
        }
    }

    /// <summary>
    /// Handles native drag-and-drop events and dispatches them to intersecting visuals.
    /// </summary>
    /// <param name="sender">The source of the drag-and-drop event. This parameter may be <see langword="null"/>.</param>
    /// <param name="e">The <see cref="DragDropEventArgs"/> containing details about the drag-and-drop event, including its type and
    /// associated data.</param>
    protected virtual void OnNativeDragDrop(object? sender, DragDropEventArgs e)
    {
        if (e.Type == DragDropEventType.Leave)
        {
            foreach (var visual in _ddEntered)
            {
                visual.OnDragDrop(e);
            }
            _ddEntered.Clear();
            return;
        }

        Visual? entered = null;
        foreach (var visual in GetIntersectingVisuals(e.Point))
        {
            if (visual.AllowDrop)
            {
                if (e.Type == DragDropEventType.Over)
                {
                    if (_ddEntered.Add(visual))
                    {
                        // simulate enter
                        e.Type = DragDropEventType.Enter;
                    }
                }

                visual.OnDragDrop(e);
                if (e.Handled)
                {
                    entered = visual;
                    clearNotEntered();
                    return;
                }
            }
        }
        e.Effect = DROPEFFECT.DROPEFFECT_NONE;
        clearNotEntered();
        _ddEntered.Clear();

        void clearNotEntered()
        {
            if (_ddEntered.Count == 0)
                return;

            var leaveArgs = new DragDropEventArgs(DragDropEventType.Leave);
            List<Visual>? toRemove = null;
            foreach (var visual in _ddEntered)
            {
                if (visual == entered)
                    continue;

                visual.OnDragDrop(leaveArgs);
                toRemove ??= [];
                toRemove.Add(visual);
            }

            if (toRemove != null)
            {
                foreach (var visual in toRemove)
                {
                    _ddEntered.Remove(visual);
                }
            }
        }
    }

    private static uint GetMaximumBitmapSize()
    {
        var window = Application.Current?.Windows.FirstOrDefault() ?? Application.AllWindows.FirstOrDefault();
        if (window == null)
        {
            // early call, use default (experience) value
            _maximumBitmapSize = new Lazy<uint>(GetMaximumBitmapSize, true);
            return 16384;
        }

        using var surface = window.CompositionDevice.CreateDrawingSurface(new Size(1, 1), DirectXPixelFormat.B8G8R8A8UIntNormalized, DirectXAlphaMode.Premultiplied);
        using var interop = surface.AsComObject<ICompositionDrawingSurfaceInterop>();
        try
        {
            using var dc = interop.BeginDraw<ID2D1DeviceContext>();
            return dc.Object.GetMaximumBitmapSize();
        }
        finally
        {
            interop.EndDraw();
        }
    }

    /// <summary>
    /// Retrieves the most suitable DirectX Graphics Infrastructure (DXGI) adapter for rendering.
    /// </summary>
    /// <returns>An <see cref="IComObject{IDXGIAdapter1}"/> representing the selected DXGI adapter, or <see langword="null"/> if
    /// no adapters are available.</returns>
    protected virtual IComObject<IDXGIAdapter1>? GetAdapter()
    {
        using var fac = DXGIFunctions.CreateDXGIFactory1();
        var adapter = fac.EnumAdapters1().FirstOrDefault(a => !((DXGI_ADAPTER_FLAG)a.GetDesc1().Flags).HasFlag(DXGI_ADAPTER_FLAG.DXGI_ADAPTER_FLAG_SOFTWARE) && a.EnumOutputs<IDXGIOutput1>().Any());
        adapter ??= fac.EnumAdapters1().FirstOrDefault();
        return adapter;
    }

    /// <summary>
    /// Creates and initializes a Direct3D 11 device using the specified DXGI adapter and device creation flags.
    /// </summary>
    /// <returns>An <see cref="IComObject{ID3D11Device}"/> representing the created Direct3D 11 device.</returns>
    protected virtual IComObject<ID3D11Device> CreateD3D11Device()
    {
        using var fac = DXGIFunctions.CreateDXGIFactory1();
        using var adapter = GetAdapter();
        if (adapter == null)
            throw new WiceException("0024: Cannot find  a suitable DXGI adapter.");

        var flags = CreateDeviceFlags;
        var device = D3D11Functions.D3D11CreateDevice(adapter.Object, D3D_DRIVER_TYPE.D3D_DRIVER_TYPE_UNKNOWN, flags);
        var mt = device.Cast<ID3D11Multithread>();
        mt?.Object.SetMultithreadProtected(true);
        return device;
    }

    /// <summary>
    /// Creates and returns a Direct2D device that can be used for rendering operations.
    /// </summary>
    /// <returns>An <see cref="IComObject{T}"/> containing the created <see cref="ID2D1Device1"/> instance.</returns>
    protected virtual IComObject<ID2D1Device1> Create2D1Device()
    {
        var dxDev = _d3D11Device.Value.Cast<IDXGIDevice1>()!; // we don't dispose or we dispose the whole device
        Application.CurrentResourceManager.D2DFactory.Object.CreateDevice(dxDev.Object, out var dev).ThrowOnError();
        return new ComObject<ID2D1Device1>((ID2D1Device1)dev);
    }

    /// <summary>
    /// Creates and returns a new <see cref="CompositionGraphicsDevice"/> instance for rendering composition visuals.
    /// </summary>
    /// <returns>A <see cref="CompositionGraphicsDevice"/> instance that can be used for rendering composition visuals.</returns>
    public virtual CompositionGraphicsDevice CreateCompositionDevice()
    {
        using var interop = CompositorController.Compositor.AsComObject<ICompositorInterop>();
        var d2d1 = _d2D1Device.Value;
#if NETFRAMEWORK
        var hr = interop.Object.CreateGraphicsDevice(d2d1.Object, out var unk);
        if (hr.Value < 0)
        {
            try
            {
                throw hr.GetException();
            }
            catch (Exception e)
            {
                Application.AddError(e);
            }
            return null!;
        }

        try
        {
            var dev = unk.WinRTCast<CompositionGraphicsDevice>();
            if (dev != null)
            {
                dev.RenderingDeviceReplaced += OnRenderingDeviceReplaced;
            }
            return dev;
        }
        finally
        {
            if (unk != IntPtr.Zero)
            {
                Marshal.Release(unk);
            }
        }
#else
        return ComObject.WithComInstance(d2d1.Object, devUnk =>
        {
            var hr = interop.Object.CreateGraphicsDevice(devUnk, out var unk);
            if (hr.Value < 0)
            {
                try
                {
                    throw hr.GetException()!;
                }
                catch (Exception e)
                {
                    Application.AddError(e);
                }
                return null!;
            }

            try
            {
                var dev = WinRT.MarshalInterface<CompositionGraphicsDevice>.FromAbi(unk);
                dev.RenderingDeviceReplaced += OnRenderingDeviceReplaced;
                return dev;
            }
            finally
            {
                if (unk != 0)
                {
                    Marshal.Release(unk);
                }
            }
        });
#endif
    }

    internal int _renderingDeviceGeneration;

    /// <summary>
    /// Handles GPU device-lost events by recreating Direct3D/Direct2D devices and rebinding the composition graphics device.
    /// </summary>
    /// <param name="sender">The composition graphics device whose rendering device was replaced.</param>
    /// <param name="args">Event arguments.</param>
    protected virtual void OnRenderingDeviceReplaced(CompositionGraphicsDevice sender, RenderingDeviceReplacedEventArgs args)
    {
        try
        {
            Interlocked.Increment(ref _renderingDeviceGeneration);
            if (_d2D1Device.IsValueCreated)
            {
                _d2D1Device.Value.Dispose();
            }

            if (_d3D11Device.IsValueCreated)
            {
                _d3D11Device.Value.Dispose();
            }

            _d3D11Device = new Lazy<IComObject<ID3D11Device>>(CreateD3D11Device);
            _d2D1Device = new Lazy<IComObject<ID2D1Device1>>(Create2D1Device);

            var d2d1 = _d2D1Device.Value;
            using var interop = sender.AsComObject<ICompositionGraphicsDeviceInterop>();
#if NETFRAMEWORK
            interop.Object.SetRenderingDevice(d2d1.Object).ThrowOnError();
#else
            ComObject.WithComInstance(d2d1.Object, devUnk => interop.Object.SetRenderingDevice(devUnk).ThrowOnError());
#endif

            UpdateFrameVisual();
            Invalidate(VisualPropertyInvalidateModes.Measure);
        }
        catch (Exception ex)
        {
            Application.Trace("RenderingDeviceReplaced recovery failed: " + ex);
        }
    }

    /// <inheritdoc/>
    protected override ContainerVisual CreateCompositionVisual() => throw new NotSupportedException();

    /// <summary>
    /// Creates and returns a new <see cref="ContainerVisual"/> instance.
    /// </summary>
    /// <param name="compositor">The <see cref="Compositor"/> used to create the visual. Cannot be <see langword="null"/>.</param>
    /// <returns>A <see cref="ContainerVisual"/> created by the specified <see cref="Compositor"/>.</returns>
    protected virtual ContainerVisual CreateFrameVisual(Compositor compositor) => compositor.CreateSpriteVisual();

    /// <summary>
    /// Creates and returns a new <see cref="ContainerVisual"/> instance associated with the specified <see
    /// cref="Compositor"/>.
    /// </summary>
    /// <param name="compositor">The <see cref="Compositor"/> used to create the visual. Cannot be <see langword="null"/>.</param>
    /// <returns>A <see cref="ContainerVisual"/> created by the specified <see cref="Compositor"/>.</returns>
    protected virtual ContainerVisual CreateWindowVisual(Compositor compositor) => compositor.CreateSpriteVisual();

    /// <summary>
    /// Creates and initializes a new instance of the <see cref="CompositorController"/> class.
    /// </summary>
    /// <returns>A fully initialized <see cref="CompositorController"/> instance.</returns>
    protected virtual CompositorController CreateCompositorController()
    {
        var controller = new CompositorController();
        controller.CommitNeeded += OnCompositorControllerCommitNeeded;

#if NETFRAMEWORK
        var interop = controller.Compositor.ComCast<ICompositorDesktopInterop>();
        interop.CreateDesktopWindowTarget(Native.Handle, UseTopCompositionVisualTree, out var target).ThrowOnError();
        _compositionTarget = new ComObject<ICompositionTarget>((ICompositionTarget)target);
        CompositionVisual = CreateWindowVisual(controller.Compositor);
        if (CompositionVisual == null)
            throw new InvalidOperationException();

        FrameVisual = CreateFrameVisual(controller.Compositor);
        if (FrameVisual == null)
            throw new InvalidOperationException();

        FrameVisual.Children.InsertAtTop(CompositionVisual);
        _compositionTarget.Object.Root = FrameVisual;

#else
        using var interop = controller.Compositor.AsComObject<ICompositorDesktopInterop>();
        interop.Object.CreateDesktopWindowTarget(Native.Handle, UseTopCompositionVisualTree, out var target).ThrowOnError();
        try
        {
            _compositionTarget = WinRT.MarshalInspectable<CompositionTarget>.FromAbi(target);
        }
        finally
        {
            if (target != 0)
            {
                Marshal.Release(target);
            }
        }
        CompositionVisual = CreateWindowVisual(controller.Compositor);
        if (CompositionVisual == null)
            throw new InvalidOperationException();

        FrameVisual = CreateFrameVisual(controller.Compositor);
        if (FrameVisual == null)
            throw new InvalidOperationException();

        FrameVisual.Children.InsertAtTop(CompositionVisual);
        _compositionTarget.Root = FrameVisual;
#endif

#if DEBUG
        FrameVisual.Comment = "frame";
#endif
        RunTaskOnMainThread(() =>
        {
            // make sure nothing happens during CompositorController lazy creation
            OnAttachedToComposition(this, EventArgs.Empty);
        }, true);
        return controller;
    }

    /// <summary>
    /// Updates the visual representation of the window frame, including its size, brush, and appearance.
    /// </summary>
    protected virtual void UpdateFrameVisual()
    {
        if (FrameVisual == null)
        {
            _ = CompositorController; // trigger creation
        }

        var cr = ClientRect;
        var cs = cr.Size;
        ClampMaxBitmapSize(ref cs);
        FrameVisual!.Size = cs.ToVector2();

        if (WindowsFrameMode == WindowsFrameMode.Standard)
            return;

        if (FrameVisual is not SpriteVisual sprite)
            return;

        if (cs.IsEmpty)
            return;

        if (sprite.Brush != null)
        {
            var oldBrush = sprite.Brush;
            sprite.Brush = null;
            if (oldBrush is CompositionSurfaceBrush sb && sb.Surface is CompositionDrawingSurface ds)
            {
                ds.Dispose();
            }
            oldBrush.Dispose();
        }

        var fs = FrameSize;
        var surface = CompositionDevice.CreateDrawingSurface(cs.ToSize(), DirectXPixelFormat.B8G8R8A8UIntNormalized, DirectXAlphaMode.Premultiplied);
        using (var interop = surface.AsComObject<ICompositionDrawingSurfaceInterop>())
        {
            try
            {
                using var dc = interop.BeginDraw();
                var rc = cr.ToD2D_RECT_F();
                RenderContext.WithRenderContext(dc, context =>
                {
                    // depending on context, this can be removed
                    dc.Clear(D3DCOLORVALUE.Transparent);

                    if (fs > 0)
                    {
                        using var frameBrush = context.CreateSolidColorBrush(FrameColor);
                        if (frameBrush != null)
                        {
                            dc.Object.DrawRectangle(rc, frameBrush.Object, fs * 2, null);
                        }
                    }
                });
            }
            finally
            {
                interop.EndDraw();
            }
        }

        if (Compositor != null)
        {
            var brush = Compositor.CreateSurfaceBrush(surface);
            sprite.Brush = brush;
        }
        else
        {
            surface.Dispose();
        }

        if (fs > 0)
        {
            Margin = fs;
        }
    }

    /// <summary>
    /// Handles the event triggered when the <see cref="CompositorController"/> requires a commit.
    /// </summary>
    /// <param name="sender">The <see cref="CompositorController"/> that triggered the event.</param>
    /// <param name="args">Additional event data. This parameter may be null depending on the event source.</param>
    protected virtual void OnCompositorControllerCommitNeeded(CompositorController sender, object args)
    {
        if (CompositorControllerAutoCommit)
        {
            sender.Commit();
        }
    }

    /// <summary>
    /// Executes the specified action while temporarily suspending the processing of invalidations.
    /// </summary>
    /// <param name="action">The action to execute while invalidations processing is suspended.</param>
    public virtual void WithInvalidationsProcessingSuspended(Action action)
    {
        ExceptionExtensions.ThrowIfNull(action, nameof(action));
        BeginSuspendInvalidations();
        try
        {
            action();
        }
        finally
        {
            EndSuspendInvalidations();
        }
    }

    internal void BeginSuspendInvalidations()
    {
        if (Interlocked.Increment(ref _invalidationsSuspended) == 1)
        {
            _suspendedInvalidations.Clear();
        }
    }

    internal void EndSuspendInvalidations()
    {
        if (Interlocked.Decrement(ref _invalidationsSuspended) == 0)
        {
            bool hasPending;
            lock (_lock)
            {
                if (!_suspendedInvalidations.IsEmpty)
                {
                    foreach (var invalidation in _suspendedInvalidations)
                    {
                        _invalidations.AddOrUpdate(invalidation.Key, invalidation.Value, (k, existing) =>
                            (int)invalidation.Value > (int)existing ? invalidation.Value : existing);
                    }
                    _suspendedInvalidations.Clear();
                }
                hasPending = !_invalidations.IsEmpty;
            }

            if (hasPending)
            {
                RequestRender();
            }
        }
    }

    private static readonly InvalidateReason _defaultInvalidateReason = new(typeof(Visual));
    private readonly List<KeyValuePair<Visual, InvalidateMode>> _pendingInvalidations = [];

    /// <summary>
    /// Invalidates the specified visual, marking it for re-rendering or other updates based on the provided modes and
    /// reason.
    /// </summary>
    /// <param name="visual">The visual element to be invalidated. This parameter cannot be <see langword="null"/>.</param>
    /// <param name="modes">The modes that specify the type of invalidation to apply to the visual.</param>
    /// <param name="reason">An optional reason for the invalidation, which can provide additional context for the operation. If not
    /// specified, a default reason is used.</param>
    public virtual void Invalidate(Visual visual, VisualPropertyInvalidateModes modes, InvalidateReason? reason = null)
    {
        ExceptionExtensions.ThrowIfNull(visual, nameof(visual));
        reason ??= _defaultInvalidateReason;

        if (_invalidationsSuspended > 0)
        {
            PrivateInvalidate(visual, modes, reason, false, _suspendedInvalidations);
        }
        else
        {
            PrivateInvalidate(visual, modes, reason, false, _invalidations);
        }

        if (!_invalidations.IsEmpty)
        {
            RequestRender();
        }
    }

    private static void PrivateInvalidate(
        Visual visual,
        VisualPropertyInvalidateModes modes,
        InvalidateReason reason,
        bool enableInvalidationStackDiagnostics,
        ConcurrentDictionary<Visual, InvalidateMode> invalidations)
    {
#if DEBUG
        if (enableInvalidationStackDiagnostics && visual is Window)
        {
            // get last 2 Window invalidate markers and compare frames between
            Change? first = null;
            Change? last = null;
            var lastCount = 0;
            var firstCount = 0;
            foreach (var change in Change.Changes.Reverse())
            {
                if (change.Property != Change.InvalidateMarker)
                {
                    if (last != null)
                    {
                        lastCount++;
                    }
                    else if (first != null)
                    {
                        firstCount++;
                    }
                    continue;
                }

                if (last == null)
                {
                    last = change;
                    continue;
                }
                else if (first == null)
                {
                    first = change;
                    continue;
                }
            }

            if (firstCount == lastCount && first != null && last != null)
            {
                if (firstCount == 0)
                    throw new WiceException("0020: Invalidate loop has been detected.");

                var same = true;
                for (var i = 0; i < lastCount; i++)
                {
                    if (!Change.Changes[first.Index + i + 1].IsSameAs(Change.Changes[last.Index + i + 1]))
                    {
                        same = false;
                        break;
                    }
                }

                if (same)
                    throw new WiceException("0021: Invalidate loop has been detected.");
            }
            _ = new Change(visual.GetType(), visual.Id, Change.InvalidateMarker, modes);
        }
#endif
        var mode = VisualProperty.GetInvalidateMode(modes);

        if (mode != InvalidateMode.Render && visual.Parent != null)
        {
            var parentMode = VisualProperty.GetParentInvalidateMode(modes);
            var parentModes = VisualProperty.ToInvalidateModes(parentMode);

            // some visuals (caret, scrollviewer, etc.) don't invalidate parent for some reason
            // 1. ask the children 
            var finalParentModes = visual.GetParentInvalidateModes(mode, parentModes, reason);

            // 2. ask the parent (parent wins)
            finalParentModes = visual.Parent.GetInvalidateModes(visual, mode, finalParentModes, reason);
            if (finalParentModes != VisualPropertyInvalidateModes.None)
            {
                var newReason = new ParentUpgradeInvalidateReason(visual.Parent.GetType(), visual.GetType(), InvalidateMode.None, finalParentModes, reason);
                PrivateInvalidate(visual.Parent, finalParentModes, newReason, enableInvalidationStackDiagnostics, invalidations);
            }
        }

        if (mode == InvalidateMode.None)
            return;

        if (mode != InvalidateMode.Render)
        {
            // if we find the same or higher action in any parent, we do nothing
            // if we find an "inferior" action in any parent, we upgrade parent
            for (var parent = visual.Parent; parent != null; parent = parent.Parent)
            {
                if (!invalidations.TryGetValue(parent, out var existingParentMode))
                    continue;

                if (mode == InvalidateMode.Measure)
                {
                    if (existingParentMode == InvalidateMode.Measure)
                        return;

                    var newReason = new ParentUpgradeInvalidateReason(visual.Parent!.GetType(), visual.GetType(), existingParentMode, VisualPropertyInvalidateModes.Measure, reason);
                    PrivateInvalidate(parent, VisualPropertyInvalidateModes.Measure, newReason, enableInvalidationStackDiagnostics, invalidations);
                    return;
                }

                if (mode == InvalidateMode.Arrange)
                {
                    if (existingParentMode == InvalidateMode.Measure || existingParentMode == InvalidateMode.Arrange)
                        return;

                    var newReason = new ParentUpgradeInvalidateReason(visual.Parent!.GetType(), visual.GetType(), existingParentMode, VisualPropertyInvalidateModes.Arrange, reason);
                    PrivateInvalidate(parent, VisualPropertyInvalidateModes.Arrange, newReason, enableInvalidationStackDiagnostics, invalidations);
                    return;
                }
            }
        }

        invalidations.AddOrUpdate(visual, mode, (k, o) =>
        {
            // only add if higher action
            // for example measure > render
            if ((int)o < (int)mode)
                return mode;

            return o;
        });

        if (invalidations.Count > 1)
        {
            ClearChildInvalidations(visual, mode, invalidations);
        }
    }

    private static void ClearChildInvalidations(Visual visual, InvalidateMode mode, ConcurrentDictionary<Visual, InvalidateMode> invalidations)
    {
        var children = visual.Children;
        for (var i = 0; i < children.Count; i++)
        {
            if (invalidations.Count <= 1)
                return;

            var child = children[i];
            if (mode == InvalidateMode.Measure)
            {
                invalidations.TryRemove(child, out _);
            }
            else if (invalidations.TryGetValue(child, out var childMode))
            {
                if (mode == InvalidateMode.Arrange
                    ? (childMode == InvalidateMode.Render || childMode == InvalidateMode.Arrange)
                    : childMode == InvalidateMode.Render)
                {
                    invalidations.TryRemove(child, out _);
                }
            }

            if (child.Children.Count > 0)
            {
                ClearChildInvalidations(child, mode, invalidations);
            }
        }
    }

    /// <inheritdoc/>
    protected internal override VisualPropertyInvalidateModes GetInvalidateModes(Visual childVisual, InvalidateMode childMode, VisualPropertyInvalidateModes defaultModes, InvalidateReason reason)
    {
        if (childVisual is FocusVisual || childVisual is Caret)
        {
            if (defaultModes.HasFlag(VisualPropertyInvalidateModes.Measure))
                return (defaultModes | VisualPropertyInvalidateModes.Arrange) & ~VisualPropertyInvalidateModes.Measure;
        }

        return base.GetInvalidateModes(childVisual, childMode, defaultModes, reason);
    }

    /// <summary>
    /// Sets the position of the Input Method Editor (IME) composition window relative to the specified visual.
    /// </summary>
    /// <param name="visual">The <see cref="Visual"/> used to determine the position of the IME composition window. Cannot be <see
    /// langword="null"/>.</param>
    /// <returns><see langword="true"/> if the IME composition window position was successfully set; otherwise, <see
    /// langword="false"/>.</returns>
    public virtual bool SetImmCompositionWindowPosition(Visual visual)
    {
        ExceptionExtensions.ThrowIfNull(visual, nameof(visual));
        if (visual is not IImmVisual immVisual)
            return false;

        if (immVisual.SetImmCompositionWindowPosition(this))
            return true;

        var native = NativeIfCreated;
        if (native == null)
            return false;

        var cursorPos = native.ScreenToClient(NativeWindow.GetCursorPosition());
        return native.SetImmCompositionWindowPosition(cursorPos);
    }

    /// <summary>
    /// Requests a render operation to be queued on the main or UI thread.
    /// </summary>
    /// <returns><see langword="true"/> if a render operation was successfully queued; otherwise, <see langword="false"/>.</returns>
    public virtual bool RequestRender()
    {
        if (_native?.IsValueCreated == false)
            return false;

        // we want 0 or 1 render queued
        if (Interlocked.CompareExchange(ref _renderQueued, 1, 0) != 0)
            return false;

        Native?.PostMessage(WM_PROCESS_INVALIDATIONS);
        return true;
    }

    private void MeasureWindow(bool force)
    {
        var stc = MeasureToContent;
        var cr = ClientRect;
        var rc = cr.ToD2D_RECT_F();
        if (FrameVisual != null && _lastClientRect == rc && !force && stc == DimensionOptions.Manual)
            return;

        if (FrameVisual == null || _lastClientRect != rc)
        {
            UpdateFrameVisual();
        }
        if (FrameVisual == null) // window was destroyed
            return;

        _lastClientRect = rc;

        var size = rc.Size;
        if (stc.HasFlag(DimensionOptions.Width))
        {
            size.width = float.PositiveInfinity;
        }

        if (stc.HasFlag(DimensionOptions.Height))
        {
            size.height = float.PositiveInfinity;
        }

        // reset focus visual W&H (set by OnUpdateFocus) otherwise it's "old" size will be used for measuring the window itself
        var fv = FocusVisual;
        if (fv != null)
        {
            fv.Width = float.NaN;
            fv.Height = float.NaN;
        }
        Measure(size);

        var desiredSize = rc.Size;
        if (stc.HasFlag(DimensionOptions.Width))
        {
            desiredSize.width = DesiredSize.width;
        }

        if (stc.HasFlag(DimensionOptions.Height))
        {
            desiredSize.height = DesiredSize.height;
        }

        Arrange(new D2D_RECT_F(desiredSize));

        if (stc.HasFlag(DimensionOptions.Width) || stc.HasFlag(DimensionOptions.Height))
        {
            var w = (int)desiredSize.width;
            var h = (int)desiredSize.height;

            if (w < MinWidth)
            {
                w = (int)MinWidth;
            }

            if (w > MaxWidth)
            {
                w = (int)MaxWidth;
            }

            if (h < MinHeight)
            {
                h = (int)MinHeight;
            }

            if (h > MaxHeight)
            {
                h = (int)MaxHeight;
            }

            ResizeClientToContent(w, h);
        }

        _visualsTree = new ConcurrentQuadTree<Visual>(ArrangedRect);
        RenderVisualAndChildren(this, forceSurfaceRedraw: false);
        UpdateFocus(FocusedVisual, null);
    }

    private static void TraceInformation()
    {
        Application.Trace("Windows Count: " + Application.AllWindows.Count);

        var i = 0;
        foreach (var window in Application.AllWindows)
        {
            Application.Trace(" Window[" + i + "] '" + window.Title + "'");
            var sb = new StringBuilder();
            TraceVisual(sb, 1, window);
            Application.Trace(sb.ToString());

            window.TraceVisualsTree();
            i++;
        }

        Application.Current?.ResourceManager.TraceInformation();
    }

    private static void TraceVisual(StringBuilder sb, int indent, Visual visual, bool recursive = true)
    {
        if (visual == null)
            return;

        var cv = visual.CompositionVisual;
        var sindent = new string(' ', indent);
        var visible = cv?.IsVisible == true ? null : " 😶‍🌫️";
        var line = sindent + visual.GetType().Name + "[" + visual.Id + "]{" + visual.Parent?.Id + "}(" + visual.Level + ") '" + cv?.Comment + "'" + visible + " size:" + cv?.Size + " off:" + cv?.Offset + " scale:" + cv?.Scale;
        if (cv?.Clip is InsetClip ic)
        {
            line += " clip:<" + ic.LeftInset + ", " + ic.TopInset + ", " + ic.RightInset + ", " + ic.BottomInset + ">";
        }

        if (cv is SpriteVisual sprite)
        {
            addShadow(sprite.Shadow);
        }
        else if (cv is LayerVisual layer)
        {
            addShadow(layer.Shadow);
        }

        if (visual is TextBox tb)
        {
            line += " text:'" + tb.Text.TrimWithEllipsis() + "'";
        }

        sb.AppendLine(line);
        if (recursive)
        {
            foreach (var child in visual.Children)
            {
                TraceVisual(sb, indent + 1, child);
            }
        }

        void addShadow(CompositionShadow sh)
        {
            if (sh != null)
            {
                if (sh is DropShadow ds)
                {
                    line += " dropShadow:<" + ds.BlurRadius + ", " + ds.SourcePolicy + ", " + ds.Color + ">";
                }
                else
                {
                    line += " shadow:" + sh.GetType().Name;
                }
            }
        }
    }

    private void TraceVisualsTree()
    {
        if (_visualsTree == null)
            return;

        Application.Trace(_visualsTree.Dump());
    }

    private void ProcessTasks()
    {
        var tasks = _tasks.ToArray(true);
        if (tasks.Length == 0)
            return;

        foreach (var task in tasks)
        {
            if (!_scheduler.TryExecuteTask(task))
                throw new InvalidOperationException();
        }
    }

    /// <summary>
    /// Determines if invalidation requests for visuals must be processed. The default implementation always returns <see langword="true"/>
    /// </summary>
    /// <returns><see langword="true"/> if the invalidation requests must be processed;  otherwise, <see
    /// langword="false"/>.</returns>
    protected virtual bool ProcessInvalidationsCore(IReadOnlyList<KeyValuePair<Visual, InvalidateMode>> list) => true;

    private void ProcessInvalidations()
    {
#if DEBUG
        CheckRunningAsMainThread();
#endif

        if (Application.IsFatalErrorShowing)
        {
            Interlocked.Exchange(ref _renderQueued, 0);
            return;
        }

        if (_invalidationsSuspended != 0)
        {
            Interlocked.Exchange(ref _renderQueued, 0);
            return;
        }

        _pendingInvalidations.Clear();
        lock (_lock)
        {
            if (!_invalidations.IsEmpty)
            {
                foreach (var kv in _invalidations)
                {
                    _pendingInvalidations.Add(kv);
                }
                _invalidations.Clear();
            }
            _renderQueued = 0;
        }

        if (_pendingInvalidations.Count == 0)
            return;

        if (!ProcessInvalidationsCore(_pendingInvalidations))
            return;

        for (var i = 0; i < _pendingInvalidations.Count; i++)
        {
            var kv = _pendingInvalidations[i];
            var visual = kv.Key;
            var mode = kv.Value;

            // needed upgrades
            if (mode == InvalidateMode.Render && visual.ArrangedRect.IsInvalid)
            {
                mode = InvalidateMode.Arrange;
            }

            if (mode == InvalidateMode.Arrange && visual.DesiredSize.IsInvalid)
            {
                mode = InvalidateMode.Measure;
            }

            switch (mode)
            {
                case InvalidateMode.Render:
                    RenderVisualAndChildren(visual, forceSurfaceRedraw: true);
                    break;

                case InvalidateMode.Arrange:
                    if (visual._lastArrangeRect.HasValue)
                    {
                        visual.Arrange(visual._lastArrangeRect.Value);
                    }
                    RenderVisualAndChildren(visual, forceSurfaceRedraw: false);
                    break;

                case InvalidateMode.Measure:
                    if (Equals(visual))
                    {
                        MeasureWindow(true);
                        // this is us. no need to drill down, quit here.
                        return;
                    }

                    if (!visual._lastMeasureSize.HasValue)
                        break;

                    visual.Measure(visual._lastMeasureSize.Value);
                    if (visual._lastArrangeRect.HasValue)
                    {
                        visual.Arrange(visual._lastArrangeRect.Value);
                    }
                    RenderVisualAndChildren(visual, forceSurfaceRedraw: false);
                    break;
            }
        }

        UpdateFocus(FocusedVisual, null);
    }

    /// <summary>
    /// Updates the focus to the specified visual element, optionally removing focus from the previous visual.
    /// </summary>
    /// <param name="focused">The visual element to receive focus. Can be <see langword="null"/> to remove focus.</param>
    /// <param name="oldVisual">The previously focused visual element. Can be <see langword="null"/> if no element was previously focused.</param>
    protected virtual void UpdateFocus(Visual? focused, Visual? oldVisual)
    {
        if (focused != null)
        {
            if (focused.AbsoluteRenderRect.IsInvalid)
            {
                RemoveFocusVisual();
                return;
            }

            if (!focused.IsActuallyVisible)
            {
                FocusedVisual = focused.GetFocusable(FocusDirection.Next);
            }
            else
            {
                var fv = FocusVisual;
                if (fv == null && !IsAnimating)
                {
                    fv = CreateFocusVisual();
                    FocusVisual = fv ?? throw new InvalidOperationException();
                    Children.Add(fv);
                }

                fv?.OnUpdateFocus(focused);
            }
        }

        if (FocusedVisual == null)
        {
            RemoveFocusVisual();
        }
    }

    private static void RenderVisualAndChildren(Visual visual, bool forceSurfaceRedraw)
    {
        visual.InternalRender(forceSurfaceRedraw);
        if (visual.CompositionVisual != null && !visual._lastCompositionVisible)
            return;

        var children = visual.Children;
        var count = children.Count;
        for (var i = 0; i < count; i++)
        {
            if (i >= children.Count)
                break;

            var child = children[i];
            RenderVisualAndChildren(child, forceSurfaceRedraw);
            if (children.Count < count)
            {
                if (i < children.Count && !ReferenceEquals(children[i], child))
                {
                    i--;
                }
            }
            count = children.Count;
        }
    }

    /// <summary>
    /// Executes an animation within a scoped composition batch, ensuring proper state management during the animation.
    /// </summary>
    /// <param name="action">The animation logic to execute within the scoped batch. This action is required and cannot be <see
    /// langword="null"/>.</param>
    /// <param name="onCompleted">An optional callback to invoke after the animation completes. If <see langword="null"/>, no callback is
    /// executed.</param>
    /// <param name="types">The type of composition batch to use for the animation. Defaults to <see
    /// cref="CompositionBatchTypes.Animation"/>.</param>
    public virtual void Animate(Action action, Action? onCompleted = null, CompositionBatchTypes types = CompositionBatchTypes.Animation)
    {
        ExceptionExtensions.ThrowIfNull(action, nameof(action));

        var compositor = Compositor;
        if (compositor == null)
            return;

        bool? focusVisible = null;
        var fv = FocusVisual;
        if (fv != null && fv.IsVisible)
        {
            focusVisible = true;
            fv.IsVisible = false;
        }

        Interlocked.Increment(ref _animating);
        compositor.RunScopedBatch(action, () =>
        {
            Interlocked.Decrement(ref _animating);
            if (fv != null && focusVisible == true)
            {
                fv.IsVisible = true;
            }

            onCompleted?.Invoke();
        }, types);
    }

    /// <summary>
    /// Extends the window frame into the client area for the specified window handle. Don't use Native window here.
    /// </summary>
    /// <param name="handle">The handle of the window for which the frame should be extended.</param>
    protected virtual void ExtendFrame(HWND handle)
    {
        if (_frameExtended)
            return;

        if (WindowsFrameMode != WindowsFrameMode.Standard)
        {
            RECT rc;
            if (ExtendFrameIntoClientRect.HasValue)
            {
                rc = ExtendFrameIntoClientRect.Value;
            }
            else
            {
                if (WindowsFrameMode == WindowsFrameMode.None)
                {
                    rc = new RECT(1, 1, 1, 1);
                }
                else
                {
                    var rcFrame = new RECT();
                    var dpi = WiceCommons.GetDpiForWindow(handle);
                    if (dpi <= 0)
                    {
                        dpi = 96;
                    }

                    WiceCommons.AdjustWindowRectExForDpi(ref rcFrame, FinalStyle, false, ExtendedStyle, dpi);
                    rc = rcFrame.Abs;
                }
                _extendFrameIntoClientRect = rc;
            }
            NativeWindow.DwmExtendFrameIntoClientArea(handle, rc.left, rc.right, rc.top, rc.bottom);
        }

        _frameExtended = true;
    }

    private void OnWmDestroy()
    {
        DestroyCore();
        OnDestroyed(this, EventArgs.Empty);
    }

    /// <summary>
    /// Releases resources and performs cleanup operations for the current window instance.
    /// </summary>
    protected virtual void DestroyCore()
    {
        RemoveToolTip(EventArgs.Empty);

        if (_mouseCaptorVisual?.Window == this)
        {
            ReleaseMouseCapture();
        }

        if (_native.IsValueCreated)
        {
            var native = _native.Value;
            native.DragDropGiveFeedback -= OnNativeDragDropGiveFeedback;
            native.DragDropQueryContinue -= OnNativeDragDropQueryContinue;
            native.DragDropTarget -= OnNativeDragDropTarget;

            if (native.IsDropTarget)
            {
                native.DragDrop -= OnNativeDragDrop;
                native.IsDropTarget = false;
            }
        }

        Interlocked.Exchange(ref _icon, null)?.Dispose();

        var children = (WindowBaseObjectCollection)Children;
        foreach (var child in children.ToArray())
        {
            children.RemoveInternal(child);
        }

        Application.RemoveWindow(this, false);
        _compositionTarget?.Dispose();
        _compositionTarget = null;
        _lastClipFrameKey = null;
        FrameVisual?.Dispose();
        FrameVisual = null;

        if (_compositionDevice.IsValueCreated)
        {
            var device = _compositionDevice.Value;
            if (device != null)
            {
                try
                {
                    device.RenderingDeviceReplaced -= OnRenderingDeviceReplaced;
                }
                catch (ObjectDisposedException)
                {
                    // already closed by compositor
                }
                device.SafeDispose();
            }
        }

        if (_compositorController.IsValueCreated)
        {
            var controller = _compositorController.Value;
            if (controller != null)
            {
                try
                {
                    controller.CommitNeeded -= OnCompositorControllerCommitNeeded;
                }
                catch (ObjectDisposedException)
                {
                    // already closed
                }
                controller.SafeDispose();
            }
        }

        if (_d2D1Device.IsValueCreated)
        {
            _d2D1Device.Value.Dispose();
        }

        if (_d3D11Device.IsValueCreated)
        {
            _d3D11Device.Value.Dispose();
        }

        Interlocked.Exchange(ref _tooltipTimer, null)?.SafeDispose();

        _repeatTimes.Dispose(false);
        _repeatTimes.Clear();
        _tasks.Clear();
    }

    /// <summary>
    /// Updates the monitor handle associated with the current instance and raises relevant events if the monitor
    /// changes.
    /// </summary>
    protected virtual void UpdateMonitor()
    {
        var native = NativeIfCreated;
        if (native == null)
            return;

        var monitor = native.GetMonitorHandle(MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONULL);
        if (monitor.Value == MonitorHandle.Value)
            return;

        MonitorHandle = monitor;
        MainTitleBar?.Update();
        OnMonitorChanged(this, EventArgs.Empty);
        OnPropertyChanged(nameof(MonitorHandle));
    }

    /// <summary>
    /// Creates a new instance of a <see cref="IToolTip"/> to be used by the window.
    /// </summary>
    /// <returns>A new <see cref="IToolTip"/> instance representing the tooltip for the window.</returns>
    protected virtual IToolTip? CreateToolTip() => new ToolTip();

    /// <summary>
    /// Creates a new instance of a focus visual element.
    /// </summary>
    /// <returns>A new <see cref="FocusVisual"/> instance representing the focus visual element.</returns>
    protected virtual FocusVisual CreateFocusVisual() => new();

    /// <summary>
    /// Creates a new instance of the <see cref="Caret"/> class.
    /// </summary>
    /// <returns>A new instance of the <see cref="Caret"/> class.</returns>
    protected virtual Caret CreateCaret() => new();

    /// <summary>
    /// Creates and returns a new instance of a <see cref="Theme"/> associated with the current window.
    /// </summary>
    /// <returns>A new instance of the <see cref="Theme"/> class.</returns>
    protected virtual Theme CreateTheme() => new(this);

    /// <summary>
    /// Creates and initializes a new instance of a <see cref="NativeWindow"/> with the specified properties.
    /// </summary>
    /// <returns>A <see cref="NativeWindow"/> instance representing the created window.</returns>
    protected virtual NativeWindow CreateNativeWindow()
    {
        RECT rc;
        if (CreateOnCursorMonitor)
        {
            var cursor = NativeWindow.GetCursorPosition();
            rc = Monitor.All.First(m => m.Handle == Monitor.GetNearestFromPoint(cursor.x, cursor.y)).WorkingArea;
        }
        else
        {
            rc = CreateRect;
        }

        var handle = GCHandle.Alloc(this);
        var ptr = GCHandle.ToIntPtr(handle);

        var title = Title;
        if (string.IsNullOrWhiteSpace(title))
        {
            title = Conversions.Decamelize(Assembly.GetEntryAssembly().GetTitle());
        }

        HWND hwnd;
        var className = ClassName;
        unsafe
        {
            fixed (char* pClassName = className)
            fixed (char* pTitle = title)
            {
                hwnd = WiceCommons.CreateWindowExW(FinalExtendedStyle, new PWSTR(pClassName), new PWSTR(pTitle), FinalStyle, rc.left, rc.top, rc.Width, rc.Height, ParentHandle, HMENU.Null, HINSTANCE.Null, ptr);
            }
        }
        if (hwnd.Value == 0)
        {
            handle.Free();
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        var native = NativeWindow.FromHandle(hwnd)!;
        native.ManagedThreadId = Environment.CurrentManagedThreadId;
        if (_iconHandle.Value != 0)
        {
            native.IconHandle = _iconHandle;
        }
        else
        {
#if NETFRAMEWORK
            try
            {
                _icon?.Dispose();
                _icon = System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetEntryAssembly().Location);
                if (_icon == null)
                {
                    native.IconHandle = IntPtr.Zero;
                }
                else
                {
                    native.IconHandle = _icon.Handle;
                }
            }
            catch
            {
                // do nothing
            }
#else
            var location = Process.GetCurrentProcess().MainModule?.FileName;
            if (location != null)
            {
                try
                {
                    _icon?.Dispose();
                    _icon = Icon.ExtractAssociatedIcon(location);
                    if (_icon == null)
                    {
                        native.IconHandle = HICON.Null;
                    }
                    else
                    {
                        native.IconHandle = _icon.Handle;
                    }
                }
                catch
                {
                    // do nothing
                }
            }
#endif
        }

        if (_title != null)
        {
            native.Text = _title;
        }

        return native;
    }

    /// <summary>
    /// Handles the mouse activation event for the window.
    /// </summary>
    /// <param name="parentWindowHandle">The handle to the parent window that received the mouse activation message.</param>
    /// <param name="mouseMessage">The mouse message that triggered the activation. Typically corresponds to a Windows message identifier.</param>
    /// <param name="hitTest">The hit-test value indicating the location of the mouse event within the window.</param>
    /// <returns>A value of the <see cref="MA"/> enumeration that specifies how the mouse activation should be handled. The
    /// default implementation returns <see cref="MA.MA_DONT_HANDLE"/>.</returns>
    protected virtual MA OnMouseActivate(HWND parentWindowHandle, int mouseMessage, HT hitTest) => MA.MA_DONT_HANDLE;

    /// <summary>
    /// Handles the activation of a pointer input event.
    /// </summary>
    /// <param name="e">The event data associated with the pointer activation, including details about the pointer and its context.</param>
    /// <returns>A <see cref="PA"/> value indicating how the pointer activation event is handled.  The default implementation
    /// returns <see cref="PA.PA_DONT_HANDLE"/>.</returns>
    protected virtual PA OnPointerActivate(PointerActivateEventArgs e) => PA.PA_DONT_HANDLE;

    private void OnWmNcPaint() => MainTitleBar?.Update();
    private void OnWmActivate(HWND hwnd, bool activated, bool activatedByMouseClick, HWND otherWindowHandle)
    {
        if (activated)
        {
            ExtendFrame(hwnd);
            OnActivated(this, new(hwnd, otherWindowHandle, activatedByMouseClick));
        }
        else
        {
            var dv = DraggingVisual;
            DraggingVisual = null;
            var evt = new ActivationEventArgs(hwnd, otherWindowHandle, activatedByMouseClick);
            dv?.CancelDragMove(evt);
            OnDeactivated(this, evt);
        }
    }

    private void OnWmActivateApp(bool activated, int threadId)
    {
        if (activated)
        {
            OnAppActivated(this, new ValueEventArgs<int>(threadId));
        }
        else
        {
            OnAppDeactivated(this, new ValueEventArgs<int>(threadId));
        }
    }

    private bool OnWmGetMinMaxInfo(ref MINMAXINFO info)
    {
        var width = MinWidth;
        var height = MinHeight;
        var changed = false;
        var stc = MeasureToContent;
        if (width.IsSet() || height.IsSet() ||
            stc.HasFlag(DimensionOptions.Width) ||
            stc.HasFlag(DimensionOptions.Height))
        {
            var pt = info.ptMinTrackSize;
            if (width.IsSet())
            {
                pt.x = (int)width;
            }

            if (height.IsSet())
            {
                pt.y = (int)height;
            }

            if (stc.HasFlag(DimensionOptions.Width))
            {
                pt.x = 1;
            }

            if (stc.HasFlag(DimensionOptions.Height))
            {
                pt.y = 1;
            }

            info.ptMinTrackSize = pt;
            changed = true;
        }

        width = MaxWidth;
        height = MaxHeight;
        if (width.IsSet() || height.IsSet())
        {
            var pt = info.ptMaxTrackSize;
            if (width.IsSet())
            {
                pt.x = (int)width;
            }

            if (height.IsSet())
            {
                pt.y = (int)height;
            }
            info.ptMaxTrackSize = pt;
            changed = true;
        }

        return changed;
    }

    private void OnWmSize()
    {
        if (!_native.IsValueCreated)
            return;

        MeasureWindow(false);
        OnResized(this, EventArgs.Empty);
    }

    /// <summary>
    /// Releases the current mouse capture, if any, and restores the default mouse behavior.
    /// </summary>
    public static void ReleaseMouseCapture()
    {
        Interlocked.Exchange(ref _mouseCaptorVisual, null);
        NativeWindow.ReleaseMouse();
    }

    /// <summary>
    /// Determines whether the specified <see cref="Visual"/> has captured the mouse, or if any <see cref="Visual"/> has
    /// captured the mouse when no parameter is provided.
    /// </summary>
    /// <param name="visual">The <see cref="Visual"/> to check for mouse capture. If <see langword="null"/>, checks if any <see
    /// cref="Visual"/> has captured the mouse.</param>
    /// <returns><see langword="true"/> if the specified <paramref name="visual"/> has captured the mouse, or if any <see
    /// cref="Visual"/> has captured the mouse when <paramref name="visual"/> is <see langword="null"/>; otherwise, <see
    /// langword="false"/>.</returns>
    public static bool IsMouseCaptured(Visual? visual = null) => (visual != null && visual == _mouseCaptorVisual) || (visual == null && _mouseCaptorVisual != null);

    /// <summary>
    /// Captures the mouse input and associates it with the specified visual element.
    /// </summary>
    /// <param name="visual">The visual element to associate with the mouse capture.  If <paramref name="visual"/> is <see langword="null"/>,
    /// the mouse capture is released.  The visual must not have pointer events disabled.</param>
    public virtual void CaptureMouse(Visual visual)
    {
        Native.CaptureMouse();
        if (visual != null && visual.DisablePointerEvents)
            throw new ArgumentException(null, nameof(visual));

        Interlocked.Exchange(ref _mouseCaptorVisual, visual);
    }

    private new void OnPointerWheelEvent(PointerWheelEventArgs e)
    {
        base.OnPointerWheelEvent(e);

#if DEBUG
        CheckVisualsTree();
#endif
        var rc = D2D_RECT_F.Sized(e.X, e.Y, 1, 1);
        foreach (var visual in GetIntersectingVisuals(rc))
        {
            if (visual == this)
                continue;

            if (visual.DisablePointerEvents)
                continue;

            visual.OnPointerWheelEvent(e);
            if (e.Handled)
                break;
        }
    }

    private new void OnMouseWheelEvent(MouseWheelEventArgs e)
    {
        base.OnMouseWheelEvent(e);

#if DEBUG
        CheckVisualsTree();
#endif
        var rc = D2D_RECT_F.Sized(e.X, e.Y, 1, 1);
        foreach (var visual in GetIntersectingVisuals(rc))
        {
            if (visual == this)
                continue;

            if (visual.DisablePointerEvents)
                continue;

            visual.OnMouseWheelEvent(e);
            if (e.Handled)
                break;
        }
    }

    internal virtual new void OnMouseButtonEvent(uint msg, MouseButtonEventArgs e)
    {
        RemoveToolTip(e);
        var mcv = _mouseCaptorVisual;
        if (mcv != null)
        {
            Cursor.Set(mcv.Cursor);
            mcv.OnMouseButtonEvent(msg, e);
            return;
        }

        base.OnMouseButtonEvent(msg, e);
        if (e.Handled)
            return;

#if DEBUG
        CheckVisualsTree();
#endif
        var rc = D2D_RECT_F.Sized(e.X, e.Y, 1, 1);

        if (EnableMouseEventTraces)
        {
            processWithTraces();
        }
        else
        {
            process();
        }

        // enable this to understand who may be stealing input
        void processWithTraces()
        {
            Application.Trace($"processing mouse event '{WiceCommons.MsgToString(msg)}' {e}");
            var stack = GetIntersectingVisuals(rc);
            var i = 0;
            foreach (var st in stack)
            {
                Application.Trace(" stack[" + i + "]: " + st.Level + "/" + st.ZIndexOrDefault + " " + st.FullName);
                i++;
            }

            foreach (var visual in GetIntersectingVisuals(rc))
            {
                Application.Trace(" trying " + visual.Level + "/" + visual.ZIndexOrDefault + " " + visual.FullName);
                if (visual.DisablePointerEvents)
                {
                    Application.Trace(" skip (DisablePointerEvents): " + visual.Level + "/" + visual.ZIndexOrDefault + " " + visual.FullName);
                    continue;
                }

                if (!CanReceiveInput(visual))
                {
                    Application.Trace(" skip (CanReceiveInput=false): " + visual.Level + "/" + visual.ZIndexOrDefault + " " + visual.FullName);
                    continue;
                }

                e._visualsStack.Add(visual);
                if (visual == this)
                {
                    Application.Trace(" skip (this): " + visual.Level + "/" + visual.ZIndexOrDefault + " " + visual.FullName);
                    continue;
                }

                visual.OnMouseButtonEvent(msg, e);
                if (e.Handled)
                {
                    Application.Trace(" handled by: " + visual.Level + "/" + visual.ZIndexOrDefault + " " + visual.FullName);
                    break;
                }

                Application.Trace(" unhandled by: " + visual.Level + "/" + visual.ZIndexOrDefault + " " + visual.FullName);
            }
        }

        void process()
        {
            foreach (var visual in GetIntersectingVisuals(rc))
            {
                if (visual.DisablePointerEvents)
                    continue;

                if (!CanReceiveInput(visual))
                    continue;

                e._visualsStack.Add(visual);
                if (visual == this)
                    continue;

                visual.OnMouseButtonEvent(msg, e);
                if (e.Handled)
                    break;
            }
        }
    }

    private new void OnPointerContactChangedEvent(PointerContactChangedEventArgs e)
    {
        RemoveToolTip(e);
        var mcv = _mouseCaptorVisual;
        if (mcv != null)
        {
            Cursor.Set(mcv.Cursor);
            mcv.OnPointerContactChangedEvent(e);
            return;
        }

        base.OnPointerContactChangedEvent(e);
        if (e.Handled)
            return;

#if DEBUG
        CheckVisualsTree();
#endif
        var rc = D2D_RECT_F.Sized(e.X, e.Y, 1, 1);
        //#if DEBUG
        //            var stack = GetIntersectingVisuals(rc);
        //            var i = 0;
        //            foreach (var st in stack)
        //            {
        //                Application.Trace("stack[" + i + "]: " + st.Level + "/" + st.ZIndexOrDefault + " " + st.FullName);
        //                i++;
        //            }
        //#endif
        foreach (var visual in GetIntersectingVisuals(rc))
        {
            if (visual.DisablePointerEvents)
                continue;

            if (!CanReceiveInput(visual))
                continue;

            e._visualsStack.Add(visual);
            if (visual == this)
                continue;

            visual.OnPointerContactChangedEvent(e);
            if (e.Handled)
                break;
        }
    }

    /// <summary>
    /// Updates the cursor based on the current pointer position and the intersecting visuals.
    /// </summary>
    public void UpdateCursor()
    {
        var native = NativeIfCreated;
        if (native == null)
            return;

        var cursorSet = false;
        var pos = native.GetClientCursorPosition();
        var rc = D2D_RECT_F.Sized(pos.x, pos.y, 1, 1);
        var ivisuals = GetIntersectingVisuals(rc);
        for (var i = 0; i < ivisuals.Count; i++)
        {
            var visual = ivisuals[i];
            if (visual.DisablePointerEvents)
                continue;

            if (!cursorSet && CanReceiveInput(visual) && visual.Cursor != null)
            {
                Cursor.Set(visual.Cursor);
                cursorSet = true;
            }

            if (visual.IsActuallyVisible && visual.HandlePointerEvents)
                break;
        }

        if (!cursorSet)
        {
            Cursor.Set(null);
        }
    }

    private new void OnMouseEvent(uint msg, MouseEventArgs e)
    {
        if (msg == MessageDecoder.WM_MOUSELEAVE)
        {
            foreach (var visual in _mousedEnteredVisuals)
            {
                // always send mouse leave even with DisableMouseEvents=true

                visual.OnMouseEvent(msg, e);
                if (visual == CurrentToolTip?.PlacementTarget)
                {
                    RemoveToolTip(e);
                }

                if (e.Handled)
                    break;
            }
            _mousedEnteredVisuals.Clear();
            return;
        }

        if (msg == MessageDecoder.WM_MOUSEMOVE || msg == MessageDecoder.WM_MOUSEHOVER)
        {
            var mc = _mouseCaptorVisual;
            if (mc != null)
            {
                mc.OnMouseEvent(msg, e);
                return;
            }

            base.OnMouseEvent(msg, e);
            if (e.Handled)
                return;

#if DEBUG
            CheckVisualsTree();
#endif
            var cursorSet = false;
            var rc = D2D_RECT_F.Sized(e.X, e.Y, 1, 1);
            foreach (var visual in GetIntersectingVisuals(rc))
            {
                if (visual.DisablePointerEvents)
                    continue;

                e._visualsStack.Add(visual);
                if (!_mousedEnteredVisuals.Remove(visual))
                {
                    visual.OnMouseEvent(WM_MOUSEENTER, e);
                }

                if (!cursorSet && CanReceiveInput(visual) && visual.Cursor != null)
                {
                    Cursor.Set(visual.Cursor);
                    cursorSet = true;
                }

                visual.OnMouseEvent(msg, e);
                if (e.Handled)
                    break;

                if (visual.IsActuallyVisible && visual.HandlePointerEvents)
                    break;
            }

            foreach (var visual in _mousedEnteredVisuals)
            {
                // always send mouse leave event with DisableMouseEvents=true
                visual.OnMouseEvent(MessageDecoder.WM_MOUSELEAVE, e);
                if (visual == CurrentToolTip?.PlacementTarget)
                {
                    RemoveToolTip(e);
                }

                if (e.Handled)
                    break;
            }

            _mousedEnteredVisuals.Clear();
            _mousedEnteredVisuals.AddRange(e._visualsStack);

            // tooltip handling
            if (msg == MessageDecoder.WM_MOUSEHOVER)
            {
                var ttVisual = getFirstTooltipCreatorVisual();
                if (ttVisual != null && (ttVisual.ShowsToolTip || ttVisual.ToolTipContentCreator != null))
                {
                    var visibleTime = ttVisual.GetWindowTheme().ToolTipVisibleTime;
                    if (visibleTime > 0) // disable tooltips
                    {
                        if (ttVisual != CurrentToolTip?.PlacementTarget)
                        {
                            RemoveToolTip(e);
                            AddToolTip(ttVisual, ttVisual.ToolTipContentCreator, e);
                        }

                        if (CurrentToolTip != null)
                        {
                            if (_tooltipTimer == null)
                            {
                                _tooltipTimer = new Timer((state) => RunTaskOnMainThread(() => RemoveToolTip(e)), null, visibleTime, Timeout.Infinite);
                            }
                            else
                            {
                                _tooltipTimer.Change(visibleTime, Timeout.Infinite);
                            }
                        }
                    }
                }
            }

            if (!cursorSet)
            {
                Cursor.Set(null);
            }

            Visual? getFirstTooltipCreatorVisual()
            {
                // get first tooltip in the stack
                var visual = e._visualsStack.FirstOrDefault(v => v.ToolTipContentCreator != null || v.ShowsToolTip);
                if (visual == null)
                    return null;

                // handle modals
                var modal = Window?.ModalVisuals.FirstOrDefault();
                if (modal == null || visual.IsParent(modal))
                    return visual;

                return null;
            }
        }
    }

    internal new void OnPointerUpdate(PointerUpdateEventArgs e)
    {
        var mc = _mouseCaptorVisual;
        if (mc != null)
        {
            mc.OnPointerUpdate(e);
            return;
        }

        base.OnPointerUpdate(e);
        if (e.Handled)
            return;

#if DEBUG
        CheckVisualsTree();
#endif
        var cursorSet = false;
        var rc = D2D_RECT_F.Sized(e.X, e.Y, 1, 1);
        foreach (var visual in GetIntersectingVisuals(rc))
        {
            if (visual.DisablePointerEvents)
                continue;

            e._visualsStack.Add(visual);
            if (!_mousedEnteredVisuals.Remove(visual))
            {
                visual.OnPointerEnter(new PointerEnterEventArgs(e.PointerId, e.X, e.Y, e.Flags));
            }

            if (!cursorSet && CanReceiveInput(visual) && visual.Cursor != null)
            {
                Cursor.Set(visual.Cursor);
                cursorSet = true;
            }

            visual.OnPointerUpdate(e);
            if (e.Handled)
                break;

            if (visual.IsActuallyVisible && visual.HandlePointerEvents)
                break;
        }

        foreach (var visual in _mousedEnteredVisuals)
        {
            // always send mouse leave event with DisableMouseEvents=true
            visual.OnPointerLeave(new PointerLeaveEventArgs(e.PointerId, e.X, e.Y, e.Flags));
            if (visual == CurrentToolTip?.PlacementTarget)
            {
                RemoveToolTip(e);
            }
            if (e.Handled)
                break;
        }

        _mousedEnteredVisuals.Clear();
        _mousedEnteredVisuals = [.. e._visualsStack];

        if (!cursorSet)
        {
            Cursor.Set(null);
        }
    }

    /// <summary>
    /// Displays a tooltip for the specified visual element with content provided by the specified delegate.
    /// </summary>
    /// <param name="placementTarget">The visual element to which the tooltip is anchored. Cannot be <see langword="null"/>.</param>
    /// <param name="contentCreator">A delegate that defines the content of the tooltip. Cannot be <see langword="null"/>.</param>
    /// <param name="e">The event arguments associated with the action that triggered the tooltip.</param>
    /// <returns>A <see cref="IToolTip"/> instance representing the displayed tooltip, or <see langword="null"/> if the tooltip could not be created.</returns>
    public virtual IToolTip? AddToolTip(Visual placementTarget, Action<IToolTip>? contentCreator, EventArgs e)
    {
        ExceptionExtensions.ThrowIfNull(placementTarget, nameof(placementTarget));

        var tt = CreateToolTip();
        if (tt == null)
            return null;

        tt.PlacementTarget = placementTarget;
        contentCreator?.Invoke(tt);
        CurrentToolTip = tt;

        if (tt is Window window)
        {
            window.Show();
        }
        return tt;
    }

    /// <summary>
    /// Removes the currently displayed tooltip, if one exists.
    /// </summary>
    /// <param name="e">The event data associated with the action that triggered the removal.</param>
    public virtual void RemoveToolTip(EventArgs e)
    {
        var ctt = CurrentToolTip;
        if (ctt == null)
            return;

        CurrentToolTip = null;

        if (ctt is Visual visual)
        {
            visual.Children.Clear();
            ctt.PlacementTarget = null;
        }

        if (ctt is Window window)
        {
            window.Destroy();
        }
    }

    /// <inheritdoc/>
    protected override object? GetPropertyValue(BaseObjectProperty property)
    {
        // ensure we don't mess with w&h
        if (property == WidthProperty || property == HeightProperty)
            return float.NaN;

        if (property == IsEnabledProperty)
            return !_native.IsValueCreated || _native.Value.IsEnabled;

        return base.GetPropertyValue(property);
    }

    /// <inheritdoc/>
    protected override bool SetPropertyValue(BaseObjectProperty property, object? value, BaseObjectSetOptions? options = null)
    {
        if (property == WidthProperty)
        {
            var rc = WindowRect;
            Resize((int)(float)value!, rc.Height);
            return true;
        }

        if (property == HeightProperty)
        {
            var rc = WindowRect;
            Resize(rc.Width, (int)(float)value!);
            return true;
        }

        if (property == IsEnabledProperty)
        {
            if (_native.IsValueCreated)
            {
                _native.Value.IsEnabled = (bool)value!;
                return true;
            }
        }

        if (property == IsVisibleProperty)
        {
            if ((bool)value!)
            {
                Show();
            }
            else
            {
                Hide();
            }
            // continue
        }
        return base.SetPropertyValue(property, value, options);
    }

    internal static MouseButton? MessageToButton(uint msg, WPARAM wParam, out uint clientMsg)
    {
        clientMsg = msg;
        switch (msg)
        {
            case MessageDecoder.WM_NCLBUTTONDOWN:
                clientMsg = MessageDecoder.WM_LBUTTONDOWN;
                return MouseButton.Left;

            case MessageDecoder.WM_NCLBUTTONUP:
                clientMsg = MessageDecoder.WM_LBUTTONUP;
                return MouseButton.Left;

            case MessageDecoder.WM_NCLBUTTONDBLCLK:
                clientMsg = MessageDecoder.WM_LBUTTONDBLCLK;
                return MouseButton.Left;

            case MessageDecoder.WM_LBUTTONDOWN:
            case MessageDecoder.WM_LBUTTONUP:
            case MessageDecoder.WM_LBUTTONDBLCLK:
                return MouseButton.Left;

            case MessageDecoder.WM_NCRBUTTONDOWN:
                clientMsg = MessageDecoder.WM_RBUTTONDOWN;
                return MouseButton.Right;

            case MessageDecoder.WM_NCRBUTTONUP:
                clientMsg = MessageDecoder.WM_RBUTTONUP;
                return MouseButton.Right;

            case MessageDecoder.WM_NCRBUTTONDBLCLK:
                clientMsg = MessageDecoder.WM_RBUTTONDBLCLK;
                return MouseButton.Right;

            case MessageDecoder.WM_RBUTTONDOWN:
            case MessageDecoder.WM_RBUTTONUP:
            case MessageDecoder.WM_RBUTTONDBLCLK:
                return MouseButton.Right;

            case MessageDecoder.WM_NCMBUTTONDOWN:
                clientMsg = MessageDecoder.WM_MBUTTONDOWN;
                return MouseButton.Middle;

            case MessageDecoder.WM_NCMBUTTONUP:
                clientMsg = MessageDecoder.WM_MBUTTONUP;
                return MouseButton.Middle;

            case MessageDecoder.WM_NCMBUTTONDBLCLK:
                clientMsg = MessageDecoder.WM_MBUTTONDBLCLK;
                return MouseButton.Middle;

            case MessageDecoder.WM_MBUTTONDOWN:
            case MessageDecoder.WM_MBUTTONUP:
            case MessageDecoder.WM_MBUTTONDBLCLK:
                return MouseButton.Middle;

            case MessageDecoder.WM_NCXBUTTONDOWN:
                clientMsg = MessageDecoder.WM_XBUTTONDOWN;
                return GetX();

            case MessageDecoder.WM_NCXBUTTONUP:
                clientMsg = MessageDecoder.WM_XBUTTONUP;
                return GetX();

            case MessageDecoder.WM_NCXBUTTONDBLCLK:
                clientMsg = MessageDecoder.WM_XBUTTONDBLCLK;
                return GetX();

            case MessageDecoder.WM_XBUTTONDOWN:
            case MessageDecoder.WM_XBUTTONUP:
            case MessageDecoder.WM_XBUTTONDBLCLK:
                return GetX();
        }

        MouseButton? GetX()
        {
            var xb = wParam.Value.HIWORD();
            if (xb == 1)
                return MouseButton.X1;

            if (xb == 2)
                return MouseButton.X2;

            return null;
        }
        return null;
    }

    internal new void OnKeyPressEvent(KeyPressEventArgs e)
    {
        OnKeyPressEvent(e, this);
        if (e.Handled)
            return;

        base.OnKeyPressEvent(e);
    }

    internal new void OnKeyEvent(KeyEventArgs e)
    {
        if (EnableDiagnosticKeys)
        {
            if (e.Key == VIRTUAL_KEY.VK_F5)
            {
                if (e.IsDown)
                {
                    MeasureWindow(true);
                    e.Handled = true;
                }
                return;
            }

            if (e.Key == VIRTUAL_KEY.VK_F6)
            {
                var shift = NativeWindow.IsKeyPressed(VIRTUAL_KEY.VK_SHIFT);
                if (e.IsDown && (HasFocus || shift))
                {
                    TraceInformation();
                    e.Handled = true;
                }
                return;
            }

            if (e.Key == VIRTUAL_KEY.VK_F7)
            {
                if (e.IsDown)
                {
                    var settings = CompositionDebugSettings.TryGetSettings(Compositor);
                    if (settings != null)
                    {
                        if (_showOverdraw)
                        {
                            settings.HeatMaps.Hide(FrameVisual);
                        }
                        else
                        {
                            var shift = NativeWindow.IsKeyPressed(VIRTUAL_KEY.VK_SHIFT);
                            if (shift)
                            {
                                var control = NativeWindow.IsKeyPressed(VIRTUAL_KEY.VK_CONTROL);
                                if (control)
                                {
                                    settings.HeatMaps.ShowRedraw(FrameVisual);
                                }
                                else
                                {
                                    settings.HeatMaps.ShowMemoryUsage(FrameVisual);
                                }
                            }
                            else
                            {
                                settings.HeatMaps.ShowOverdraw(FrameVisual, CompositionDebugOverdrawContentKinds.All);
                            }
                        }
                        _showOverdraw = !_showOverdraw;
                        e.Handled = true;
                    }
                }
                return;
            }

            if (e.Key == VIRTUAL_KEY.VK_F8)
            {
                if (e.IsDown)
                {
                    DXGIFunctions.DXGIReportLiveObjects();
                }
            }

#if NETFRAMEWORK
            if (e.Key == VIRTUAL_KEY.VK_F9)
            {
                if (e.IsDown)
                {
                    var vt = new VisualsTree();
                    vt.SetCurrentWindow(this);
                    vt.Show(NativeWindow.FromHandle(Handle));
                }
            }
#endif

            if (e.Key == VIRTUAL_KEY.VK_F11)
            {
                if (e.IsDown)
                {
                    Application.Trace("GC.Collect");
                    GC.Collect();
                    e.Handled = true;
                }
                return;
            }
        }

        OnKeyEvent(e, this, 0);
        if (e.Handled)
            return;

        if (e.Key == VIRTUAL_KEY.VK_TAB && e.IsDown && HandleTabKeyDown(e))
            return;

        base.OnKeyEvent(e);
    }

    /// <summary>
    /// Moves the focus to the next focusable visual element in the specified direction.
    /// </summary>
    /// <param name="direction">The direction in which to move the focus. This determines the next focusable element.</param>
    public virtual void MoveFocus(FocusDirection direction)
    {
        var before = FocusedVisual;
        if (before != null)
        {
            FocusedVisual = before.GetFocusable(direction);
        }
        else
        {
            FocusedVisual = GetFocusable(direction);
        }
    }

    /// <summary>
    /// Handles the behavior of the Tab key press to move focus between focusable visuals.
    /// </summary>
    /// <param name="e">The <see cref="KeyEventArgs"/> instance containing the event data.</param>
    /// <returns><see langword="true"/> if the focus was successfully moved; otherwise, <see langword="false"/>.</returns>
    protected virtual bool HandleTabKeyDown(KeyEventArgs e)
    {
        var shift = NativeWindow.IsKeyPressed(VIRTUAL_KEY.VK_SHIFT);
        MoveFocus(shift ? FocusDirection.Previous : FocusDirection.Next);
        return true;
    }

#if DEBUG
#pragma warning disable CA1822 // Mark members as static
    private void CheckVisualsTree()
#pragma warning restore CA1822 // Mark members as static
    {
        //var tree = _visualsTree;
        //if (tree == null)
        //    return;

        //var invisibles = tree.Where(q => !q.IsActuallyVisible).ToList();
        //if (invisibles.Count > 0)
        //    throw new InvalidOperationException();
    }
#endif

    internal void AddVisual(Visual visual, ref D2D_RECT_F renderBounds)
    {
        if (visual is Window win && win != this)
            throw new WiceException("0026: Cannot add a child window to this window.");

        if (!visual.DisablePointerEvents)
        {
            var tree = _visualsTree;
            if (tree != null)
            {
                if (renderBounds.IsEmpty)
                {
                    if (visual._lastHitTestTree != null)
                    {
                        visual._lastHitTestTree.Remove(visual);
                        visual._lastHitTestTree = null;
                        visual._lastHitTestBounds = D2D_RECT_F.Invalid;
                    }
                }
                else if (!ReferenceEquals(visual._lastHitTestTree, tree) || visual._lastHitTestBounds != renderBounds)
                {
                    tree.Move(visual, renderBounds);
                    visual._lastHitTestTree = tree;
                    visual._lastHitTestBounds = renderBounds;
                }
            }

            // vtree is recomputed, remove the tooltip
            //RemoveToolTip(EventArgs.Empty);
        }
    }

    internal void RemoveVisual(Visual visual)
    {
        _visualsTree?.Remove(visual);
        visual._lastHitTestTree = null;
        visual._lastHitTestBounds = D2D_RECT_F.Invalid;
        _mousedEnteredVisuals.Remove(visual);
        _ddEntered.Remove(visual);

        if (_mouseCaptorVisual == visual)
        {
            ReleaseMouseCapture();
        }

        if (_oldFocusedVisual == visual)
        {
            _oldFocusedVisual = null;
        }

        if (_focusedVisual == visual)
        {
            FocusedVisual = null;
        }
        else if (visual.IsFocused)
        {
            if (_caret.IsValueCreated && _caret.Value != null)
            {
                _caret.Value.IsShown = false;
            }
            RemoveFocusVisual();
        }

        foreach (var child in visual.Children.ToArray())
        {
            RemoveVisual(child);
        }
    }

    /// <summary>
    /// Retrieves the topmost modal visual based on its Z-index.
    /// </summary>
    /// <returns>The modal visual with the highest Z-index, or <see langword="null"/> if no modal visuals are present.</returns>
    public virtual Visual? GetTopModal()
    {
        Visual? top = null;
        int? topZ = null;
        foreach (var modal in ModalVisuals)
        {
            var z = modal.ZIndexOrDefault;
            if (top == null || Nullable.Compare(z, topZ) >= 0)
            {
                top = modal;
                topZ = z;
            }
        }
        return top;
    }

    /// <summary>
    /// Determines whether the specified visual can receive input.
    /// </summary>
    /// <param name="visual">The visual to evaluate for input eligibility. Cannot be <see langword="null"/>.</param>
    /// <returns><see langword="true"/> if the specified visual can receive input; otherwise, <see langword="false"/>.</returns>
    public virtual bool CanReceiveInput(Visual visual)
    {
        ExceptionExtensions.ThrowIfNull(visual, nameof(visual));
        if (visual.ReceivesInputEvenWithModalShown)
            return true;

        var topModal = GetTopModal();
        if (topModal == null)
            return true;

        if (topModal == visual)
            return true;

        var isChild = topModal.IsChild(visual);
        return isChild;
    }

    private bool OnKeyEvent(KeyEventArgs e, Visual visual, int level)
    {
        var children = visual.Children.ToArray(); // race condition (early keyboard event)
        if (EnableKeyEventTraces)
        {
            var sindent = new string(' ', level);
            Application.Trace(sindent + "processing key event " + e + " on " + visual.FullName);
            foreach (var child in children)
            {
                if (!CanReceiveInput(child))
                {
                    Application.Trace(sindent + " skip (CanReceiveInput=false): " + child.Level + "/" + child.ZIndexOrDefault + " " + child.FullName);
                    continue;
                }

                child.OnKeyEvent(e);
                if (e.Handled)
                {
                    Application.Trace(sindent + " is handled by: " + child.Level + "/" + child.ZIndexOrDefault + " " + child.FullName);
                    return true;
                }
            }

            foreach (var child in children)
            {
                if (OnKeyEvent(e, child, level + 1))
                {
                    Application.Trace(sindent + " was handled below: " + child.Level + "/" + child.ZIndexOrDefault + " " + child.FullName);
                    return true;
                }
            }
            Application.Trace(sindent + " is not handled");
        }
        else
        {
            foreach (var child in children)
            {
                if (!CanReceiveInput(child))
                    continue;

                child.OnKeyEvent(e);
                if (e.Handled)
                    return true;
            }

            foreach (var child in children)
            {
                if (OnKeyEvent(e, child, level + 1))
                    return true;
            }
        }
        return false;
    }

    private bool OnKeyPressEvent(KeyPressEventArgs e, Visual visual)
    {
        var children = visual.Children.ToArray(); // race condition (early keyboard event)
        if (children == null)
            return false;

        foreach (var child in children)
        {
            if (!CanReceiveInput(child))
                continue;

            child.OnKeyPressEvent(e);
            if (e.Handled)
                return true;
        }

        foreach (var child in children)
        {
            if (OnKeyPressEvent(e, child))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Sets the position of the caret within the specified rectangular bounds.
    /// </summary>
    /// <remarks>This method must be called on the window's message thread. Failure to do so may result in
    /// undefined behavior.</remarks>
    /// <param name="rc">A <see cref="D2D_RECT_F"/> structure that defines the rectangular area where the caret should be positioned.</param>
    public void SetCaretPosition(D2D_RECT_F rc)
    {
        lock (_lock)
        {
            _pendingCaretRect = rc;
        }
        Native.PostMessage(WM_SETCARETPOS, WPARAM.Null, LPARAM.Null);
    }

    private void SetCaretPosition()
    {
        D2D_RECT_F? pending;
        lock (_lock)
        {
            pending = _pendingCaretRect;
            _pendingCaretRect = null;
        }

        if (!pending.HasValue)
            return;

        var rc = pending.Value;
        Native.CreateCaret((int)Math.Round(rc.Width), (int)Math.Round(rc.Height));
        NativeWindow.SetCaretPosition((int)Math.Round(rc.left), (int)Math.Round(rc.top));
    }

    private sealed class Scheduler(Window window) : TaskScheduler
    {
        public Window Window { get; } = window;

        protected override bool TryExecuteTaskInline(Task task, bool taskWasPreviouslyQueued) => false;
        protected override IEnumerable<Task> GetScheduledTasks() => Window._tasks;
        protected override void QueueTask(Task task)
        {
            ExceptionExtensions.ThrowIfNull(task, nameof(task));

            Window._tasks.Add(task);
            Window.NativeIfCreated?.PostMessage(WM_PROCESS_TASKS);
        }

        public new bool TryExecuteTask(Task task) => base.TryExecuteTask(task);
    }

    private static LRESULT SafeWindowProc(HWND hwnd, uint msg, WPARAM wParam, LPARAM lParam)
    {
        if (Application.IsDebuggerAttached)
            return WindowProc(hwnd, msg, wParam, lParam);

        try
        {
            return WindowProc(hwnd, msg, wParam, lParam);
        }
        catch (Exception e)
        {
            if (Application.ShowFatalErrorsOnUnhandledException)
            {
                var current = Application.Current;
                Application.AddError(e, false);

                if (msg == MessageDecoder.WM_DESTROY ||
                    msg == MessageDecoder.WM_NCDESTROY ||
                    msg == MessageDecoder.WM_CREATE ||
                    msg == MessageDecoder.WM_CLOSE ||
                    msg == MessageDecoder.WM_QUIT)
                {
                    var mainHwnd = Process.GetCurrentProcess().MainWindowHandle;
                    if (mainHwnd != IntPtr.Zero && mainHwnd != hwnd.Value)
                    {
                        hwnd.Value = mainHwnd;
                    }
                    else
                    {
                        hwnd.Value = 0;
                    }
                }

                if (Application.ShowFatalError(hwnd))
                {
                    current?.Exit();
                }
            }
            else
            {
                Application.AddError(e);
            }
            return LRESULT.Null;
        }
    }

    internal void HandleMouseDownRepeats(Visual visual, uint msg, MouseButtonEventArgs e)
    {
        if (e.RepeatDelay > 0)
        {
            if (!_repeatTimes.TryGetValue(e.Button, out var timer))
            {
                timer = new Timer(state =>
                {
                    RunTaskOnMainThread(() =>
                    {
                        var pt = Native.GetClientCursorPosition();
                        var keys = POINTER_MOD.POINTER_MOD_NONE;
                        if (NativeWindow.IsKeyPressed(VIRTUAL_KEY.VK_SHIFT))
                        {
                            keys |= POINTER_MOD.POINTER_MOD_SHIFT;
                        }

                        if (NativeWindow.IsKeyPressed(VIRTUAL_KEY.VK_CONTROL))
                        {
                            keys |= POINTER_MOD.POINTER_MOD_CTRL;
                        }

                        var e2 = new MouseButtonEventArgs(pt.x, pt.y, keys, (MouseButton)state!)
                        {
                            RepeatDelay = e.RepeatDelay,
                            RepeatInterval = e.RepeatInterval,
                        };

                        visual.OnMouseButtonEvent(msg, e2);

                        if (e2.RepeatInterval > 0)
                        {
                            if (_repeatTimes.TryGetValue(e2.Button, out var current) && ReferenceEquals(current, timer))
                            {
                                try
                                {
                                    timer?.Change(e2.RepeatInterval, Timeout.Infinite);
                                }
                                catch (ObjectDisposedException)
                                {
                                    // timer was concurrently disposed
                                }
                            }
                        }
                        else
                        {
                            RemoveMouseDownRepeatTimer(e2.Button);
                        }
                    });
                }, e.Button, e.RepeatDelay, Timeout.Infinite);

                timer = _repeatTimes.AddOrUpdate(e.Button, timer, (k, o) =>
                {
                    try
                    {
                        o.Dispose();
                    }
                    catch
                    {
                        // continue
                    }
                    return timer;
                });
            }
        }
        else
        {
            RemoveMouseDownRepeatTimer(e.Button);
        }
    }

    internal void RemoveMouseDownRepeatTimer(MouseButton mouseUpButton)
    {
        _repeatTimes.TryRemove(mouseUpButton, out var timer);
        if (timer != null)
        {
            try
            {
                timer?.Dispose();
            }
            catch
            {
                // continue
            }
        }
    }

    /// <summary>
    /// Retrieves the <see cref="Window"/> instance associated with the specified window handle.
    /// </summary>
    /// <param name="hwnd">The handle of the window for which to retrieve the associated <see cref="Window"/> instance.</param>
    /// <returns>The <see cref="Window"/> instance associated with the specified handle, or <see langword="null"/> if no instance
    /// is associated.</returns>
    public static Window? GetWindow(HWND hwnd)
    {
        var ptr = NativeWindow.GetUserData(hwnd);
        if (ptr == 0)
            return null;

        var handle = GCHandle.FromIntPtr(ptr);
        return (Window?)handle.Target;
    }

    private static LRESULT CompositionWindowProc(Window? win, HWND hwnd, uint msg, WPARAM wParam, LPARAM lParam, out bool callDef)
    {
        RECT rc;
        callDef = !WiceCommons.DwmDefWindowProc(hwnd, msg, wParam, lParam, out var ret);
        switch (msg)
        {
            case MessageDecoder.WM_NCCREATE:
                unsafe
                {
                    var ptr = *(nint*)lParam.Value; // first parameter of CREATESTRUCTW is lpCreateParams
                    NativeWindow.SetUserData(hwnd, ptr);
                }
                break;

            // note: you can be here just because the window as WS_VISIBLE and is created (even with WS_EX_NOACTIVATE)
            case MessageDecoder.WM_ACTIVATE:
                const int WA_CLICKACTIVE = 2;
                var activateState = wParam.Value.LOWORD();
                win?.OnWmActivate(hwnd, activateState != 0, activateState == WA_CLICKACTIVE, new HWND(lParam.Value));
                break;

            case MessageDecoder.WM_NCCALCSIZE:
                if (win != null && win.WindowsFrameMode != WindowsFrameMode.Standard)
                {
                    if (wParam.Value.ToUInt32() != 0)
                    {
                        if (win.IsZoomed)
                        {
                            var monitor = win.GetMonitor();
                            if (monitor != null)
                            {
                                unsafe
                                {
                                    // this is a NCCALCSIZE_PARAMS but we only need the first RECT
                                    *(RECT*)lParam.Value = monitor.WorkingArea;
                                }
                            }
                        }

                        ret = LRESULT.Null;
                        callDef = false;
                    }
                }
                break;

            case MessageDecoder.WM_NCPAINT:
                win?.OnWmNcPaint();
                break;

            case MessageDecoder.WM_NCMOUSEMOVE: // REVIEW: handle WM_NCMOUSELEAVE?
                if (win != null && win.WindowsFrameMode != WindowsFrameMode.Standard)
                {
                    var titleBar = win.MainTitleBar;
                    if (titleBar != null)
                    {
                        var ht = (HT)wParam.Value.ToUInt32();
                        switch (ht)
                        {
                            case HT.HTCLOSE:
                            case HT.HTMAXBUTTON:
                            case HT.HTMINBUTTON:
                            case HT.HTCAPTION:
                                mouseMove(MessageDecoder.WM_MOUSEMOVE);
                                break;

                            // I don't know why but mouse leave is not sent, so we detect it when we're on the edge
                            case HT.HTBOTTOM:
                            case HT.HTBOTTOMLEFT:
                            case HT.HTBOTTOMRIGHT:
                            case HT.HTLEFT:
                            case HT.HTRIGHT:
                            case HT.HTTOP:
                            case HT.HTTOPLEFT:
                            case HT.HTTOPRIGHT:
                                mouseMove(MessageDecoder.WM_MOUSELEAVE);
                                break;
                        }

                        callDef = false;
                        ret = LRESULT.Null;

                        void mouseMove(uint msg2)
                        {
                            rc = win.WindowRect;
                            var ncx = lParam.Value.SignedLOWORD();
                            var ncy = lParam.Value.SignedHIWORD();
                            var clix = ncx - rc.left;
                            var cliy = ncy - rc.top;
                            // note border is not rendered so we don't use it
                            win.OnMouseEvent(msg2, new MouseEventArgs(clix, cliy, 0));
                        }
                    }
                }
                break;

            case MessageDecoder.WM_NCHITTEST:
                if (win == null)
                    break;

                switch (win.WindowsFrameMode)
                {
                    case WindowsFrameMode.Merged:
                        // see https://docs.microsoft.com/en-us/windows/win32/dwm/customframe#appendix-c-hittestnca-function
                        if (ret.Value == 0)
                        {
                            if (win.ExtendFrameIntoClientRect.HasValue)
                            {
                                rc = win.ExtendFrameIntoClientRect.Value;
                            }
                            else
                            {
                                rc = new RECT(1, 1, 1, 1);
                            }

                            ret = new LRESULT { Value = new IntPtr((int)NativeWindow.NonClientHitTest(hwnd, lParam, ref rc)) };
                            callDef = false;
                        }
                        break;

                    case WindowsFrameMode.None:
                        var htn = HitTestWithoutWindowsFrame();
                        if (htn.HasValue)
                        {
                            ret = new LRESULT { Value = new IntPtr((int)htn.Value) };
                            callDef = false;
                        }

                        HT? HitTestWithoutWindowsFrame()
                        {
                            rc = win.WindowRect;
                            var ncx = lParam.Value.SignedLOWORD();
                            var ncy = lParam.Value.SignedHIWORD();
                            var clix = ncx - rc.left;
                            var cliy = ncy - rc.top;
                            if (clix >= 0 && clix < rc.Width && cliy >= 0 && cliy <= rc.Height)
                            {
                                if (win.IsResizable)
                                {
                                    if (clix < win.BorderWidth)
                                    {
                                        if (cliy <= win.BorderHeight)
                                            return HT.HTTOPLEFT;

                                        if (cliy >= (rc.Height - win.BorderHeight))
                                            return HT.HTBOTTOMLEFT;

                                        return HT.HTLEFT;
                                    }

                                    if (clix > (rc.Width - win.BorderWidth))
                                    {
                                        if (cliy <= win.BorderHeight)
                                            return HT.HTTOPRIGHT;

                                        if (cliy >= (rc.Height - win.BorderHeight))
                                            return HT.HTBOTTOMRIGHT;

                                        return HT.HTRIGHT;
                                    }

                                    if (cliy < win.BorderHeight)
                                        return HT.HTTOP;

                                    if (cliy > (rc.Height - win.BorderHeight))
                                        return HT.HTBOTTOM;
                                }

                                var cli = D2D_RECT_F.Sized(clix, cliy, 0, 0);
                                var titleBar = win.MainTitleBar;
                                if (titleBar != null && titleBar.AbsoluteRenderBounds.Contains(cli))
                                    return titleBar.HitTest(cli);
                            }
                            return null;
                        }
                        break;
                }
                break;
        }
        return ret;
    }

    private static LRESULT WindowProc(HWND hwnd, uint msg, WPARAM wParam, LPARAM lParam)
    {
#if DEBUG
        if (msg != MessageDecoder.WM_SETCURSOR && msg != MessageDecoder.WM_NCMOUSEMOVE &&
            msg != MessageDecoder.WM_NCHITTEST && msg != MessageDecoder.WM_MOUSEMOVE &&
            msg != MessageDecoder.WM_MOUSELEAVE && msg != MessageDecoder.WM_NCMOUSELEAVE &&
            msg != MessageDecoder.WM_MOUSEHOVER &&
            msg != MessageDecoder.WM_SIZE && msg != MessageDecoder.WM_ENTERIDLE && msg != MessageDecoder.WM_GETOBJECT &&
            msg != MessageDecoder.WM_MOVE && msg != MessageDecoder.WM_MOVING &&
            msg != MessageDecoder.WM_GETMINMAXINFO && msg != MessageDecoder.WM_ERASEBKGND &&
            msg != MessageDecoder.WM_PAINT && msg != MessageDecoder.WM_NCPAINT && msg != MessageDecoder.WM_GETICON &&
            msg != MessageDecoder.WM_WINDOWPOSCHANGED && msg != MessageDecoder.WM_WINDOWPOSCHANGING)
        {
            //Application.Trace("msg: " + WiceCommons.DecodeMessage(hwnd, msg, wParam, lParam));
        }
#endif

        var win = GetWindow(hwnd);
        if (win != null)
        {
            var localRet = win.WindowProc(msg, wParam, lParam, out var handled);
            if (handled)
                return localRet;
        }

        var ret = CompositionWindowProc(win, hwnd, msg, wParam, lParam, out var callDef);
        if (!callDef)
            return ret;

        POINT pt;
        Orientation orientation;
        MA ma;
        HT ht;
        switch (msg)
        {
            // I don't know why we must do this, it should be automatic but somehow the nc mouse handling is broken and doesn't always send syscommands...
            // so we do it ourselves
            case MessageDecoder.WM_NCLBUTTONDOWN:
                if (win == null)
                    break;

                if (win.WindowsFrameMode != WindowsFrameMode.Standard)
                {
                    ht = (HT)wParam.Value.ToUInt32();
                    switch (ht)
                    {
                        case HT.HTCLOSE:
                            WiceCommons.SendMessageW(hwnd, MessageDecoder.WM_SYSCOMMAND, new WPARAM { Value = (int)SC.SC_CLOSE });
                            return LRESULT.Null;

                        case HT.HTMAXBUTTON:
                            if (win.IsZoomed)
                            {
                                WiceCommons.SendMessageW(hwnd, MessageDecoder.WM_SYSCOMMAND, new WPARAM { Value = (int)SC.SC_RESTORE });
                            }
                            else
                            {
                                WiceCommons.SendMessageW(hwnd, MessageDecoder.WM_SYSCOMMAND, new WPARAM { Value = (int)SC.SC_MAXIMIZE });
                            }
                            return LRESULT.Null;

                        case HT.HTMINBUTTON:
                            WiceCommons.SendMessageW(hwnd, MessageDecoder.WM_SYSCOMMAND, new WPARAM { Value = (int)SC.SC_MINIMIZE });
                            return LRESULT.Null;
                    }
                }
                return NativeWindow.DefWindowProc(hwnd, msg, wParam, lParam);

            case MessageDecoder.WM_LBUTTONDOWN:
            case MessageDecoder.WM_LBUTTONUP:
            case MessageDecoder.WM_LBUTTONDBLCLK:
            case MessageDecoder.WM_RBUTTONDOWN:
            case MessageDecoder.WM_RBUTTONUP:
            case MessageDecoder.WM_RBUTTONDBLCLK:
            case MessageDecoder.WM_MBUTTONDOWN:
            case MessageDecoder.WM_MBUTTONUP:
            case MessageDecoder.WM_MBUTTONDBLCLK:
            case MessageDecoder.WM_XBUTTONDOWN:
            case MessageDecoder.WM_XBUTTONUP:
            case MessageDecoder.WM_XBUTTONDBLCLK:
                var button = MessageToButton(msg, wParam, out var cmsg);
                if (button.HasValue)
                {
                    win?.OnMouseButtonEvent(cmsg, new MouseButtonEventArgs(lParam.Value.SignedLOWORD(), lParam.Value.SignedHIWORD(), (POINTER_MOD)wParam.Value.LOWORD(), button.Value));
                }
                break;

            case MessageDecoder.WM_POINTERDOWN:
            case MessageDecoder.WM_POINTERUP:
                if (win == null)
                    break;

                pt = new POINT(lParam.Value.SignedLOWORD(), lParam.Value.SignedHIWORD());
                pt = win.Native.ScreenToClient(pt);
                var pce = new PointerContactChangedEventArgs(
                    wParam.GetPointerId(),
                    pt.x,
                    pt.y,
                    wParam.GetPointerFlags(),
                    msg == MessageDecoder.WM_POINTERUP);
                var info = pce.PointerInfo;
                var isUp = msg == MessageDecoder.WM_POINTERUP;

                // determine double click
                if (!isUp)
                {
                    var cx = WiceCommons.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_CXDOUBLECLK);
                    var cy = WiceCommons.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_CYDOUBLECLK);

                    var ticksPerMs = (ulong)Math.Max(1L, Stopwatch.Frequency / 1000L);
                    pce.IsDoubleClick = win._lastPointerDownTime != 0
                        && ((win._lastPointerDownTime + WiceCommons.GetDoubleClickTime() * ticksPerMs) > info.PerformanceCount)
                        && (Math.Abs(win._lastPointerDownPositionX - pt.x) < cx)
                        && (Math.Abs(win._lastPointerDownPositionY - pt.y) < cy);

                    if (pce.IsDoubleClick)
                    {
                        win._lastPointerDownTime = 0;
                    }
                    else
                    {
                        win._lastPointerDownPositionX = pt.x;
                        win._lastPointerDownPositionY = pt.y;
                        win._lastPointerDownTime = info.PerformanceCount;
                    }
                }

                win.OnPointerContactChangedEvent(pce);

                // unhandled? send as mouse event
                if (!pce.Handled)
                {
                    uint buttonMsg;
                    var mb = pce.MouseButton;

                    if (!mb.HasValue)
                    {
                        // huh? which button then?
                        Application.Trace("msg: " + WiceCommons.MsgToString(msg) + " unhandled");
                        break;
                    }

                    switch (mb)
                    {
                        default:
                        case MouseButton.Left:
                            if (pce.IsDoubleClick)
                            {
                                buttonMsg = MessageDecoder.WM_LBUTTONDBLCLK;
                            }
                            else
                            {
                                buttonMsg = isUp ? WiceCommons.WM_LBUTTONUP : WiceCommons.WM_LBUTTONDOWN;
                            }
                            break;

                        case MouseButton.Right:
                            if (pce.IsDoubleClick)
                            {
                                buttonMsg = MessageDecoder.WM_RBUTTONDBLCLK;
                            }
                            else
                            {
                                buttonMsg = isUp ? WiceCommons.WM_RBUTTONUP : WiceCommons.WM_RBUTTONDOWN;
                            }
                            break;

                        case MouseButton.Middle:
                            if (pce.IsDoubleClick)
                            {
                                buttonMsg = MessageDecoder.WM_MBUTTONDBLCLK;
                            }
                            else
                            {
                                buttonMsg = isUp ? WiceCommons.WM_MBUTTONUP : WiceCommons.WM_MBUTTONDOWN;
                            }
                            break;

                        case MouseButton.X1:
                            if (pce.IsDoubleClick)
                            {
                                buttonMsg = MessageDecoder.WM_XBUTTONDBLCLK;
                            }
                            else
                            {
                                buttonMsg = isUp ? WiceCommons.WM_XBUTTONUP : WiceCommons.WM_XBUTTONDOWN;
                            }
                            break;

                        case MouseButton.X2:
                            if (pce.IsDoubleClick)
                            {
                                buttonMsg = MessageDecoder.WM_XBUTTONDBLCLK;
                            }
                            else
                            {
                                buttonMsg = isUp ? WiceCommons.WM_XBUTTONUP : WiceCommons.WM_XBUTTONDOWN;
                            }
                            break;
                    }

                    var me = new MouseButtonEventArgs(pt.x, pt.y, (POINTER_MOD)info.dwKeyStates, mb.Value) { SourcePointerEvent = pce };
                    win.OnMouseButtonEvent(buttonMsg, me);
                }
                break;

            case MessageDecoder.WM_MOUSEHWHEEL:
            case MessageDecoder.WM_MOUSEWHEEL:
                if (win == null)
                    break;

                // wheel is relative to the screen, not the client
                pt = new POINT(lParam.Value.SignedLOWORD(), lParam.Value.SignedHIWORD());
                pt = win.Native.ScreenToClient(pt);
                orientation = msg == MessageDecoder.WM_MOUSEHWHEEL ? Orientation.Horizontal : Orientation.Vertical;
                win.OnMouseWheelEvent(new MouseWheelEventArgs(pt.x, pt.y, (POINTER_MOD)wParam.Value.LOWORD(), wParam.Value.SignedHIWORD(), orientation));
                break;

            case MessageDecoder.WM_POINTERHWHEEL:
            case MessageDecoder.WM_POINTERWHEEL:
                if (win == null)
                    break;

                pt = new POINT(lParam.Value.SignedLOWORD(), lParam.Value.SignedHIWORD());
                pt = win.Native.ScreenToClient(pt);
                orientation = msg == MessageDecoder.WM_POINTERHWHEEL ? Orientation.Horizontal : Orientation.Vertical;
                var pwe = new PointerWheelEventArgs(wParam.GetPointerId(), pt.x, pt.y, wParam.Value.SignedHIWORD(), orientation);
                win.OnPointerWheelEvent(pwe);

                // unhandled? send as mouse event
                if (!pwe.Handled)
                {
                    var winfo = pwe.PointerInfo;
                    var mwe = new MouseWheelEventArgs(pt.x, pt.y, (POINTER_MOD)winfo.dwKeyStates, wParam.Value.SignedHIWORD(), orientation) { SourcePointerEvent = pwe };
                    win.OnMouseWheelEvent(mwe);
                }
                break;

            case MessageDecoder.WM_MOUSEACTIVATE:
                if (win == null)
                    break;

                ht = (HT)lParam.Value.SignedLOWORD();
                ma = win.OnMouseActivate(new HWND { Value = (nint)wParam.Value }, lParam.Value.HIWORD(), ht);
                if (ma == MA.MA_DONT_HANDLE)
                    return NativeWindow.DefWindowProc(hwnd, msg, wParam, lParam);

                return new LRESULT { Value = (int)ma };

            case MessageDecoder.WM_ACTIVATEAPP:
                win?.OnWmActivateApp(wParam.Value != 0, (int)lParam.Value.ToInt64());
                break;

            case MessageDecoder.WM_WINDOWPOSCHANGING:
                if (win != null)
                {
                    win.UpdateMonitor();
                    unsafe
                    {
                        var pos = *(WINDOWPOS*)lParam.Value;
                        var pose = new ValueEventArgs<WINDOWPOS>(pos, false, isCancellable: true);
                        win?.OnPositionChanging(win, pose);
                        if (pose.Cancel) // cancel here means "handled"
                        {
                            *(WINDOWPOS*)lParam.Value = pose.Value;
                            return new LRESULT { Value = 0 };
                        }
                    }
                }
                return NativeWindow.DefWindowProc(hwnd, msg, wParam, lParam);

            case MessageDecoder.WM_WINDOWPOSCHANGED:
                if (win != null)
                {
                    win.UpdateMonitor();
                    unsafe
                    {
                        var pos = *(WINDOWPOS*)lParam.Value;
                        var pose = new ValueEventArgs<WINDOWPOS>(pos, isCancellable: true);
                        win?.OnPositionChanged(win, pose);
                        if (pose.Cancel) // cancel here means "handled"
                            return new LRESULT { Value = 0 };
                    }
                }
                return NativeWindow.DefWindowProc(hwnd, msg, wParam, lParam);

            case MessageDecoder.WM_POINTERACTIVATE:
                if (win == null)
                    break;

                ht = (HT)wParam.Value.SignedHIWORD();
                var ea = new PointerActivateEventArgs(wParam.GetPointerId(), new HWND { Value = lParam.Value }, ht);
                var pa = win.OnPointerActivate(ea);
                if (pa == PA.PA_DONT_HANDLE)
                {
                    // mouse fallback, note we don't have a "mouse message"
                    ma = win.OnMouseActivate(new HWND { Value = lParam.Value }, 0, ht);
                    switch (ma)
                    {
                        case MA.MA_ACTIVATE:
                        case MA.MA_ACTIVATEANDEAT:
                            pa = PA.PA_ACTIVATE;
                            break;

                        case MA.MA_NOACTIVATE:
                        case MA.MA_NOACTIVATEANDEAT:
                            pa = PA.PA_NOACTIVATE;
                            break;

                        default:
                            return NativeWindow.DefWindowProc(hwnd, msg, wParam, lParam);

                    }
                }

                return new LRESULT { Value = (int)pa };

            case MessageDecoder.WM_MOUSEMOVE:
            case MessageDecoder.WM_MOUSEHOVER:
                if (win == null)
                    break;

                if (!win._mouseTracking && msg == MessageDecoder.WM_MOUSEMOVE)
                {
                    var tme = new TRACKMOUSEEVENT();
                    unsafe
                    {
                        tme.cbSize = (uint)sizeof(TRACKMOUSEEVENT);
                    }
                    tme.hwndTrack = hwnd;
                    tme.dwFlags = TRACKMOUSEEVENT_FLAGS.TME_HOVER | TRACKMOUSEEVENT_FLAGS.TME_LEAVE;

                    uint time;
                    if (win.CurrentToolTip != null)
                    {
                        time = win.Theme.ToolTipReshowTime;
                        if (time <= 0)
                        {
                            time = WiceCommons.GetDoubleClickTime() / 5;
                        }
                    }
                    else
                    {
                        time = win.Theme.ToolTipInitialTime;
                        if (time <= 0)
                        {
                            time = WiceCommons.GetDoubleClickTime();
                        }
                    }

                    tme.dwHoverTime = time;
                    WiceCommons.TrackMouseEvent(ref tme);

                    // https://stackoverflow.com/a/51037982/403671
                    WiceCommons.SetTimer(hwnd, MOUSE_TRACK_TIMER_ID, 250, null);
                }

                win.OnMouseEvent(msg, new MouseEventArgs(lParam.Value.SignedLOWORD(), lParam.Value.SignedHIWORD(), (POINTER_MOD)wParam.Value.ToUInt32()));
                win._mouseTracking = msg == MessageDecoder.WM_MOUSEMOVE; // false when hover
                break;

            case MessageDecoder.WM_POINTERUPDATE:
                if (win == null)
                    break;

                pt = new POINT(lParam.Value.SignedLOWORD(), lParam.Value.SignedHIWORD());
                pt = win.Native.ScreenToClient(pt);
                var ppe = new PointerUpdateEventArgs(
                    wParam.GetPointerId(),
                    pt.x,
                    pt.y,
                    wParam.GetPointerFlags()
                    );
                win.OnPointerUpdate(ppe);

                // unhandled? send as mouse event
                if (!ppe.Handled)
                {
                    win.OnMouseEvent(ppe.IsInContact ? WiceCommons.WM_MOUSEMOVE : WiceCommons.WM_MOUSEHOVER, new MouseEventArgs(ppe.X, ppe.Y, 0) { SourcePointerEvent = ppe });
                }
                break;

            case MessageDecoder.WM_TIMER:
                // https://stackoverflow.com/a/51037982/403671
                if (wParam.Value == MOUSE_TRACK_TIMER_ID)
                {
                    onMouseLeave(false);
                    break;
                }
                return NativeWindow.DefWindowProc(hwnd, msg, wParam, lParam);

            case MessageDecoder.WM_MOUSELEAVE:
                if (win == null)
                    break;

                var ttHandle = HWND.Null;
                if (win.CurrentToolTip is Window tt && tt._native?.IsValueCreated == true)
                {
                    ttHandle = tt.Native.Handle;
                }

                if (NativeWindow.DidMouseLeaveWindow(hwnd, ttHandle))
                {
                    onMouseLeave(true);
                    break;
                }

                void onMouseLeave(bool raiseEvent)
                {
                    if (win == null)
                        return;

                    if (raiseEvent)
                    {
                        pt = win.Native.GetClientCursorPosition();
                        win.OnMouseEvent(msg, new MouseEventArgs(pt.x, pt.y, 0));
                    }
                    win._mouseTracking = false;

                    // https://stackoverflow.com/a/51037982/403671
                    WiceCommons.KillTimer(hwnd, MOUSE_TRACK_TIMER_ID);
                }
                return NativeWindow.DefWindowProc(hwnd, msg, wParam, lParam);

            case MessageDecoder.WM_POINTERENTER:
                if (win == null)
                    break;

                pt = new POINT(lParam.Value.SignedLOWORD(), lParam.Value.SignedHIWORD());
                pt = win.Native.ScreenToClient(pt);
                win.OnPointerEnter(new PointerEnterEventArgs(
                    wParam.GetPointerId(),
                    pt.x,
                    pt.y,
                    wParam.GetPointerFlags()));
                break;

            case MessageDecoder.WM_POINTERLEAVE:
                if (win == null)
                    break;

                pt = new POINT(lParam.Value.SignedLOWORD(), lParam.Value.SignedHIWORD());
                pt = win.Native.ScreenToClient(pt);
                win.OnPointerLeave(new PointerLeaveEventArgs(
                    wParam.GetPointerId(),
                    pt.x,
                    pt.y,
                    wParam.GetPointerFlags())); break;

            case MessageDecoder.WM_SETFOCUS:
                if (win == null)
                    break;

                if (win.EnableFocusEventTraces)
                {
                    Application.Trace($"WM_SETFOCUS to {win} loser: {wParam} [{NativeWindow.FromHandle(hwnd)}]");
                }
                win.HasFocus = true;
                break;

            case MessageDecoder.WM_KILLFOCUS:
                if (win == null)
                    break;

                if (win.EnableFocusEventTraces)
                {
                    Application.Trace($"WM_KILLFOCUS to {win} receiver: {wParam} [{NativeWindow.FromHandle(hwnd)}]");
                }

                win.HasFocus = false;
                break;

            case MessageDecoder.WM_DPICHANGED:
                if (win == null)
                    break;

                unsafe
                {
                    var newDpi = new D2D_SIZE_U(wParam.Value.LOWORD(), wParam.Value.HIWORD());
                    var rc = *(RECT*)lParam.Value;
                    var dpic = new DpiChangedEventArgs(newDpi, rc);
                    win.OnDpiChanged(win, dpic);
                    if (dpic.Handled)
                        break;

                    WiceCommons.SetWindowPos(win.Handle, HWND.Null, rc.left, rc.top, rc.Width, rc.Height, SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);
                    if (win.Theme.Update(newDpi.width))
                    {
                        win._lastClipFrameKey = null;
                        win.Invalidate(VisualPropertyInvalidateModes.Measure, new DpiChangedInvalidateReason(newDpi));
                    }
                }
                return 0;

            case MessageDecoder.WM_DPICHANGED_AFTERPARENT:
                win?.OnDpiChangedAfterParent(win, EventArgs.Empty);
                break;

            case MessageDecoder.WM_DPICHANGED_BEFOREPARENT:
                win?.OnDpiChangedBeforeParent(win, EventArgs.Empty);
                break;

            case WM_SETCARETPOS:
                if (win == null)
                    break;

                win.SetCaretPosition();
                break;

            case MessageDecoder.WM_SETTEXT:
                if (win == null)
                    break;

                win.MainTitleBar?.Update();
                return NativeWindow.DefWindowProc(hwnd, msg, wParam, lParam);

            case MessageDecoder.WM_SIZE:
                var sized = wParam.Value.ToUInt32();
                if (sized == WiceCommons.SIZE_MINIMIZED)
                    break;

                if (win == null)
                    break;

                win.OnWmSize();
                break;

            case MessageDecoder.WM_GETMINMAXINFO:
                if (win != null)
                {
                    unsafe
                    {
                        var mmi = *(MINMAXINFO*)lParam.Value;
                        if (win.OnWmGetMinMaxInfo(ref mmi))
                        {
                            *(MINMAXINFO*)lParam.Value = mmi;
                            break;
                        }
                    }
                }
                return NativeWindow.DefWindowProc(hwnd, msg, wParam, lParam);

            case MessageDecoder.WM_CHAR:
            case MessageDecoder.WM_SYSCHAR:
                if (win == null)
                    break;

                var e = new KeyPressEventArgs(wParam.Value.ToUInt32());
                win.OnPreviewKeyPress(win, e);
                if (e.Handled)
                    break;

                win.OnKeyPressEvent(e);
                if (e.Handled)
                    break;

                return NativeWindow.DefWindowProc(hwnd, msg, wParam, lParam);

            case MessageDecoder.WM_KEYDOWN:
            case MessageDecoder.WM_KEYUP:
            case MessageDecoder.WM_SYSKEYDOWN:
            case MessageDecoder.WM_SYSKEYUP:
                if (win == null)
                    break;

                var e2 = new KeyEventArgs((VIRTUAL_KEY)wParam.Value.ToUInt32(), (uint)lParam.Value.ToInt64());
                if (e2.IsUp)
                {
                    win.OnPreviewKeyUp(win, e2);
                }
                else
                {
                    win.OnPreviewKeyDown(win, e2);
                }
                if (e2.Handled)
                    break;

                win.OnKeyEvent(e2);
                if (e2.Handled)
                    break;

                return NativeWindow.DefWindowProc(hwnd, msg, wParam, lParam);

            case MessageDecoder.WM_ENTERSIZEMOVE:
                if (win == null)
                    break;

                win._isInSizeMove = true;
                break;

            case MessageDecoder.WM_EXITSIZEMOVE:
                if (win == null)
                    break;

                win._isInSizeMove = false;
                win.UpdateMonitor();
                break;

            case MessageDecoder.WM_DESTROY:
                if (win == null)
                    break;

                win.OnWmDestroy();
                break;

            case MessageDecoder.WM_NCDESTROY:
                var userData = NativeWindow.GetUserData(hwnd);
                if (userData != 0)
                {
                    NativeWindow.SetUserData(hwnd, 0);
                    var gcHandle = GCHandle.FromIntPtr(userData);
                    if (gcHandle.IsAllocated)
                    {
                        gcHandle.Free();
                    }
                }
                return NativeWindow.DefWindowProc(hwnd, msg, wParam, lParam);

            case MessageDecoder.WM_CLOSE:
                if (win == null)
                    break;

                var ec = new ClosingEventArgs();
                win.OnClosing(win, ec);
                if (ec.Cancel)
                    break;

                return NativeWindow.DefWindowProc(hwnd, msg, wParam, lParam);

            case MessageDecoder.WM_MOVE:
                if (win == null)
                    break;

                win.OnMoved(win, EventArgs.Empty);
                win.OnPropertyChanged(nameof(WindowRect));
                return NativeWindow.DefWindowProc(hwnd, msg, wParam, lParam);

            case MessageDecoder.WM_MOVING:
                if (win == null)
                    break;

                unsafe
                {
                    var rect = *(RECT*)lParam.Value;
                    var re = new ValueEventArgs<RECT>(rect, false, true);
                    win.OnMoving(win, re);
                    var p = (RECT*)lParam.Value;
                    p->left = re.Value.left;
                    p->top = re.Value.top;
                    p->right = re.Value.right;
                    p->bottom = re.Value.bottom;
                    win.OnPropertyChanged(nameof(WindowRect));
                    if (re.Cancel)
                        return new LRESULT { Value = BOOL.TRUE };
                }
                return NativeWindow.DefWindowProc(hwnd, msg, wParam, lParam);

            case MessageDecoder.WM_PAINT:
                NativeWindow.OnPaint(hwnd);
                break;

            case WM_PROCESS_TASKS:
                if (win == null)
                    break;

                win.ProcessTasks();
                break;

            case WM_PROCESS_INVALIDATIONS:
                if (win == null)
                    break;

                win.ProcessInvalidations();
                break;

            default:
                return NativeWindow.DefWindowProc(hwnd, msg, wParam, lParam);
        }
        return LRESULT.Null;
    }

    private const uint MOUSE_TRACK_TIMER_ID = 0xA1CEA1CE;
    private const uint WM_PROCESS_INVALIDATIONS = Application.WM_HOSTQUIT - 1;
    private const uint WM_SETCARETPOS = MessageDecoder.WM_APP - 2;
    private const uint WM_PROCESS_TASKS = Application.WM_HOSTQUIT - 3;
    internal const uint WM_MOUSEENTER = 1; // pseudo message for us
}
