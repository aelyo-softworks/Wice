namespace Wice;

/// <summary>
/// Read-only text box optimized for large content.
/// </summary>
public partial class FastTextBox : TextBox
{
    private TextContainer _container;
    private IComObject<IDWriteTextLayout>? _layout;
    private int _currentLineNumber;
    private string? _renderedText;

    /// <summary>
    /// Raised as lines are being parsed/loaded. Can be raised from a background thread.
    /// </summary>
    public event EventHandler<LoadEventArgs>? Loading;

    /// <summary>
    /// Raised when parsing/loading completes (synchronously or asynchronously). Can be raised from a background thread.
    /// </summary>
    public event EventHandler<LoadEventArgs>? Loaded;

    /// <summary>
    /// Creates a new <see cref="FastTextBox"/>. Editing and focus are disabled.
    /// </summary>
    public FastTextBox()
        : base()
    {
        _container = new TextContainer(this, null);
        base.IsEnabled = true;
        base.IsEditable = false;
    }

    /// <inheritdoc/>
    protected override bool TransformMaxed => HasFallback;

    /// <inheritdoc/>
    protected override string RenderedText => _renderedText ?? string.Empty;

    /// <summary>
    /// True when the visual uses base <see cref="TextBox"/> logic (fallback mode). False when using the fast viewported renderer.
    /// </summary>
    protected virtual bool HasFallback { get; set; } // true if we're using TextBox code

    /// <summary>
    /// Gets the number of parsed lines (0 when in fallback or not yet parsed).
    /// </summary>
    [Category(CategoryLive)]
    public int LineCount => _container.Lines?.Length ?? 0;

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
    /// Gets the 0-based index of the first fully visible line in the current viewport.
    /// </summary>
    [Category(CategoryLive)]
    public int CurrentLineNumber => _currentLineNumber;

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
            var lines = _container.Lines;
            if (lines == null)
                return null;

            if (_currentLineNumber < 0 || _currentLineNumber + 1 > lines.Length)
                return null;

            return lines[_currentLineNumber];
        }
    }

    /// <inheritdoc/>
    [Category(CategoryLayout)]
    public override string Text { get => _container.Text; set => SetFastTextBoxText(value); }

    /// <inheritdoc/>
    [Category(CategoryBehavior)]
    public override bool IsEditable
    {
        get => base.IsEditable;
        set
        {
            if (value)
                throw new NotSupportedException();

            base.IsEditable = value;
        }
    }

    /// <inheritdoc/>
    [Category(CategoryBehavior)]
    public override bool IsEnabled
    {
        get => base.IsEnabled;
        set
        {
            if (value)
                throw new NotSupportedException();

            base.IsEnabled = value;
        }
    }

    /// <summary>
    /// Line count threshold below which the visual falls back to base <see cref="TextBox"/> rendering.
    /// </summary>
    [Category(CategoryBehavior)]
    public virtual int FallbackLineCountThreshold { get; set; } = 5000; // for less than 5000 lines, we fallback to base TextBox

    /// <summary>
    /// Line count threshold at which parsing is continued on a background thread.
    /// </summary>
    [Category(CategoryBehavior)]
    public virtual int DeferredParsingLineCountThreshold { get; set; } = 10000; // for more than 10000 lines, we continue parsing the text in a background thread

    /// <summary>
    /// Gets the parsed <see cref="Line"/> at <paramref name="index"/>.
    /// </summary>
    /// <param name="index">Zero-based line index.</param>
    /// <returns>The line descriptor.</returns>
    public virtual Line GetLine(int index)
    {
        if (_container.Lines == null || index < 0 || index >= _container.Lines.Length)
            throw new ArgumentOutOfRangeException(nameof(index));

        return _container.Lines[index];
    }

    /// <summary>
    /// Raises <see cref="Loading"/>.
    /// </summary>
    protected virtual void OnLoading(object sender, LoadEventArgs e) => Loading?.Invoke(this, e);

    /// <summary>
    /// Raises <see cref="Loaded"/>.
    /// </summary>
    protected virtual void OnLoaded(object sender, LoadEventArgs e) => Loaded?.Invoke(this, e);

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

        IsReady = true;
        OnLoaded(this, e);
        Invalidate(VisualPropertyInvalidateModes.Measure);
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            _container.Cancel();
            Interlocked.Exchange(ref _layout, null)?.Dispose();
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
    protected override D2D_SIZE_F MeasureCore(D2D_SIZE_F constraint)
    {
        ValidateProperties();
        var size = MeasureWithPadding(constraint, c => _container.EnsureLinesParsed(c));
        if (HasFallback)
            return base.MeasureCore(constraint);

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
                var floatLine = Math.Max(0, -finalRect.top / lineHeight);
                var line = floatLine.CeilingI();
                if (line != _currentLineNumber)
                {
                    _currentLineNumber = line;
                    _layout?.Dispose();
                    _layout = null;
                }
            }
        }
        base.ArrangeCore(finalRect);
    }

    /// <inheritdoc/>
    protected override IComObject<IDWriteTextLayout>? CheckLayout(bool throwIfNull)
    {
        var layout = _layout;
        if ((layout == null || layout.IsDisposed) && throwIfNull)
            throw new WiceException("0023: Operation on '" + Name + "' of type '" + GetType().FullName + "' is invalid as it was not measured.");

        return layout;
    }

    private TextContainer? _layoutContainer;
    private int _layoutLineNumber = -1;
    private float _layoutMaxWidth;
    private float _layoutMaxHeight;

    /// <inheritdoc/>
    protected override IComObject<IDWriteTextLayout>? GetLayout(float maxWidth, float maxHeight)
    {
        if (HasFallback)
            return base.GetLayout(maxWidth, maxHeight);

        maxHeight = Math.Min(maxHeight, ParentsAbsoluteClipRect?.Height ?? 0);
        if (_layout != null && !_layout.IsDisposed &&
            ReferenceEquals(_layoutContainer, _container) &&
            _layoutLineNumber == _currentLineNumber &&
            _layoutMaxWidth == maxWidth &&
            _layoutMaxHeight == maxHeight)
            return _layout;

        _layout?.Dispose();
        _layout = null;

        var totalLines = _container.Lines?.Length ?? 0;
        var maxLastLine = totalLines > 0 ? totalLines - 1 : _currentLineNumber;
        var lineHeight = _container.ParsedMetrics.height;
        var estimatedSpan = lineHeight > 0 && maxHeight > 0 ? Math.Max(0, (int)Math.Ceiling(maxHeight / lineHeight)) : 0;
        var lastLine = Math.Min(maxLastLine, _currentLineNumber + estimatedSpan);

        var format = GetFormat();
        do
        {
            var text = _container.GetText(_currentLineNumber, lastLine);
            if (text == null)
                return null;

            var layout = Application.CurrentResourceManager.CreateTextLayout(format, text, 0, maxWidth, maxHeight);
            var metrics = layout.GetMetrics1();
            if (metrics.heightIncludingTrailingWhitespace > maxHeight || (totalLines > 0 && lastLine >= maxLastLine))
            {
                _renderedText = text;
                _layout = layout;
                _layoutContainer = _container;
                _layoutLineNumber = _currentLineNumber;
                _layoutMaxWidth = maxWidth;
                _layoutMaxHeight = maxHeight;
                break;
            }

            lastLine++;
            layout.Dispose();
        }
        while (true);
        return _layout;
    }

    private void SetFastTextBoxText(string text)
    {
        if (_container.Text == text)
            return;

        IsReady = false;
        _currentLineNumber = 0;
        Interlocked.Exchange(ref _layout, null)?.Dispose();
        var old = Interlocked.Exchange(ref _container, new TextContainer(this, text));
        old.Cancel();
        Invalidate(VisualPropertyInvalidateModes.Measure);
    }

    /// <inheritdoc/>
    protected internal override void RenderCore(RenderContext context)
    {
        if (!IsReady)
            return;

        base.RenderCore(context);
    }

    private sealed class TextContainer(FastTextBox visual, string? text)
    {
        public const char NotUnicode = '\uFFFF';

        private D2D_SIZE_F _parsedConstraint;
        private D2D_SIZE_F _parsedSize;
        private readonly Lock _lock = new();
        private readonly CancellationTokenSource _cts = new();
        private bool _wasParsingDeffered;

        public FastTextBox Visual = visual;
        public string Text = text ?? string.Empty;
        public Line[]? Lines;
        public Task? LoadingLines;
        public D2D_SIZE_F ParsedMetrics;
        public DWRITE_WORD_WRAPPING ParsedWrapping;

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
                return _parsedSize; // cache

            var wrapping = Visual.WordWrapping;
            if (wrapping != DWRITE_WORD_WRAPPING.DWRITE_WORD_WRAPPING_NO_WRAP && constraint.width.IsNotSet())
            {
                wrapping = DWRITE_WORD_WRAPPING.DWRITE_WORD_WRAPPING_NO_WRAP;
            }

            if (_parsedConstraint == constraint && ParsedWrapping == wrapping && !refresh)
                return _parsedSize;

            Visual.HasFallback = false;
            ParsedMetrics = ComputeMetrics();
            var maxCharactersPerLine = 0;
            var lines = new List<Line>();
            var position = 0;
            var length = 0;
            var text = Text;
            var batchSize = 0;
            var lastWordPosition = 0;
            var inSeparator = true;
            var e = new LoadEventArgs();
            for (var i = 0; i < text.Length; i++)
            {
                if (!loadCharacter(ref i))
                    break;
            }

            bool loadCharacter(ref int i)
            {
                var c = text[i];
                var n = i + 1 < Text.Length ? Text[i + 1] : NotUnicode;

                if (c == '\n' || (c == '\r' && n == '\n'))
                {
                    var line = new Line(position, length);
                    if (length > maxCharactersPerLine)
                    {
                        maxCharactersPerLine = length;
                    }

                    lock (_lock) lines.Add(line);
                    length = 0;
                    if (c == '\r')
                    {
                        i++;
                    }
                    position = i + 1;

                    if (LoadingLines != null)
                    {
                        batchSize++;
                        if (e.NextEventBatchSize == batchSize)
                        {
                            batchSize = 0;
                            e.LoadedLines = lines.Count;
                            Visual.OnLoading(Visual, e);
                            if (e.Cancel)
                            {
                                Visual.LoadingWasCancelled = true;
                                return false;
                            }
                        }
                    }

                    _wasParsingDeffered = LoadingLines == null && lines.Count == Visual.DeferredParsingLineCountThreshold;
                    if (_wasParsingDeffered)
                    {
                        var start = i + 1;
                        e.LoadedLines = lines.Count;
                        Visual.OnLoading(Visual, e);
                        Visual.LoadingWasCancelled = e.Cancel;
                        if (!Visual.LoadingWasCancelled)
                        {
                            var bgLines = new List<Line>(lines);
                            var bgPosition = position;
                            var bgLength = length;
                            var bgMaxChars = maxCharactersPerLine;
                            var bgBatchSize = 0;
                            var bgLastWordPos = lastWordPosition;
                            var bgInSep = inSeparator;
                            var token = _cts.Token;
                            var metrics = ParsedMetrics;
                            LoadingLines = Task.Run(() =>
                            {
                                try
                                {
                                    for (var i2 = start; i2 < text.Length && !token.IsCancellationRequested; i2++)
                                    {
                                        var c2 = text[i2];
                                        var n2 = i2 + 1 < text.Length ? text[i2 + 1] : NotUnicode;
                                        if (c2 == '\n' || (c2 == '\r' && n2 == '\n'))
                                        {
                                            var line2 = new Line(bgPosition, bgLength);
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
                                            bgLength++;
                                            if (wrapping == DWRITE_WORD_WRAPPING.DWRITE_WORD_WRAPPING_NO_WRAP)
                                                continue;

                                            if (wrapping == DWRITE_WORD_WRAPPING.DWRITE_WORD_WRAPPING_CHARACTER)
                                            {
                                                if (metrics.width * bgLength > constraint.width)
                                                {
                                                    var line2 = new Line(bgPosition, bgLength - 1);
                                                    if (bgLength - 1 > bgMaxChars)
                                                    {
                                                        bgMaxChars = bgLength - 1;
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
                                                    var line2 = new Line(bgPosition, lineLen);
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

                                    if (bgLength > 0 && !Visual.LoadingWasCancelled && !token.IsCancellationRequested)
                                    {
                                        bgLines.Add(new Line(bgPosition, bgLength));
                                    }

                                    if (!token.IsCancellationRequested)
                                    {
                                        Line[] finalLines;
                                        lock (_lock)
                                        {
                                            finalLines = [.. bgLines];
                                            Lines = finalLines;
                                            _parsedConstraint = constraint;
                                            ParsedWrapping = wrapping;
                                            _parsedSize = new D2D_SIZE_F(bgMaxChars * metrics.width, finalLines.Length * metrics.height);
                                        }

                                        e.LoadedLines = finalLines.Length;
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
                    length++;

                    if (wrapping == DWRITE_WORD_WRAPPING.DWRITE_WORD_WRAPPING_NO_WRAP)
                        return true;

                    if (wrapping == DWRITE_WORD_WRAPPING.DWRITE_WORD_WRAPPING_CHARACTER)
                    {
                        if (ParsedMetrics.width * length > constraint.width)
                        {
                            var line = new Line(position, length - 1);
                            if (length - 1 > maxCharactersPerLine)
                            {
                                maxCharactersPerLine = length - 1;
                            }

                            lock (_lock) lines.Add(line);
                            length = 0;
                            position = i;
                        }
                        return true;
                    }

                    var uc = char.GetUnicodeCategory(c);
                    var isSeparator = uc == UnicodeCategory.SpaceSeparator || uc == UnicodeCategory.LineSeparator || uc == UnicodeCategory.ParagraphSeparator;

                    if (isSeparator)
                    {
                        // we currently don't support scrupulously all Direct Write wrapping possibilities here
                        if (ParsedMetrics.width * length > constraint.width)
                        {
                            var line = new Line(position, lastWordPosition - position);
                            if (length - 1 > maxCharactersPerLine)
                            {
                                maxCharactersPerLine = length - 1;
                            }

                            lock (_lock) lines.Add(line);
                            length = 0;
                            position = i;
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

            if (LoadingLines == null && length > 0)
            {
                var line = new Line(position, length);
                lock (_lock) lines.Add(line);
            }

            lock (_lock) Lines = [.. lines];

            _parsedConstraint = constraint;
            ParsedWrapping = wrapping;

            // note: fallback cannot/mustnot happen if we're loading in another thread
            Visual.HasFallback = Lines.Length < Visual.FallbackLineCountThreshold;
            if (Visual.HasFallback)
            {
                Lines = null;
                _parsedSize = new D2D_SIZE_F();
            }
            else
            {
                _parsedSize = new D2D_SIZE_F(maxCharactersPerLine * ParsedMetrics.width, Lines.Length * ParsedMetrics.height);
            }

            if (!_wasParsingDeffered || Visual.LoadingWasCancelled)
            {
                Visual.OnLoaded(this, e);
            }
            return _parsedSize;
        }

        public override string ToString() => Text;

        public string? GetText(int firstLineIndex, int lastLineIndex)
        {
            if (Lines == null)
                return null;

            if (firstLineIndex < 0 || firstLineIndex >= Lines.Length)
                return null;

            var firstLine = Lines[firstLineIndex];
            if (lastLineIndex >= Lines.Length)
#if NETFRAMEWORK
                return Text.Substring(firstLine.Position);
#else
                return Text[firstLine.Position..];
#endif

            var length = Lines[lastLineIndex].Position - firstLine.Position + Lines[lastLineIndex].Length;
            return Text.Substring(firstLine.Position, length);
        }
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
