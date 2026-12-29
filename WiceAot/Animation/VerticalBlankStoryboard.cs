namespace Wice.Animation;

/// <summary>
/// A storyboard driven by the system's vertical blank (VBlank) ticks.
/// </summary>
public partial class VerticalBlankStoryboard(Window window) : Storyboard(window), IDisposable
{
    // Drives ticks off the display's vertical blank.
    private VerticalBlankTicker? _ticker = new();

    /// <summary>
    /// Gets or sets the integer divisor applied to the VBlank frequency to reduce the number of storyboard ticks.
    /// </summary>
    public virtual int TickDivider
    {
        get => _ticker?.TickDivider ?? 1;
        set
        {
            var ticker = _ticker;
            if (ticker != null)
            {
                ticker.TickDivider = value;
            }
        }
    }

    /// <summary>
    /// Forwards the ticker's <c>Tick</c> event to the storyboard's tick handler.
    /// </summary>
    /// <param name="sender">The ticker raising the event.</param>
    /// <param name="e">Event arguments.</param>
    private void OnTickerTick(object? sender, EventArgs e) => OnTick();

    /// <inheritdoc/>
    public override void Stop()
    {
        var ticker = _ticker;
        if (ticker != null)
        {
            ticker.Tick -= OnTickerTick;
            ticker.Stop();
        }
        base.Stop();
    }

    /// <inheritdoc/>
    public override void Start()
    {
        var ticker = _ticker;
#if NETFRAMEWORK
        if (ticker == null)
            throw new ObjectDisposedException(nameof(VerticalBlankStoryboard));
#else
        ObjectDisposedException.ThrowIf(ticker == null, nameof(VerticalBlankStoryboard));
#endif
        base.Start();
        ticker.Tick -= OnTickerTick;
        ticker.Tick += OnTickerTick;
        ticker.EnsureStarted();
    }

    /// <summary>
    /// Releases resources used by this storyboard, including the underlying vertical blank ticker.
    /// </summary>
    public void Dispose() { Dispose(disposing: true); GC.SuppressFinalize(this); }

    /// <summary>
    /// Stops and disposes the vertical blank ticker.
    /// </summary>
    /// <param name="disposing"><see langword="true"/> when called from <see cref="Dispose()"/>.</param>
    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
        {
            var ticker = Interlocked.Exchange(ref _ticker, null);
            if (ticker != null)
            {
                ticker.Tick -= OnTickerTick;
                ticker.Stop();
                ticker.Dispose();
            }
        }
    }
}
