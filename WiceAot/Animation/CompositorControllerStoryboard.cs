namespace Wice.Animation;

/// <summary>
/// Storyboard that drives animation ticks synchronized with the Windows Composition
/// <c>CompositorController</c> commit cycle.
/// </summary>
public partial class CompositorControllerStoryboard(Window window) : Storyboard(window), IDisposable
{
    private int _tickDivider = 1;
    private CancellationTokenSource? _cts;

    /// <summary>
    /// Gets or sets the tick divider used to throttle calls.
    /// </summary>
    public virtual int TickDivider { get => _tickDivider; set => _tickDivider = value.Clamp(1); }

    /// <inheritdoc/>
    public override void Stop()
    {
        CancelLoop();
        base.Stop();
    }

    private void CancelLoop()
    {
        var cts = Interlocked.Exchange(ref _cts, null);
        if (cts != null)
        {
            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
            cts.Dispose();
        }
    }

    private async Task RunLoopAsync(CompositorController controller, CancellationToken cancellationToken)
    {
        var smallCount = 0;

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                // wait completion of the previous compositor commit before attempting to tick.
                await controller.EnsurePreviousCommitCompletedAsync().AsTask(cancellationToken).ConfigureAwait(false);

                if (cancellationToken.IsCancellationRequested)
                    return;

                // apply tick throttling if requested through TickDivider.
                var divider = _tickDivider;
                if (divider > 1)
                {
                    smallCount++;
                    if (smallCount < divider)
                        continue;

                    smallCount = 0;
                }

                OnTick();
            }
        }
        catch (OperationCanceledException)
        {
            // Expected on Stop/Dispose.
        }
        catch (ObjectDisposedException)
        {
            // Controller or window was disposed.
        }
        catch (COMException)
        {
            // Composition device lost or window closed.
        }
        catch (Exception ex)
        {
            Application.Trace("CompositorControllerStoryboard error: " + ex);
        }
    }

    /// <inheritdoc/>
    public override void Start()
    {
        var controller = Window?.CompositorController;
        if (controller == null)
            throw new InvalidOperationException();

        CancelLoop();
        var cts = new CancellationTokenSource();
        _cts = cts;

        base.Start();

        _ = Task.Run(() => RunLoopAsync(controller, cts.Token), cts.Token);
    }

    /// <summary>
    /// Releases resources used by this storyboard.
    /// </summary>
    public void Dispose() { Dispose(disposing: true); GC.SuppressFinalize(this); }

    /// <summary>
    /// Stops the animation loop and disposes synchronization resources.
    /// </summary>
    /// <param name="disposing"><see langword="true"/> when called from <see cref="Dispose()"/>.</param>
    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
        {
            CancelLoop();
        }
    }
}
