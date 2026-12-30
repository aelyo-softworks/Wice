namespace Wice;

/// <summary>
/// Text box optimized for large content with virtualized viewport rendering, deferred background parsing,
/// selection, clipboard support, delta undo/redo, and plain-text editing.
/// </summary>
public partial class FastTextBox : TextBox
{
    private const int _defaultUndoCapacity = 500;

    private TextContainer _container;
    private IComObject<IDWriteTextLayout>? _layout;
    private TextContainer? _layoutContainer;
    private int _layoutLineNumber = -1;
    private float _layoutMaxWidth;
    private float _layoutMaxHeight;
    private int _layoutRevision = -1;
    private int _viewportFirstLine;
    private int _viewportLastLine = -1;
    private int[] _viewportLineOffsets = [];
    private int _currentLineNumber;
    private float _verticalSubLineOffset;
    private float _lastAppliedViewerWidth;
    private Viewer? _trackedViewer;
    private string? _renderedText;
    private bool _syncingBaseText;

    private TextPosition _caret;
    private TextPosition _anchor;
    private float _preferredX;
    private bool _fastSelecting;
    private readonly List<EditDelta> _undoDeltas = [];
    private readonly Stack<EditDelta> _redoDeltas = new();

    /// <summary>
    /// Raised as lines are being parsed/loaded. Can be raised from a background thread.
    /// </summary>
    public event EventHandler<LoadEventArgs>? Loading;

    /// <summary>
    /// Raised when parsing/loading completes (synchronously or asynchronously). Can be raised from a background thread.
    /// </summary>
    public event EventHandler<LoadEventArgs>? Loaded;

    /// <summary>
    /// Raised when the caret position or selection range changes in virtualized mode.
    /// </summary>
    public event EventHandler? SelectionChanged;

    /// <summary>
    /// Creates a new <see cref="FastTextBox"/>. Editing is disabled by default and can be enabled via <see cref="TextBox.IsEditable"/>.
    /// </summary>
    public FastTextBox()
        : base()
    {
        _container = new TextContainer(this, null);
        base.IsEnabled = true;
        base.IsEditable = false;
        AcceptsReturn = true;
    }

    /// <inheritdoc/>
    protected override bool TransformMaxed => HasFallback;

    /// <inheritdoc/>
    protected override bool UseBaseInputHandling => HasFallback;

    /// <inheritdoc/>
    protected override string RenderedText => HasFallback ? base.Text : (_renderedText ?? string.Empty);

    /// <summary>
    /// True when the visual uses base <see cref="TextBox"/> logic (fallback mode). False when using the fast viewported renderer.
    /// </summary>
    protected virtual bool HasFallback { get; set; }

    /// <summary>
    /// Gets the number of parsed lines (0 when in fallback or not yet parsed).
    /// </summary>
    [Category(CategoryLive)]
    public int LineCount => HasFallback ? 0 : _container.LineCount;

    /// <summary>
    /// Gets whether the last loading/parsing operation was canceled by a listener of <see cref="Loading"/>.
    /// </summary>
    [Category(CategoryLive)]
    public virtual bool LoadingWasCancelled { get; protected set; }

    /// <summary>
    /// Gets a value indicating whether the text has been fully or partially parsed and is ready for measuring, arranging or rendering.
    /// </summary>
    [Category(CategoryLive)]
    public bool IsReady { get; protected set; }

    /// <summary>
    /// True while deferred parsing continues on a background thread.
    /// </summary>
    [Category(CategoryLive)]
    public bool IsLoading => _container.LoadingLines != null;

    /// <summary>
    /// Gets the 0-based index of the first visible line in the current viewport.
    /// </summary>
    [Category(CategoryLive)]
    public int CurrentLineNumber => _currentLineNumber;

    /// <summary>
    /// Gets the 0-based line index of the caret.
    /// </summary>
    [Category(CategoryLive)]
    public int CaretLine => _caret.Line;

    /// <summary>
    /// Gets the 0-based column index of the caret within <see cref="CaretLine"/>.
    /// </summary>
    [Category(CategoryLive)]
    public int CaretColumn => _caret.Column;

    /// <summary>
    /// Gets a value indicating whether an undo operation can be performed.
    /// </summary>
    [Category(CategoryLive)]
    public bool CanUndo => !HasFallback && _undoDeltas.Count > 0;

    /// <summary>
    /// Gets a value indicating whether a redo operation can be performed.
    /// </summary>
    [Category(CategoryLive)]
    public bool CanRedo => !HasFallback && _redoDeltas.Count > 0;

    /// <summary>
    /// Returns the estimated single-character width and line height used during parsing and rough layout.
    /// </summary>
    [Category(CategoryLive)]
    public D2D_SIZE_F RenderMetrics => _container.ParsedMetrics;

    /// <summary>
    /// Returns the wrapping mode used while parsing the source text into lines.
    /// </summary>
    [Category(CategoryLive)]
    public DWRITE_WORD_WRAPPING RenderWrapping => _container.ParsedWrapping;

    /// <summary>
    /// Gets the <see cref="Line"/> at <see cref="CurrentLineNumber"/> when available; otherwise null.
    /// </summary>
    [Category(CategoryLive)]
    public Line? CurrentLine
    {
        get
        {
            if (HasFallback || _currentLineNumber < 0 || _currentLineNumber >= _container.LineCount)
                return null;

            return _container.GetLine(_currentLineNumber);
        }
    }

    /// <inheritdoc/>
    [Category(CategoryLayout)]
    public override string Text
    {
        get => HasFallback ? base.Text : _container.BuildText();
        set => SetFastTextBoxText(value);
    }

    /// <summary>
    /// Line count threshold below which the visual falls back to base <see cref="TextBox"/> rendering.
    /// </summary>
    [Category(CategoryBehavior)]
    public virtual int FallbackLineCountThreshold { get; set; } = 5000;

    /// <summary>
    /// Line count threshold at which parsing is continued on a background thread.
    /// </summary>
    [Category(CategoryBehavior)]
    public virtual int DeferredParsingLineCountThreshold { get; set; } = 10000;

    /// <summary>
    /// Gets the parsed <see cref="Line"/> at <paramref name="index"/>.
    /// </summary>
    /// <param name="index">Zero-based line index.</param>
    /// <returns>The line descriptor.</returns>
    public virtual Line GetLine(int index)
    {
        if (HasFallback || index < 0 || index >= _container.LineCount)
            throw new ArgumentOutOfRangeException(nameof(index));

        return _container.GetLine(index);
    }

    /// <summary>
    /// Gets the text of the line at <paramref name="index"/> without its trailing line break.
    /// </summary>
    /// <param name="index">Zero-based line index.</param>
    /// <returns>The line text.</returns>
    public virtual string GetLineText(int index)
    {
        if (HasFallback || index < 0 || index >= _container.LineCount)
            throw new ArgumentOutOfRangeException(nameof(index));

        return _container.GetLineText(index);
    }

    /// <summary>
    /// Raises <see cref="Loading"/>.
    /// </summary>
    protected virtual void OnLoading(object sender, LoadEventArgs e) => Loading?.Invoke(sender, e);

    /// <summary>
    /// Raises <see cref="Loaded"/>.
    /// </summary>
    protected virtual void OnLoaded(object sender, LoadEventArgs e) => Loaded?.Invoke(sender, e);

    /// <summary>
    /// Raises <see cref="SelectionChanged"/>.
    /// </summary>
    protected virtual void OnSelectionChanged() => SelectionChanged?.Invoke(this, EventArgs.Empty);

    private void OnLoaded(TextContainer container, LoadEventArgs e)
    {
        var win = Window;
        if (win != null && !win.IsRunningAsMainThread)
        {
            win.RunTaskOnMainThread(() => OnLoadedOnMainThread(container, e));
            return;
        }

        OnLoadedOnMainThread(container, e);
    }

    private void OnLoadedOnMainThread(TextContainer container, LoadEventArgs e)
    {
        if (!ReferenceEquals(_container, container))
            return;

        if (HasFallback)
        {
            SyncBaseTextFromContainer();
        }

        IsReady = true;
        OnLoaded(this, e);
        Invalidate(VisualPropertyInvalidateModes.Measure);
    }

    private void SyncBaseTextFromContainer()
    {
        var text = _container.BuildText();
        if (base.Text == text)
            return;

        _syncingBaseText = true;
        try
        {
            base.Text = text;
        }
        finally
        {
            _syncingBaseText = false;
        }
    }

    /// <inheritdoc/>
    protected override void DoOnTextChanged(object sender, ValueEventArgs<string> e)
    {
        if (_syncingBaseText)
            return;

        base.DoOnTextChanged(sender, e);
    }

    /// <inheritdoc/>
    protected override bool SetPropertyValue(BaseObjectProperty property, object? value, BaseObjectSetOptions? options = null)
    {
        var ret = base.SetPropertyValue(property, value, options);
        if (!ret)
            return false;

        if (property == IsEditableProperty && !HasFallback)
        {
            if (IsEditable && WordWrapping != DWRITE_WORD_WRAPPING.DWRITE_WORD_WRAPPING_NO_WRAP)
            {
                _container.InvalidateParsed();
                InvalidateFastLayout();
                Invalidate(VisualPropertyInvalidateModes.Measure);
            }
            else if (IsEditable && IsFocused)
            {
                ShowCaret();
                DoSetCaretLocation();
            }
        }
        else if (property == FontSizeProperty || property == FontFamilyNameProperty || property == FontCollectionProperty ||
            property == FontWeightProperty || property == FontStyleProperty || property == FontStretchProperty ||
            property == FontFallbackProperty || property == LineSpacingProperty || property == WordWrappingProperty)
        {
            if (!HasFallback)
            {
                _container.InvalidateParsed();
                InvalidateFastLayout();
            }
        }

        return true;
    }

    /// <inheritdoc/>
    protected override void OnDetachingFromParent(object? sender, EventArgs e)
    {
        DetachTrackedViewer();
        base.OnDetachingFromParent(sender, e);
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            DetachTrackedViewer();
            _container.Cancel();
            Interlocked.Exchange(ref _layout, null)?.Dispose();
        }
    }

    private void TrackViewer(Viewer? viewer)
    {
        if (ReferenceEquals(_trackedViewer, viewer))
            return;

        DetachTrackedViewer();
        _trackedViewer = viewer;
        if (viewer != null)
        {
            viewer.Arranged += OnTrackedViewerArranged;
        }
    }

    private void DetachTrackedViewer()
    {
        var viewer = Interlocked.Exchange(ref _trackedViewer, null);
        if (viewer != null)
        {
            viewer.Arranged -= OnTrackedViewerArranged;
        }
    }

    private void OnTrackedViewerArranged(object? sender, EventArgs e)
    {
        if (HasFallback || _trackedViewer == null || Width.IsSet())
            return;

        var viewerWidth = _trackedViewer.ArrangedRect.Width;
        if (!viewerWidth.IsSet() || viewerWidth <= 0)
            return;

        var floored = (float)Math.Floor(viewerWidth);
        if (Math.Abs(floored - _lastAppliedViewerWidth) > 1f)
        {
            _lastAppliedViewerWidth = floored;
            var win = Window;
            if (win != null)
            {
                win.RunTaskOnMainThread(() =>
                {
                    if (Window != null && !HasFallback)
                    {
                        Invalidate(VisualPropertyInvalidateModes.Measure);
                    }
                }, startNew: true);
            }
            else
            {
                Invalidate(VisualPropertyInvalidateModes.Measure);
            }
        }
    }

    /// <summary>
    /// Validates threshold properties for correctness.
    /// </summary>
    protected virtual void ValidateProperties()
    {
        if (FallbackLineCountThreshold < 0)
            throw new ArgumentOutOfRangeException(nameof(FallbackLineCountThreshold));

        if (DeferredParsingLineCountThreshold <= 0 || DeferredParsingLineCountThreshold <= FallbackLineCountThreshold)
            throw new ArgumentOutOfRangeException(nameof(DeferredParsingLineCountThreshold));
    }

    /// <inheritdoc/>
    protected override D2D_SIZE_F ClampCompositionSurfaceSize(D2D_SIZE_F size, out bool maxed)
    {
        if (HasFallback)
            return base.ClampCompositionSurfaceSize(size, out maxed);

        size = base.ClampCompositionSurfaceSize(size, out maxed);
        var clip = ParentsAbsoluteClipRect;
        if (clip.HasValue)
        {
            var clipHeight = clip.Value.Height;
            if (clipHeight > 0 && size.height > clipHeight)
            {
                size.height = clipHeight;
                maxed = true;
            }
        }

        return size;
    }

    /// <inheritdoc/>
    protected override D2D_SIZE_F MeasureCore(D2D_SIZE_F constraint)
    {
        ValidateProperties();
        var size = MeasureWithPadding(constraint, c => _container.EnsureLinesParsed(c));
        if (HasFallback)
        {
            SyncBaseTextFromContainer();
            return base.MeasureCore(constraint);
        }

        var sv = GetViewerParent();
        TrackViewer(sv?.Viewer);
        if (sv != null && !Width.IsSet())
        {
            var viewerWidth = sv.Viewer.ArrangedRect.Width;
            if (!viewerWidth.IsSet() || viewerWidth <= 0)
            {
                viewerWidth = _lastAppliedViewerWidth;
            }

            if (viewerWidth > 0)
            {
                var floored = (float)Math.Floor(viewerWidth);
                _lastAppliedViewerWidth = floored;
                if (floored > size.width)
                {
                    size.width = floored;
                }
            }
        }

        Invalidate(VisualPropertyInvalidateModes.Render);
        return size;
    }

    /// <inheritdoc/>
    protected override void ArrangeCore(D2D_RECT_F finalRect)
    {
        if (!HasFallback)
        {
            var lineHeight = _container.ParsedMetrics.height;
            if (lineHeight > 0)
            {
                var scrollTop = Math.Max(0, -finalRect.top);
                var maxLine = Math.Max(0, _container.LineCount - 1);
                var line = (int)Math.Floor(scrollTop / lineHeight);
                if (line > maxLine)
                {
                    line = maxLine;
                }

                var subLine = Math.Max(0f, scrollTop - line * lineHeight);
                if (line != _currentLineNumber)
                {
                    _currentLineNumber = line;
                    _verticalSubLineOffset = subLine;
                    InvalidateFastLayout();
                }
                else if (Math.Abs(subLine - _verticalSubLineOffset) > 0.01f)
                {
                    _verticalSubLineOffset = subLine;
                    MarkSurfaceDirty();
                }
            }
        }

        base.ArrangeCore(finalRect);
    }

    private void InvalidateFastLayout()
    {
        Interlocked.Exchange(ref _layout, null)?.Dispose();
        _layoutRevision = -1;
        ResetLayoutCache();
        MarkSurfaceDirty();
    }

    /// <inheritdoc/>
    protected override IComObject<IDWriteTextLayout>? CheckLayout(bool throwIfNull)
    {
        if (HasFallback)
            return base.CheckLayout(throwIfNull);

        var layout = _layout;
        if ((layout == null || layout.IsDisposed) && throwIfNull)
            throw new WiceException("0023: Operation on '" + Name + "' of type '" + GetType().FullName + "' is invalid as it was not measured.");

        return layout;
    }

    /// <inheritdoc/>
    protected override IComObject<IDWriteTextLayout>? GetLayout(float maxWidth, float maxHeight)
    {
        if (HasFallback)
            return base.GetLayout(maxWidth, maxHeight);

        var clipHeight = ParentsAbsoluteClipRect?.Height;
        if (clipHeight.HasValue && clipHeight.Value > 0)
        {
            maxHeight = Math.Min(maxHeight, clipHeight.Value);
        }

        var effectiveHeight = maxHeight + _verticalSubLineOffset;
        var revision = _container.Revision;
        if (_layout != null && !_layout.IsDisposed &&
            ReferenceEquals(_layoutContainer, _container) &&
            _layoutLineNumber == _currentLineNumber &&
            _layoutRevision == revision &&
            _layoutMaxWidth == maxWidth &&
            Math.Abs(_layoutMaxHeight - effectiveHeight) < 0.01f)
            return _layout;

        _layout?.Dispose();
        _layout = null;

        var totalLines = _container.LineCount;
        if (totalLines == 0)
        {
            _renderedText = string.Empty;
            _viewportFirstLine = 0;
            _viewportLastLine = -1;
            _viewportLineOffsets = [];
            return null;
        }

        var firstLine = Math.Min(_currentLineNumber, totalLines - 1);
        var maxLastLine = totalLines - 1;
        var lineHeight = _container.ParsedMetrics.height;
        var estimatedSpan = lineHeight > 0 && effectiveHeight > 0 ? Math.Max(0, (int)Math.Ceiling(effectiveHeight / lineHeight)) : 0;
        var lastLine = Math.Min(maxLastLine, firstLine + estimatedSpan);

        var format = GetFormat();
        do
        {
            var text = _container.GetViewportText(firstLine, lastLine, out var lineOffsets);
            if (text == null)
                return null;

            var layout = Application.CurrentResourceManager.CreateTextLayout(format, text, 0, maxWidth, effectiveHeight);
            var metrics = layout.GetMetrics1();
            if (metrics.heightIncludingTrailingWhitespace >= effectiveHeight || lastLine >= maxLastLine)
            {
                // ensure the very last line is never partially clipped when scrolled to the bottom,
                // even if it contains taller glyphs such as colored emoji.
                if (lastLine == maxLastLine && maxHeight > 0)
                {
                    if (GetViewerParent() is ScrollViewer sv && sv.IsVerticalScrollBarVisible && sv.VerticalMaxOffset > 0 && sv.VerticalOffset >= sv.VerticalMaxOffset - 1f)
                    {
                        var overflow = metrics.heightIncludingTrailingWhitespace - maxHeight;
                        if (overflow > _verticalSubLineOffset)
                        {
                            _verticalSubLineOffset = overflow;
                        }
                    }
                }

                _renderedText = text;
                _viewportFirstLine = firstLine;
                _viewportLastLine = lastLine;
                _viewportLineOffsets = lineOffsets;
                _layout = layout;
                _layoutContainer = _container;
                _layoutLineNumber = _currentLineNumber;
                _layoutRevision = revision;
                _layoutMaxWidth = maxWidth;
                _layoutMaxHeight = maxHeight + _verticalSubLineOffset;
                break;
            }

            lastLine++;
            layout.Dispose();
        }
        while (true);
        return _layout;
    }

    private void SetFastTextBoxText(string? text)
    {
        var normalized = text ?? string.Empty;
        if (!HasFallback && _container.HasSourceText(normalized))
            return;

        if (HasFallback && base.Text == normalized)
            return;

        HasFallback = false;
        IsReady = false;
        _currentLineNumber = 0;
        _verticalSubLineOffset = 0;
        _caret = default;
        _anchor = default;
        _preferredX = 0;
        _fastSelecting = false;
        _undoDeltas.Clear();
        _redoDeltas.Clear();
        _viewportFirstLine = 0;
        _viewportLastLine = -1;
        _viewportLineOffsets = [];
        InvalidateFastLayout();

        var old = Interlocked.Exchange(ref _container, new TextContainer(this, normalized));
        old.Cancel();
        Invalidate(VisualPropertyInvalidateModes.Measure);
    }

    /// <inheritdoc/>
    protected override void UpdateCaretFormatting()
    {
        if (HasFallback)
        {
            base.UpdateCaretFormatting();
        }
    }

    /// <inheritdoc/>
    protected override void OnFocusedChanged(object? sender, ValueEventArgs<bool> e)
    {
        if (!e.Value)
        {
            _fastSelecting = false;
            if (Window.IsMouseCaptured(this))
            {
                Window.ReleaseMouseCapture();
            }
        }

        base.OnFocusedChanged(sender, e);
    }

    /// <inheritdoc/>
    protected override D2D_SIZE_F GetRenderSurfaceSize()
    {
        var size = base.GetRenderSurfaceSize();
        if (HasFallback)
            return size;

        var clip = ParentsAbsoluteClipRect;
        if (clip.HasValue)
        {
            var clipHeight = clip.Value.Height;
            if (clipHeight > 0 && size.height > clipHeight)
            {
                size.height = clipHeight;
            }
        }

        return size;
    }

    /// <inheritdoc/>
    protected override D2D_POINT_2F GetRenderOriginOffset()
    {
        if (HasFallback)
            return default;

        return new D2D_POINT_2F(CompositionWidthMaxed ?? 0f, -_verticalSubLineOffset);
    }

    /// <inheritdoc/>
    protected internal override void RenderCore(RenderContext context)
    {
        if (HasFallback)
        {
            base.RenderCore(context);
            return;
        }

        if (!IsReady)
            return;

        base.RenderCore(context);
    }

    /// <inheritdoc/>
    protected override DWRITE_TEXT_RANGE GetRenderSelectionRange()
    {
        if (HasFallback)
            return base.GetRenderSelectionRange();

        if (_caret == _anchor || _viewportLastLine < _viewportFirstLine || _renderedText == null)
            return new DWRITE_TEXT_RANGE(0, 0);

        GetOrderedSelection(out var start, out var end);
        if (end.Line < _viewportFirstLine || start.Line > _viewportLastLine)
            return new DWRITE_TEXT_RANGE(0, 0);

        var startOffset = start.Line < _viewportFirstLine
            ? 0
            : ToViewportOffset(start);

        var endOffset = end.Line > _viewportLastLine
            ? _renderedText.Length
            : ToViewportOffset(end);

        if (endOffset <= startOffset)
            return new DWRITE_TEXT_RANGE(0, 0);

        return new DWRITE_TEXT_RANGE((uint)startOffset, (uint)(endOffset - startOffset));
    }

    /// <inheritdoc/>
    public override DWRITE_TEXT_RANGE GetSelectionRange()
    {
        if (HasFallback)
            return base.GetSelectionRange();

        EnsureParsedForProgrammaticAccess();
        if (_caret == _anchor)
        {
            var pos = (uint)_container.ToAbsoluteOffset(_caret);
            return new DWRITE_TEXT_RANGE(pos, 0);
        }

        GetOrderedSelection(out var start, out var end);
        var startOff = _container.ToAbsoluteOffset(start);
        var endOff = _container.ToAbsoluteOffset(end);
        return new DWRITE_TEXT_RANGE((uint)startOff, (uint)Math.Max(0, endOff - startOff));
    }

    /// <inheritdoc/>
    public override string GetSelectionText()
    {
        if (HasFallback)
            return base.GetSelectionText();

        if (_caret == _anchor)
            return string.Empty;

        EnsureParsedForProgrammaticAccess();
        GetOrderedSelection(out var start, out var end);
        return _container.ExtractRange(start, end);
    }

    /// <inheritdoc/>
    protected override void DoSetCaretLocation()
    {
        if (HasFallback)
        {
            base.DoSetCaretLocation();
            return;
        }

        if (!IsFocused || !IsEditable || !IsEnabled)
            return;

        var caret = Window?.Caret;
        if (caret == null)
            return;

        var layout = CheckLayout(false);
        if (layout == null || _caret.Line < _viewportFirstLine || _caret.Line > _viewportLastLine)
        {
            caret.IsVisible = false;
            return;
        }

        var localOffset = ToViewportOffset(_caret);
        layout.Object.HitTestTextPosition((uint)localOffset, false, out var caretX, out var caretY, out var metrics).ThrowOnError();

        var caretWidth = caret.FinalWidth;
        var caretHeight = metrics.height > 0 ? metrics.height : GetFontSize();
        var padding = Padding;
        var surfaceOrigin = GetSurfaceOrigin();
        var dx = CompositionWidthMaxed ?? 0f;

        var x = surfaceOrigin.x + dx + caretX - caretWidth / 2f;
        var y = surfaceOrigin.y + caretY - _verticalSubLineOffset;
        if (padding.left.IsSet() && padding.left > 0)
        {
            x += padding.left;
        }

        if (padding.top.IsSet() && padding.top > 0)
        {
            y += padding.top;
        }

        var clip = ParentsAbsoluteClipRect;
        if (clip.HasValue)
        {
            var c = clip.Value;
            var caretTop = Math.Max(y, c.top);
            var caretBottom = Math.Min(y + caretHeight, c.bottom);
            var caretLeft = Math.Max(x, c.left);
            var caretRight = Math.Min(x + caretWidth, c.right);
            if (caretBottom <= caretTop || caretRight <= caretLeft)
            {
                caret.IsVisible = false;
                return;
            }

            x = caretLeft;
            y = caretTop;
            caretWidth = caretRight - caretLeft;
            caretHeight = caretBottom - caretTop;
        }

        caret.Width = caretWidth;
        caret.Height = caretHeight;
        caret.Location = new D2D_POINT_2F(x, y);
        caret.IsVisible = true;
        Window?.NativeIfCreated?.SetImmCompositionWindowPosition(new POINT(x, y));
    }

    private D2D_POINT_2F GetSurfaceOrigin()
    {
        var ar = AbsoluteRenderRect;
        if (CompositionWidthMaxed.HasValue && CompositionHeightMaxed.HasValue)
            return new D2D_POINT_2F(ar.left - CompositionWidthMaxed.Value, ar.top - CompositionHeightMaxed.Value);

        return new D2D_POINT_2F(ar.left, ar.top);
    }

    private int ToViewportOffset(TextPosition pos)
    {
        var localLine = pos.Line - _viewportFirstLine;
        if (localLine < 0)
            return 0;

        if (localLine >= _viewportLineOffsets.Length)
            return _renderedText?.Length ?? 0;

        var lineLen = _container.GetLineLength(pos.Line);
        var col = Math.Min(Math.Max(0, pos.Column), lineLen);
        return _viewportLineOffsets[localLine] + col;
    }

    private TextPosition FromViewportOffset(int localOffset)
    {
        if (_viewportLineOffsets.Length == 0)
            return default;

        var lo = 0;
        var hi = _viewportLineOffsets.Length - 1;
        while (lo < hi)
        {
            var mid = (lo + hi + 1) / 2;
            if (_viewportLineOffsets[mid] <= localOffset)
            {
                lo = mid;
            }
            else
            {
                hi = mid - 1;
            }
        }

        var docLine = Math.Min(_viewportFirstLine + lo, Math.Max(0, _container.LineCount - 1));
        var col = Math.Max(0, Math.Min(localOffset - _viewportLineOffsets[lo], _container.GetLineLength(docLine)));
        return new TextPosition(docLine, col);
    }

    private void GetOrderedSelection(out TextPosition start, out TextPosition end)
    {
        if (_anchor.CompareTo(_caret) <= 0)
        {
            start = _anchor;
            end = _caret;
        }
        else
        {
            start = _caret;
            end = _anchor;
        }
    }

    private void SetCaretAndAnchor(TextPosition newCaret, bool extendSelection, bool resetPreferredX = true)
    {
        var clamped = ClampPosition(newCaret);
        var oldCaret = _caret;
        var oldAnchor = _anchor;
        _caret = clamped;
        if (!extendSelection)
        {
            _anchor = clamped;
        }

        if (resetPreferredX)
        {
            _preferredX = GetCaretPixelX(clamped);
        }

        if (_caret != oldCaret || _anchor != oldAnchor)
        {
            MarkSurfaceDirty();
            Invalidate(VisualPropertyInvalidateModes.Render);
            OnSelectionChanged();
        }

        EnsureFastCaretVisible();
        DoSetCaretLocation();
    }

    private TextPosition ClampPosition(TextPosition pos)
    {
        var count = _container.LineCount;
        if (count == 0)
            return default;

        var line = Math.Max(0, Math.Min(pos.Line, count - 1));
        var col = Math.Max(0, Math.Min(pos.Column, _container.GetLineLength(line)));
        return new TextPosition(line, col);
    }

    private float GetCaretPixelX(TextPosition pos)
    {
        var layout = CheckLayout(false);
        if (layout != null && pos.Line >= _viewportFirstLine && pos.Line <= _viewportLastLine)
        {
            var localOffset = ToViewportOffset(pos);
            if (layout.Object.HitTestTextPosition((uint)localOffset, false, out var caretX, out _, out _).IsSuccess)
                return caretX;
        }

        return pos.Column * _container.ParsedMetrics.width;
    }

    private int GetColumnAtPixelX(int docLine, float targetX)
    {
        var lineLen = _container.GetLineLength(docLine);
        if (lineLen == 0 || targetX <= 0)
            return 0;

        var layout = CheckLayout(false);
        if (layout != null && docLine >= _viewportFirstLine && docLine <= _viewportLastLine)
        {
            var lineOffset = _viewportLineOffsets[docLine - _viewportFirstLine];
            if (layout.Object.HitTestTextPosition((uint)lineOffset, false, out _, out var lineY, out _).IsSuccess &&
                layout.Object.HitTestPoint(targetX, lineY, out var isTrailing, out _, out var hit).IsSuccess)
            {
                var localPos = (int)hit.textPosition + (isTrailing ? (int)hit.length : 0);
                var mapped = FromViewportOffset(localPos);
                if (mapped.Line == docLine)
                    return mapped.Column;
            }
        }

        var charWidth = _container.ParsedMetrics.width;
        if (charWidth <= 0)
            return Math.Min(_caret.Column, lineLen);

        return Math.Max(0, Math.Min((int)Math.Round(targetX / charWidth), lineLen));
    }

    private void EnsureFastCaretVisible()
    {
        var sv = GetViewerParent();
        if (sv == null)
            return;

        var lineHeight = _container.ParsedMetrics.height;
        if (lineHeight <= 0)
            return;

        var padding = Padding;
        var topPadding = padding.top.IsSet() && padding.top > 0 ? padding.top : 0f;
        var bottomPadding = padding.bottom.IsSet() && padding.bottom > 0 ? padding.bottom : 0f;
        var leftPadding = padding.left.IsSet() && padding.left > 0 ? padding.left : 0f;
        var rightPadding = padding.right.IsSet() && padding.right > 0 ? padding.right : 0f;

        var viewerRect = sv.Viewer.ArrangedRect;
        if (sv.IsVerticalScrollBarVisible)
        {
            var caretTop = _caret.Line * lineHeight;
            var caretBottom = caretTop + lineHeight;
            var visibleHeight = Math.Max(lineHeight, viewerRect.Height - topPadding - bottomPadding);
            if (caretTop < sv.VerticalOffset)
            {
                sv.VerticalOffset = caretTop;
            }
            else if (caretBottom > sv.VerticalOffset + visibleHeight)
            {
                sv.VerticalOffset = caretBottom - visibleHeight;
            }
        }

        if (sv.IsHorizontalScrollBarVisible)
        {
            var caretX = GetCaretPixelX(_caret);
            var visibleWidth = Math.Max(1f, viewerRect.Width - leftPadding - rightPadding);
            if (caretX < sv.HorizontalOffset)
            {
                sv.HorizontalOffset = caretX;
            }
            else if (caretX > sv.HorizontalOffset + visibleWidth)
            {
                sv.HorizontalOffset = caretX - visibleWidth;
            }
        }
    }

    private bool HitTestMouseToPosition(MouseEventArgs e, out TextPosition position)
    {
        position = default;
        var layout = CheckLayout(false);
        if (layout == null || _viewportLineOffsets.Length == 0)
            return false;

        var surfaceOrigin = GetSurfaceOrigin();
        var dx = CompositionWidthMaxed ?? 0f;
        var padding = Padding;
        var localX = e.X - surfaceOrigin.x - dx - (padding.left.IsSet() ? padding.left : 0f);
        var localY = e.Y - surfaceOrigin.y - (padding.top.IsSet() ? padding.top : 0f) + _verticalSubLineOffset;

        layout.Object.HitTestPoint(localX, localY, out var isTrailingHit, out _, out var hitMetrics).ThrowOnError();
        var localOffset = (int)hitMetrics.textPosition + (isTrailingHit ? (int)hitMetrics.length : 0);
        position = FromViewportOffset(localOffset);
        return true;
    }

    /// <inheritdoc/>
    protected override void OnMouseLeave(object? sender, MouseEventArgs e)
    {
        base.OnMouseLeave(sender, e);
        if (!HasFallback && !Window.IsMouseCaptured(this))
        {
            _fastSelecting = false;
        }
    }

    /// <inheritdoc/>
    protected override void OnMouseButtonDown(object? sender, MouseButtonEventArgs e)
    {
        base.OnMouseButtonDown(sender, e);
        if (HasFallback || !IsEnabled || !IsReady || (!IsEditable && !IsFocusable))
            return;

        if (e.Button == MouseButton.Left)
        {
            _fastSelecting = true;
            Window?.CaptureMouse(this);
            if (HitTestMouseToPosition(e, out var pos))
            {
                var shift = NativeWindow.IsKeyPressed(VIRTUAL_KEY.VK_SHIFT);
                SetCaretAndAnchor(pos, shift);
            }

            e.Handled = true;
        }
    }

    /// <inheritdoc/>
    protected override void OnMouseButtonDoubleClick(object? sender, MouseButtonEventArgs e)
    {
        base.OnMouseButtonDoubleClick(sender, e);
        if (HasFallback || !IsEnabled || !IsReady)
            return;

        if (e.Button == MouseButton.Left && HitTestMouseToPosition(e, out var pos))
        {
            SelectWordAt(pos);
            e.Handled = true;
        }
    }

    /// <inheritdoc/>
    protected override void OnMouseMove(object? sender, MouseEventArgs e)
    {
        base.OnMouseMove(sender, e);
        if (HasFallback || !IsEnabled || !_fastSelecting || !IsReady)
            return;

        var sv = GetViewerParent();
        if (sv != null && sv.IsVerticalScrollBarVisible)
        {
            var clip = ParentsAbsoluteClipRect;
            var lineHeight = Math.Max(1f, _container.ParsedMetrics.height);
            if (clip.HasValue)
            {
                if (e.Y < clip.Value.top)
                {
                    sv.VerticalOffset -= lineHeight;
                }
                else if (e.Y > clip.Value.bottom)
                {
                    sv.VerticalOffset += lineHeight;
                }
            }
        }

        if (HitTestMouseToPosition(e, out var pos))
        {
            SetCaretAndAnchor(pos, extendSelection: true);
        }
    }

    /// <inheritdoc/>
    protected override void OnMouseButtonUp(object? sender, MouseButtonEventArgs e)
    {
        base.OnMouseButtonUp(sender, e);
        if (HasFallback)
            return;

        if (e.Button == MouseButton.Left)
        {
            if (Window.IsMouseCaptured(this))
            {
                Window.ReleaseMouseCapture();
            }

            _fastSelecting = false;
        }
    }

    private void SelectWordAt(TextPosition pos)
    {
        var line = _container.GetLineText(pos.Line);
        if (line.Length == 0)
        {
            SetCaretAndAnchor(pos, extendSelection: false);
            return;
        }

        var idx = Math.Min(pos.Column, line.Length - 1);
        var isWord = IsWordChar(line[idx]);
        var start = idx;
        while (start > 0 && IsWordChar(line[start - 1]) == isWord)
        {
            start--;
        }

        var end = idx + 1;
        while (end < line.Length && IsWordChar(line[end]) == isWord)
        {
            end++;
        }

        _anchor = new TextPosition(pos.Line, start);
        SetCaretAndAnchor(new TextPosition(pos.Line, end), extendSelection: true);
    }

    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_';

    /// <inheritdoc/>
    protected override void OnKeyPress(object? sender, KeyPressEventArgs e)
    {
        base.OnKeyPress(sender, e);
        if (HasFallback)
            return;

        if (e.UTF16Character < ' ')
            return;

        if (!IsEditable || !IsEnabled || !IsFocused || !IsReady)
            return;

        e.Handled = true;
        ReplaceSelection(new string(e.Characters), recordUndo: true);
        PostponeCaret();
    }

    /// <inheritdoc/>
    protected override void OnKeyDown(object? sender, KeyEventArgs e)
    {
        base.OnKeyDown(sender, e);
        if (HasFallback)
            return;

        if (!IsEnabled || !IsFocused || !IsReady)
            return;

        var shift = NativeWindow.IsKeyPressed(VIRTUAL_KEY.VK_SHIFT);
        var control = NativeWindow.IsKeyPressed(VIRTUAL_KEY.VK_CONTROL);

        switch (e.Key)
        {
            case VIRTUAL_KEY.VK_LEFT:
                MoveCaretHorizontal(left: true, byWord: control, extendSelection: shift);
                e.Handled = true;
                break;

            case VIRTUAL_KEY.VK_RIGHT:
                MoveCaretHorizontal(left: false, byWord: control, extendSelection: shift);
                e.Handled = true;
                break;

            case VIRTUAL_KEY.VK_UP:
                MoveCaretVertical(-1, extendSelection: shift);
                e.Handled = true;
                break;

            case VIRTUAL_KEY.VK_DOWN:
                MoveCaretVertical(1, extendSelection: shift);
                e.Handled = true;
                break;

            case VIRTUAL_KEY.VK_PRIOR:
                MoveCaretVertical(-GetPageLineCount(), extendSelection: shift);
                e.Handled = true;
                break;

            case VIRTUAL_KEY.VK_NEXT:
                MoveCaretVertical(GetPageLineCount(), extendSelection: shift);
                e.Handled = true;
                break;

            case VIRTUAL_KEY.VK_HOME:
                SetCaretAndAnchor(control ? default : new TextPosition(_caret.Line, 0), shift);
                e.Handled = true;
                break;

            case VIRTUAL_KEY.VK_END:
                if (control)
                {
                    var lastLine = Math.Max(0, _container.LineCount - 1);
                    SetCaretAndAnchor(new TextPosition(lastLine, _container.GetLineLength(lastLine)), shift);
                }
                else
                {
                    SetCaretAndAnchor(new TextPosition(_caret.Line, _container.GetLineLength(_caret.Line)), shift);
                }

                e.Handled = true;
                break;

            case VIRTUAL_KEY.VK_A:
                if (control)
                {
                    SelectAllFast();
                    e.Handled = true;
                }
                break;

            case VIRTUAL_KEY.VK_C:
                if (control)
                {
                    CopyToClipboard();
                    e.Handled = true;
                }
                break;

            case VIRTUAL_KEY.VK_X:
                if (control)
                {
                    CopyToClipboard();
                    if (IsEditable && _caret != _anchor)
                    {
                        ReplaceSelection(string.Empty, recordUndo: true);
                    }

                    e.Handled = true;
                }
                break;

            case VIRTUAL_KEY.VK_V:
                if (control && IsEditable)
                {
                    PasteFromClipboard();
                    e.Handled = true;
                }
                break;

            case VIRTUAL_KEY.VK_INSERT:
                if (control)
                {
                    CopyToClipboard();
                    e.Handled = true;
                }
                else if (shift && IsEditable)
                {
                    PasteFromClipboard();
                    e.Handled = true;
                }
                break;

            case VIRTUAL_KEY.VK_Z:
                if (control && IsEditable)
                {
                    if (shift)
                    {
                        Redo();
                    }
                    else
                    {
                        Undo();
                    }

                    e.Handled = true;
                }
                break;

            case VIRTUAL_KEY.VK_Y:
                if (control && IsEditable)
                {
                    Redo();
                    e.Handled = true;
                }
                break;

            case VIRTUAL_KEY.VK_TAB:
                if (IsEditable && AcceptsTab && !control)
                {
                    ReplaceSelection("\t", recordUndo: true);
                    e.Handled = true;
                }
                break;

            case VIRTUAL_KEY.VK_RETURN:
                if (IsEditable)
                {
                    if (!AcceptsReturn)
                    {
                        if (TextChangedTrigger == EventTrigger.LostFocusOrReturnPressed)
                        {
                            CommitChanges();
                        }
                        break;
                    }

                    ReplaceSelection(_container.NewLine, recordUndo: true);
                    e.Handled = true;
                }
                break;

            case VIRTUAL_KEY.VK_BACK:
                if (IsEditable)
                {
                    HandleBackspace();
                    e.Handled = true;
                }
                break;

            case VIRTUAL_KEY.VK_DELETE:
                if (shift && IsEditable)
                {
                    CopyToClipboard();
                    if (_caret != _anchor)
                    {
                        ReplaceSelection(string.Empty, recordUndo: true);
                    }

                    e.Handled = true;
                }
                else if (IsEditable)
                {
                    HandleDelete();
                    e.Handled = true;
                }
                break;
        }

        if (e.Handled)
        {
            PostponeCaret();
        }
    }

    private int GetPageLineCount()
    {
        var lineHeight = _container.ParsedMetrics.height;
        if (lineHeight <= 0)
            return 20;

        var sv = GetViewerParent();
        var height = sv != null ? sv.Viewer.ArrangedRect.Height : RelativeRenderRect.Height;
        return Math.Max(1, (int)Math.Floor(height / lineHeight));
    }

    private void MoveCaretHorizontal(bool left, bool byWord, bool extendSelection)
    {
        if (!extendSelection && _caret != _anchor && !byWord)
        {
            GetOrderedSelection(out var start, out var end);
            SetCaretAndAnchor(left ? start : end, extendSelection: false);
            return;
        }

        var line = _caret.Line;
        var col = _caret.Column;
        if (left)
        {
            if (col == 0)
            {
                if (line > 0)
                {
                    line--;
                    col = _container.GetLineLength(line);
                }
            }
            else if (byWord)
            {
                var text = _container.GetLineText(line);
                while (col > 0 && char.IsWhiteSpace(text[col - 1]))
                {
                    col--;
                }

                if (col > 0)
                {
                    var word = IsWordChar(text[col - 1]);
                    while (col > 0 && !char.IsWhiteSpace(text[col - 1]) && IsWordChar(text[col - 1]) == word)
                    {
                        col--;
                    }
                }
            }
            else
            {
                col--;
                var text = _container.GetLineText(line);
                if (col > 0 && char.IsLowSurrogate(text[col]) && char.IsHighSurrogate(text[col - 1]))
                {
                    col--;
                }
            }
        }
        else
        {
            var lineText = _container.GetLineText(line);
            if (col >= lineText.Length)
            {
                if (line + 1 < _container.LineCount)
                {
                    line++;
                    col = 0;
                }
            }
            else if (byWord)
            {
                var word = IsWordChar(lineText[col]);
                while (col < lineText.Length && !char.IsWhiteSpace(lineText[col]) && IsWordChar(lineText[col]) == word)
                {
                    col++;
                }

                while (col < lineText.Length && char.IsWhiteSpace(lineText[col]))
                {
                    col++;
                }
            }
            else
            {
                if (col + 1 < lineText.Length && char.IsHighSurrogate(lineText[col]) && char.IsLowSurrogate(lineText[col + 1]))
                {
                    col += 2;
                }
                else
                {
                    col++;
                }
            }
        }

        SetCaretAndAnchor(new TextPosition(line, col), extendSelection);
    }

    private void MoveCaretVertical(int lineDelta, bool extendSelection)
    {
        if (_container.LineCount == 0)
            return;

        var targetLine = Math.Max(0, Math.Min(_caret.Line + lineDelta, _container.LineCount - 1));
        var targetCol = GetColumnAtPixelX(targetLine, _preferredX);
        SetCaretAndAnchor(new TextPosition(targetLine, targetCol), extendSelection, resetPreferredX: false);
    }

    private void SelectAllFast()
    {
        if (_container.LineCount == 0)
            return;

        var lastLine = _container.LineCount - 1;
        _anchor = default;
        SetCaretAndAnchor(new TextPosition(lastLine, _container.GetLineLength(lastLine)), extendSelection: true);
    }

    private void HandleBackspace()
    {
        if (_caret != _anchor)
        {
            ReplaceSelection(string.Empty, recordUndo: true);
            return;
        }

        if (_caret.Column == 0)
        {
            if (_caret.Line == 0)
                return;

            var prevLine = _caret.Line - 1;
            var start = new TextPosition(prevLine, _container.GetLineLength(prevLine));
            ApplyEdit(start, _caret, string.Empty, recordUndo: true);
            return;
        }

        var text = _container.GetLineText(_caret.Line);
        var deleteCount = 1;
        if (_caret.Column >= 2 && char.IsLowSurrogate(text[_caret.Column - 1]) && char.IsHighSurrogate(text[_caret.Column - 2]))
        {
            deleteCount = 2;
        }

        ApplyEdit(new TextPosition(_caret.Line, _caret.Column - deleteCount), _caret, string.Empty, recordUndo: true);
    }

    private void HandleDelete()
    {
        if (_caret != _anchor)
        {
            ReplaceSelection(string.Empty, recordUndo: true);
            return;
        }

        var lineLen = _container.GetLineLength(_caret.Line);
        if (_caret.Column >= lineLen)
        {
            if (_caret.Line + 1 >= _container.LineCount)
                return;

            ApplyEdit(_caret, new TextPosition(_caret.Line + 1, 0), string.Empty, recordUndo: true);
            return;
        }

        var text = _container.GetLineText(_caret.Line);
        var deleteCount = 1;
        if (_caret.Column + 1 < lineLen && char.IsHighSurrogate(text[_caret.Column]) && char.IsLowSurrogate(text[_caret.Column + 1]))
        {
            deleteCount = 2;
        }

        ApplyEdit(_caret, new TextPosition(_caret.Line, _caret.Column + deleteCount), string.Empty, recordUndo: true);
    }

    private void ReplaceSelection(string text, bool recordUndo)
    {
        GetOrderedSelection(out var start, out var end);
        ApplyEdit(start, end, text, recordUndo);
    }

    private void ApplyEdit(TextPosition start, TextPosition end, string insertText, bool recordUndo)
    {
        EnsureParsedForProgrammaticAccess();
        var caretBefore = _caret;
        var anchorBefore = _anchor;
        var removed = start == end ? string.Empty : _container.ExtractRange(start, end);
        var sizeChanged = _container.ReplaceRange(start, end, insertText, out var newEnd);

        _caret = newEnd;
        _anchor = newEnd;
        _preferredX = GetCaretPixelX(newEnd);

        if (recordUndo)
        {
            PushUndoDelta(new EditDelta(start, end, newEnd, removed, insertText, caretBefore, anchorBefore, _caret, _anchor));
        }

        InvalidateFastLayout();
        if (sizeChanged)
        {
            Invalidate(VisualPropertyInvalidateModes.Measure);
        }
        else
        {
            Invalidate(VisualPropertyInvalidateModes.Render);
        }

        EnsureFastCaretVisible();
        DoSetCaretLocation();
        OnSelectionChanged();
        NotifyTextModified();
    }

    private void PushUndoDelta(EditDelta delta)
    {
        if (_undoDeltas.Count >= _defaultUndoCapacity)
        {
            _undoDeltas.RemoveAt(0);
        }

        _undoDeltas.Add(delta);
        _redoDeltas.Clear();
    }

    /// <inheritdoc/>
    public override bool Undo()
    {
        if (HasFallback)
            return base.Undo();

        if (_undoDeltas.Count == 0)
            return false;

        var delta = _undoDeltas[_undoDeltas.Count - 1];
        _undoDeltas.RemoveAt(_undoDeltas.Count - 1);
        _redoDeltas.Push(delta);

        var sizeChanged = _container.ReplaceRange(delta.Start, delta.EndAfter, delta.RemovedText, out _);
        _caret = ClampPosition(delta.CaretBefore);
        _anchor = ClampPosition(delta.AnchorBefore);
        _preferredX = GetCaretPixelX(_caret);

        InvalidateFastLayout();
        Invalidate(sizeChanged ? VisualPropertyInvalidateModes.Measure : VisualPropertyInvalidateModes.Render);
        EnsureFastCaretVisible();
        DoSetCaretLocation();
        OnSelectionChanged();
        NotifyTextModified();
        return true;
    }

    /// <inheritdoc/>
    public override bool Redo()
    {
        if (HasFallback)
            return base.Redo();

        if (_redoDeltas.Count == 0)
            return false;

        var delta = _redoDeltas.Pop();
        _undoDeltas.Add(delta);

        var sizeChanged = _container.ReplaceRange(delta.Start, delta.EndBefore, delta.InsertedText, out _);
        _caret = ClampPosition(delta.CaretAfter);
        _anchor = ClampPosition(delta.AnchorAfter);
        _preferredX = GetCaretPixelX(_caret);

        InvalidateFastLayout();
        Invalidate(sizeChanged ? VisualPropertyInvalidateModes.Measure : VisualPropertyInvalidateModes.Render);
        EnsureFastCaretVisible();
        DoSetCaretLocation();
        OnSelectionChanged();
        NotifyTextModified();
        return true;
    }

    /// <inheritdoc/>
    public override void PasteFromClipboard()
    {
        if (HasFallback)
        {
            base.PasteFromClipboard();
            return;
        }

        if (!IsEditable)
            return;

        var text = TaskUtilities.RunWithSTAThread(Clipboard.GetText).Result;
        if (string.IsNullOrEmpty(text))
            return;

        if (!AcceptsReturn)
        {
            var pos = text.IndexOfAny(['\r', '\n']);
            if (pos == 0)
                return;

            if (pos > 0)
            {
                text = text.Substring(0, pos);
            }
        }

        ReplaceSelection(text, recordUndo: true);
    }

    /// <inheritdoc/>
    public override void InsertText(string text, int? position = null)
    {
        if (HasFallback)
        {
            base.InsertText(text, position);
            return;
        }

        ExceptionExtensions.ThrowIfNull(text, nameof(text));
        EnsureParsedForProgrammaticAccess();
        if (!position.HasValue)
        {
            ApplyEdit(_caret, _caret, text, recordUndo: true);
            return;
        }

        if (position.Value < 0)
            throw new ArgumentOutOfRangeException(nameof(position));

        var pos = _container.FromAbsoluteOffset(position.Value);
        ApplyEdit(pos, pos, text, recordUndo: true);
    }

    /// <inheritdoc/>
    public override void RemoveText(int position, int? lengthToRemove = null)
    {
        if (HasFallback)
        {
            base.RemoveText(position, lengthToRemove);
            return;
        }

        if (position < 0)
            throw new ArgumentOutOfRangeException(nameof(position));

        EnsureParsedForProgrammaticAccess();
        var start = _container.FromAbsoluteOffset(position);
        var end = lengthToRemove.HasValue
            ? _container.FromAbsoluteOffset(position + Math.Max(0, lengthToRemove.Value))
            : new TextPosition(Math.Max(0, _container.LineCount - 1), _container.LineCount > 0 ? _container.GetLineLength(_container.LineCount - 1) : 0);
        if (start == end)
            return;

        ApplyEdit(start, end, string.Empty, recordUndo: true);
    }

    /// <inheritdoc/>
    public override void Select(TextBoxSetSelection mode, int? advance = 0, bool extend = false)
    {
        if (HasFallback)
        {
            base.Select(mode, advance, extend);
            return;
        }

        EnsureParsedForProgrammaticAccess();
        switch (mode)
        {
            case TextBoxSetSelection.All:
                SelectAllFast();
                break;

            case TextBoxSetSelection.First:
                SetCaretAndAnchor(default, extend);
                break;

            case TextBoxSetSelection.Last:
                var lastLine = Math.Max(0, _container.LineCount - 1);
                SetCaretAndAnchor(new TextPosition(lastLine, _container.GetLineLength(lastLine)), extend);
                break;

            case TextBoxSetSelection.Home:
                SetCaretAndAnchor(new TextPosition(_caret.Line, 0), extend);
                break;

            case TextBoxSetSelection.End:
                SetCaretAndAnchor(new TextPosition(_caret.Line, _container.GetLineLength(_caret.Line)), extend);
                break;

            case TextBoxSetSelection.Left:
            case TextBoxSetSelection.LeftChar:
                MoveCaretHorizontal(left: true, byWord: false, extendSelection: extend);
                break;

            case TextBoxSetSelection.Right:
            case TextBoxSetSelection.RightChar:
                MoveCaretHorizontal(left: false, byWord: false, extendSelection: extend);
                break;

            case TextBoxSetSelection.LeftWord:
                MoveCaretHorizontal(left: true, byWord: true, extendSelection: extend);
                break;

            case TextBoxSetSelection.RightWord:
                MoveCaretHorizontal(left: false, byWord: true, extendSelection: extend);
                break;

            case TextBoxSetSelection.Up:
                MoveCaretVertical(-Math.Max(1, advance ?? 1), extend);
                break;

            case TextBoxSetSelection.Down:
                MoveCaretVertical(Math.Max(1, advance ?? 1), extend);
                break;

            case TextBoxSetSelection.PageUp:
                MoveCaretVertical(-GetPageLineCount(), extend);
                break;

            case TextBoxSetSelection.PageDown:
                MoveCaretVertical(GetPageLineCount(), extend);
                break;

            case TextBoxSetSelection.AbsoluteLeading:
            case TextBoxSetSelection.AbsoluteTrailing:
                SetCaretAndAnchor(_container.FromAbsoluteOffset(Math.Max(0, advance ?? 0)), extend);
                break;
        }
    }

    /// <summary>
    /// Sets the caret to the specified 0-based <paramref name="line"/> and <paramref name="column"/>,
    /// optionally extending the selection.
    /// </summary>
    public void SetCaretPosition(int line, int column, bool extendSelection = false)
    {
        EnsureParsedForProgrammaticAccess();
        SetCaretAndAnchor(new TextPosition(line, column), extendSelection);
    }

    private void EnsureParsedForProgrammaticAccess()
    {
        if (!_container.HasLines)
        {
            _container.EnsureParsedSynchronous();
            IsReady = true;
        }
    }

    private readonly struct TextPosition(int line, int column) : IEquatable<TextPosition>, IComparable<TextPosition>
    {
        public int Line { get; } = line;
        public int Column { get; } = column;

        public int CompareTo(TextPosition other)
        {
            var cmp = Line.CompareTo(other.Line);
            return cmp != 0 ? cmp : Column.CompareTo(other.Column);
        }

        public bool Equals(TextPosition other) => Line == other.Line && Column == other.Column;
        public override bool Equals(object? obj) => obj is TextPosition other && Equals(other);
        public override int GetHashCode() => (Line * 397) ^ Column;
        public static bool operator ==(TextPosition left, TextPosition right) => left.Equals(right);
        public static bool operator !=(TextPosition left, TextPosition right) => !left.Equals(right);
        public override string ToString() => Line + ":" + Column;
    }

    private sealed class EditDelta(
        TextPosition start,
        TextPosition endBefore,
        TextPosition endAfter,
        string removedText,
        string insertedText,
        TextPosition caretBefore,
        TextPosition anchorBefore,
        TextPosition caretAfter,
        TextPosition anchorAfter)
    {
        public TextPosition Start { get; } = start;
        public TextPosition EndBefore { get; } = endBefore;
        public TextPosition EndAfter { get; } = endAfter;
        public string RemovedText { get; } = removedText;
        public string InsertedText { get; } = insertedText;
        public TextPosition CaretBefore { get; } = caretBefore;
        public TextPosition AnchorBefore { get; } = anchorBefore;
        public TextPosition CaretAfter { get; } = caretAfter;
        public TextPosition AnchorAfter { get; } = anchorAfter;
    }

    private sealed class TextContainer(FastTextBox visual, string? text)
    {
        private const char _notUnicode = '\uFFFF';

        private D2D_SIZE_F _parsedConstraint;
        private D2D_SIZE_F _parsedSize;
        private bool _isParsed;
        private readonly Lock _lock = new();
        private readonly CancellationTokenSource _cts = new();
        private bool _wasParsingDeferred;
        private string _sourceText = text ?? string.Empty;
        private string? _cachedText;
        private List<string>? _lines;
        private int[]? _lineStartOffsets;
        private int _maxCharactersPerLine;
        private int _revision;

        public FastTextBox Visual { get; } = visual;
        public string NewLine { get; private set; } = DetectNewLine(text);
        public Task? LoadingLines { get; private set; }
        public D2D_SIZE_F ParsedMetrics { get; private set; }
        public DWRITE_WORD_WRAPPING ParsedWrapping { get; private set; }
        public int Revision => _revision;
        public bool HasLines => _lines != null;
        public int LineCount => _lines?.Count ?? 0;

        private static string DetectNewLine(string? value)
        {
            if (string.IsNullOrEmpty(value))
                return Environment.NewLine;

            var lf = value.IndexOf('\n');
            if (lf < 0)
                return Environment.NewLine;

            return lf > 0 && value[lf - 1] == '\r' ? "\r\n" : "\n";
        }

        public bool HasSourceText(string value)
        {
            if (_lines == null)
                return _sourceText == value;

            return _cachedText != null && _cachedText == value;
        }

        public void InvalidateParsed() => _isParsed = false;

        public void Cancel()
        {
            try
            {
                _cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        public string BuildText()
        {
            lock (_lock)
            {
                if (_lines == null)
                    return _sourceText;

                _cachedText ??= string.Join(NewLine, _lines);
                return _cachedText;
            }
        }

        public string GetLineText(int index)
        {
            lock (_lock)
            {
                if (_lines == null || index < 0 || index >= _lines.Count)
                    return string.Empty;

                return _lines[index];
            }
        }

        public int GetLineLength(int index)
        {
            lock (_lock)
            {
                if (_lines == null || index < 0 || index >= _lines.Count)
                    return 0;

                return _lines[index].Length;
            }
        }

        public Line GetLine(int index)
        {
            lock (_lock)
            {
                if (_lines == null || index < 0 || index >= _lines.Count)
                    throw new ArgumentOutOfRangeException(nameof(index));

                var offsets = EnsureLineStartOffsetsLocked();
                return new Line(offsets[index], _lines[index].Length);
            }
        }

        public int ToAbsoluteOffset(TextPosition pos)
        {
            lock (_lock)
            {
                if (_lines == null || _lines.Count == 0)
                    return 0;

                var offsets = EnsureLineStartOffsetsLocked();
                var line = Math.Max(0, Math.Min(pos.Line, _lines.Count - 1));
                var col = Math.Max(0, Math.Min(pos.Column, _lines[line].Length));
                return offsets[line] + col;
            }
        }

        public TextPosition FromAbsoluteOffset(int offset)
        {
            lock (_lock)
            {
                if (_lines == null || _lines.Count == 0 || offset <= 0)
                    return default;

                var offsets = EnsureLineStartOffsetsLocked();
                var lo = 0;
                var hi = offsets.Length - 1;
                while (lo < hi)
                {
                    var mid = (lo + hi + 1) / 2;
                    if (offsets[mid] <= offset)
                    {
                        lo = mid;
                    }
                    else
                    {
                        hi = mid - 1;
                    }
                }

                var col = Math.Min(offset - offsets[lo], _lines[lo].Length);
                return new TextPosition(lo, col);
            }
        }

        private int[] EnsureLineStartOffsetsLocked()
        {
            if (_lineStartOffsets != null)
                return _lineStartOffsets;

            var lines = _lines!;
            var offsets = new int[lines.Count];
            var pos = 0;
            var nlLen = NewLine.Length;
            for (var i = 0; i < lines.Count; i++)
            {
                offsets[i] = pos;
                pos += lines[i].Length + nlLen;
            }

            _lineStartOffsets = offsets;
            return offsets;
        }

        public string ExtractRange(TextPosition start, TextPosition end)
        {
            lock (_lock)
            {
                if (_lines == null || _lines.Count == 0)
                    return string.Empty;

                var startLine = Math.Max(0, Math.Min(start.Line, _lines.Count - 1));
                var endLine = Math.Max(0, Math.Min(end.Line, _lines.Count - 1));
                var startCol = Math.Max(0, Math.Min(start.Column, _lines[startLine].Length));
                var endCol = Math.Max(0, Math.Min(end.Column, _lines[endLine].Length));

                if (startLine == endLine)
                    return endCol > startCol ? _lines[startLine].Substring(startCol, endCol - startCol) : string.Empty;

                var sb = new StringBuilder();
                sb.Append(_lines[startLine], startCol, _lines[startLine].Length - startCol);
                for (var i = startLine + 1; i < endLine; i++)
                {
                    sb.Append(NewLine);
                    sb.Append(_lines[i]);
                }

                sb.Append(NewLine);
                sb.Append(_lines[endLine], 0, endCol);
                return sb.ToString();
            }
        }

        public bool ReplaceRange(TextPosition start, TextPosition end, string insertText, out TextPosition newEnd)
        {
            lock (_lock)
            {
                _lines ??= [string.Empty];
                if (_lines.Count == 0)
                {
                    _lines.Add(string.Empty);
                }

                var startLine = Math.Max(0, Math.Min(start.Line, _lines.Count - 1));
                var endLine = Math.Max(0, Math.Min(end.Line, _lines.Count - 1));
                var startCol = Math.Max(0, Math.Min(start.Column, _lines[startLine].Length));
                var endCol = Math.Max(0, Math.Min(end.Column, _lines[endLine].Length));

                var insertedLines = SplitLines(insertText ?? string.Empty);
                var oldLineCount = _lines.Count;
                var oldMaxChars = _maxCharactersPerLine;

                if (startLine == endLine && insertedLines.Count == 1)
                {
                    var line = _lines[startLine];
                    var segment = insertedLines[0];
                    var updated = line.Substring(0, startCol) + segment + line.Substring(endCol);
                    _lines[startLine] = updated;
                    if (updated.Length > _maxCharactersPerLine)
                    {
                        _maxCharactersPerLine = updated.Length;
                    }

                    newEnd = new TextPosition(startLine, startCol + segment.Length);
                }
                else
                {
                    var prefix = _lines[startLine].Substring(0, startCol);
                    var suffix = _lines[endLine].Substring(endCol);
                    var removeCount = endLine - startLine + 1;
                    _lines.RemoveRange(startLine, removeCount);

                    if (insertedLines.Count == 1)
                    {
                        var combined = prefix + insertedLines[0] + suffix;
                        _lines.Insert(startLine, combined);
                        if (combined.Length > _maxCharactersPerLine)
                        {
                            _maxCharactersPerLine = combined.Length;
                        }

                        newEnd = new TextPosition(startLine, prefix.Length + insertedLines[0].Length);
                    }
                    else
                    {
                        var first = prefix + insertedLines[0];
                        var last = insertedLines[insertedLines.Count - 1] + suffix;
                        insertedLines[0] = first;
                        insertedLines[insertedLines.Count - 1] = last;
                        _lines.InsertRange(startLine, insertedLines);
                        for (var i = 0; i < insertedLines.Count; i++)
                        {
                            if (insertedLines[i].Length > _maxCharactersPerLine)
                            {
                                _maxCharactersPerLine = insertedLines[i].Length;
                            }
                        }

                        newEnd = new TextPosition(startLine + insertedLines.Count - 1, last.Length - suffix.Length);
                    }
                }

                _cachedText = null;
                _lineStartOffsets = null;
                _revision++;

                var sizeChanged = _lines.Count != oldLineCount || _maxCharactersPerLine != oldMaxChars;
                if (sizeChanged && ParsedMetrics.height > 0)
                {
                    _parsedSize = new D2D_SIZE_F(_maxCharactersPerLine * ParsedMetrics.width, _lines.Count * ParsedMetrics.height);
                }

                return sizeChanged;
            }
        }

        private static List<string> SplitLines(string text)
        {
            var result = new List<string>();
            var start = 0;
            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                if (c == '\r')
                {
                    result.Add(text.Substring(start, i - start));
                    if (i + 1 < text.Length && text[i + 1] == '\n')
                    {
                        i++;
                    }

                    start = i + 1;
                }
                else if (c == '\n')
                {
                    result.Add(text.Substring(start, i - start));
                    start = i + 1;
                }
            }

            result.Add(text.Substring(start));
            return result;
        }

        public void EnsureParsedSynchronous()
        {
            lock (_lock)
            {
                if (_lines != null)
                    return;

                _lines = SplitLines(_sourceText);
                _maxCharactersPerLine = 0;
                for (var i = 0; i < _lines.Count; i++)
                {
                    if (_lines[i].Length > _maxCharactersPerLine)
                    {
                        _maxCharactersPerLine = _lines[i].Length;
                    }
                }

                _cachedText = _sourceText;
                _lineStartOffsets = null;
                _revision++;
            }
        }

        private D2D_SIZE_F ComputeMetrics()
        {
            const string sample = "The quick brown fox jumps over the lazy dog";
            var format = Visual.GetFormat();
            using var layout = Application.CurrentResourceManager.CreateTextLayout(format, sample);
            var metrics = layout.GetMetrics1();
#if NETFRAMEWORK
            return new D2D_SIZE_F(metrics.width / sample.Length, metrics.height);
#else
            return new D2D_SIZE_F(metrics.Base.width / sample.Length, metrics.Base.height);
#endif
        }

        public D2D_SIZE_F EnsureLinesParsed(D2D_SIZE_F constraint, bool refresh = false)
        {
            if (LoadingLines != null)
                return _parsedSize;

            var wrapping = Visual.IsEditable ? DWRITE_WORD_WRAPPING.DWRITE_WORD_WRAPPING_NO_WRAP : Visual.WordWrapping;
            if (wrapping != DWRITE_WORD_WRAPPING.DWRITE_WORD_WRAPPING_NO_WRAP && constraint.width.IsNotSet())
            {
                wrapping = DWRITE_WORD_WRAPPING.DWRITE_WORD_WRAPPING_NO_WRAP;
            }

            if (_isParsed && _parsedConstraint == constraint && ParsedWrapping == wrapping && !refresh)
                return _parsedSize;

            var metrics = ComputeMetrics();
            ParsedMetrics = metrics;

            // if lines were already edited in place and wrapping is unchanged, recompute size without reparsing.
            if (_lines != null && ParsedWrapping == wrapping && !refresh)
            {
                _parsedConstraint = constraint;
                _isParsed = true;
                Visual.HasFallback = _lines.Count < Visual.FallbackLineCountThreshold;
                if (Visual.HasFallback)
                {
                    _parsedSize = new D2D_SIZE_F();
                }
                else
                {
                    _parsedSize = new D2D_SIZE_F(_maxCharactersPerLine * metrics.width, _lines.Count * metrics.height);
                }

                if (!Visual.IsReady)
                {
                    Visual.OnLoaded(this, new LoadEventArgs { LoadedLines = _lines.Count });
                }

                return _parsedSize;
            }

            Visual.HasFallback = false;
            var text = BuildText();
            var maxCharactersPerLine = 0;
            var lines = new List<string>();
            var position = 0;
            var length = 0;
            var batchSize = 0;
            var lastWordPosition = 0;
            var inSeparator = true;
            var endedWithNewLine = false;
            var e = new LoadEventArgs();
            for (var i = 0; i < text.Length; i++)
            {
                if (!loadCharacter(ref i))
                    break;
            }

            bool loadCharacter(ref int i)
            {
                var c = text[i];
                var n = i + 1 < text.Length ? text[i + 1] : _notUnicode;

                if (c == '\n' || (c == '\r' && n == '\n'))
                {
                    var lineText = text.Substring(position, length);
                    if (length > maxCharactersPerLine)
                    {
                        maxCharactersPerLine = length;
                    }

                    lines.Add(lineText);
                    length = 0;
                    if (c == '\r')
                    {
                        i++;
                    }

                    position = i + 1;
                    endedWithNewLine = position == text.Length;

                    _wasParsingDeferred = LoadingLines == null && lines.Count == Visual.DeferredParsingLineCountThreshold;
                    if (_wasParsingDeferred)
                    {
                        var start = i + 1;
                        e.LoadedLines = lines.Count;
                        Visual.OnLoading(Visual, e);
                        Visual.LoadingWasCancelled = e.Cancel;
                        if (!Visual.LoadingWasCancelled)
                        {
                            var bgLines = new List<string>(lines);
                            var bgPosition = position;
                            var bgLength = length;
                            var bgMaxChars = maxCharactersPerLine;
                            var bgBatchSize = batchSize;
                            var bgLastWordPos = lastWordPosition;
                            var bgInSep = inSeparator;
                            var bgEndedWithNl = endedWithNewLine;
                            var token = _cts.Token;
                            LoadingLines = Task.Run(() =>
                            {
                                try
                                {
                                    for (var i2 = start; i2 < text.Length && !token.IsCancellationRequested; i2++)
                                    {
                                        var c2 = text[i2];
                                        var n2 = i2 + 1 < text.Length ? text[i2 + 1] : _notUnicode;
                                        if (c2 == '\n' || (c2 == '\r' && n2 == '\n'))
                                        {
                                            var line2 = text.Substring(bgPosition, bgLength);
                                            if (bgLength > bgMaxChars)
                                            {
                                                bgMaxChars = bgLength;
                                            }

                                            bgLines.Add(line2);
                                            bgLength = 0;
                                            if (c2 == '\r')
                                            {
                                                i2++;
                                            }

                                            bgPosition = i2 + 1;
                                            bgEndedWithNl = bgPosition == text.Length;

                                            bgBatchSize++;
                                            if (e.NextEventBatchSize == bgBatchSize)
                                            {
                                                bgBatchSize = 0;
                                                e.LoadedLines = bgLines.Count;
                                                Visual.OnLoading(Visual, e);
                                                if (e.Cancel)
                                                {
                                                    Visual.LoadingWasCancelled = true;
                                                    break;
                                                }
                                            }
                                        }
                                        else
                                        {
                                            bgEndedWithNl = false;
                                            bgLength++;
                                            if (wrapping == DWRITE_WORD_WRAPPING.DWRITE_WORD_WRAPPING_NO_WRAP)
                                                continue;

                                            if (wrapping == DWRITE_WORD_WRAPPING.DWRITE_WORD_WRAPPING_CHARACTER)
                                            {
                                                if (metrics.width * bgLength > constraint.width)
                                                {
                                                    var segLen = Math.Max(1, bgLength - 1);
                                                    var line2 = text.Substring(bgPosition, segLen);
                                                    if (segLen > bgMaxChars)
                                                    {
                                                        bgMaxChars = segLen;
                                                    }

                                                    bgLines.Add(line2);
                                                    bgLength = 1;
                                                    bgPosition = i2;
                                                }
                                                continue;
                                            }

                                            var uc2 = char.GetUnicodeCategory(c2);
                                            var isSep2 = uc2 == UnicodeCategory.SpaceSeparator || uc2 == UnicodeCategory.LineSeparator || uc2 == UnicodeCategory.ParagraphSeparator;
                                            if (isSep2)
                                            {
                                                if (metrics.width * bgLength > constraint.width && bgLastWordPos > bgPosition)
                                                {
                                                    var lineLen = bgLastWordPos - bgPosition;
                                                    var line2 = text.Substring(bgPosition, lineLen);
                                                    if (lineLen > bgMaxChars)
                                                    {
                                                        bgMaxChars = lineLen;
                                                    }

                                                    bgLines.Add(line2);
                                                    bgPosition = bgLastWordPos;
                                                    bgLength = i2 - bgLastWordPos + 1;
                                                }

                                                bgInSep = true;
                                            }
                                            else
                                            {
                                                if (bgInSep)
                                                {
                                                    bgLastWordPos = i2;
                                                }

                                                bgInSep = false;
                                            }
                                        }
                                    }

                                    if (!Visual.LoadingWasCancelled && !token.IsCancellationRequested)
                                    {
                                        if (bgLength > 0)
                                        {
                                            var tail = text.Substring(bgPosition, bgLength);
                                            if (bgLength > bgMaxChars)
                                            {
                                                bgMaxChars = bgLength;
                                            }

                                            bgLines.Add(tail);
                                        }
                                        else if (bgEndedWithNl)
                                        {
                                            bgLines.Add(string.Empty);
                                        }

                                        lock (_lock)
                                        {
                                            _lines = bgLines;
                                            _maxCharactersPerLine = bgMaxChars;
                                            _cachedText = text;
                                            _lineStartOffsets = null;
                                            _parsedConstraint = constraint;
                                            ParsedWrapping = wrapping;
                                            _isParsed = true;
                                            _revision++;
                                            _parsedSize = new D2D_SIZE_F(bgMaxChars * metrics.width, bgLines.Count * metrics.height);
                                        }

                                        e.LoadedLines = bgLines.Count;
                                        Visual.OnLoaded(this, e);
                                    }
                                }
                                finally
                                {
                                    LoadingLines = null;
                                }
                            }, token);
                        }
                        return false;
                    }
                }
                else
                {
                    endedWithNewLine = false;
                    length++;

                    if (wrapping == DWRITE_WORD_WRAPPING.DWRITE_WORD_WRAPPING_NO_WRAP)
                        return true;

                    if (wrapping == DWRITE_WORD_WRAPPING.DWRITE_WORD_WRAPPING_CHARACTER)
                    {
                        if (metrics.width * length > constraint.width)
                        {
                            var segLen = Math.Max(1, length - 1);
                            var lineText = text.Substring(position, segLen);
                            if (segLen > maxCharactersPerLine)
                            {
                                maxCharactersPerLine = segLen;
                            }

                            lines.Add(lineText);
                            length = 1;
                            position = i;
                        }
                        return true;
                    }

                    var uc = char.GetUnicodeCategory(c);
                    var isSeparator = uc == UnicodeCategory.SpaceSeparator || uc == UnicodeCategory.LineSeparator || uc == UnicodeCategory.ParagraphSeparator;
                    if (isSeparator)
                    {
                        if (metrics.width * length > constraint.width && lastWordPosition > position)
                        {
                            var segLen = lastWordPosition - position;
                            var lineText = text.Substring(position, segLen);
                            if (segLen > maxCharactersPerLine)
                            {
                                maxCharactersPerLine = segLen;
                            }

                            lines.Add(lineText);
                            position = lastWordPosition;
                            length = i - lastWordPosition + 1;
                        }

                        inSeparator = true;
                    }
                    else
                    {
                        if (inSeparator)
                        {
                            lastWordPosition = i;
                        }

                        inSeparator = false;
                    }
                }
                return true;
            }

            if (LoadingLines == null)
            {
                if (length > 0)
                {
                    var tail = text.Substring(position, length);
                    if (length > maxCharactersPerLine)
                    {
                        maxCharactersPerLine = length;
                    }

                    lines.Add(tail);
                }
                else if (endedWithNewLine || lines.Count == 0)
                {
                    lines.Add(string.Empty);
                }
            }

            lock (_lock)
            {
                _lines = lines;
                _maxCharactersPerLine = maxCharactersPerLine;
                _cachedText = text;
                _lineStartOffsets = null;
                _parsedConstraint = constraint;
                ParsedWrapping = wrapping;
                _isParsed = true;
                _revision++;
            }

            // fallback cannot happen while deferred loading continues on a background thread.
            Visual.HasFallback = LoadingLines == null && lines.Count < Visual.FallbackLineCountThreshold;
            if (Visual.HasFallback)
            {
                _parsedSize = new D2D_SIZE_F();
            }
            else
            {
                _parsedSize = new D2D_SIZE_F(maxCharactersPerLine * metrics.width, lines.Count * metrics.height);
            }

            if (!_wasParsingDeferred || Visual.LoadingWasCancelled)
            {
                e.LoadedLines = lines.Count;
                Visual.OnLoaded(this, e);
            }

            return _parsedSize;
        }

        public string? GetViewportText(int firstLineIndex, int lastLineIndex, out int[] lineOffsets)
        {
            lock (_lock)
            {
                if (_lines == null || firstLineIndex < 0 || firstLineIndex >= _lines.Count)
                {
                    lineOffsets = [];
                    return null;
                }

                if (lastLineIndex >= _lines.Count)
                {
                    lastLineIndex = _lines.Count - 1;
                }

                var count = lastLineIndex - firstLineIndex + 1;
                lineOffsets = new int[count];
                var sb = new StringBuilder(count * 64);
                for (var i = 0; i < count; i++)
                {
                    if (i > 0)
                    {
                        sb.Append('\n');
                    }

                    lineOffsets[i] = sb.Length;
                    sb.Append(_lines[firstLineIndex + i]);
                }

                return sb.ToString();
            }
        }

        public override string ToString() => BuildText();
    }

    /// <summary>
    /// Represents a line in the parsed source text (offset and length).
    /// </summary>
    /// <param name="position">Zero-based absolute character index where the line starts.</param>
    /// <param name="length">Number of characters in the line (excluding newline).</param>
    public readonly struct Line(int position, int length)
    {
        /// <summary>
        /// Gets the absolute character index where the line starts.
        /// </summary>
        public int Position { get; } = position;

        /// <summary>
        /// Gets the character length of the line (excluding newline).
        /// </summary>
        public int Length { get; } = length;

        /// <inheritdoc/>
        public override string ToString() => Position + " (" + Length + ")";
    }
}
