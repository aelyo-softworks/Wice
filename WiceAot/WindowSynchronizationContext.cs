namespace Wice;

/// <summary>
/// A <see cref="SynchronizationContext"/> that marshals work to the main (UI) thread
/// of the owning <see cref="Window"/> within a Wice <see cref="Application"/>.
/// </summary>
public class WindowSynchronizationContext : SynchronizationContext
{
    private SynchronizationContext? _previous;

    /// <summary>
    /// Initializes a new instance of the <see cref="WindowSynchronizationContext"/> class bound to the current managed thread.
    /// </summary>
    public WindowSynchronizationContext()
        : this(Environment.CurrentManagedThreadId)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="WindowSynchronizationContext"/> class bound to the specified managed thread.
    /// </summary>
    /// <param name="managedThreadId">The managed thread identifier of the target UI thread.</param>
    public WindowSynchronizationContext(int managedThreadId)
    {
        ManagedThreadId = managedThreadId;
    }

    /// <summary>
    /// Gets the managed thread id captured when this context instance was created.
    /// </summary>
    public int ManagedThreadId { get; }

    /// <inheritdoc/>
    public override SynchronizationContext CreateCopy() => new WindowSynchronizationContext(ManagedThreadId);

    /// <inheritdoc/>
    public override void Send(SendOrPostCallback d, object? state)
    {
        ExceptionExtensions.ThrowIfNull(d, nameof(d));
        var task = GetWindow()?.RunTaskOnMainThread(() => d(state));
        task?.GetAwaiter().GetResult();
    }

    /// <inheritdoc/>
    public override void Post(SendOrPostCallback d, object? state)
    {
        ExceptionExtensions.ThrowIfNull(d, nameof(d));
        GetWindow()?.RunTaskOnMainThread(() => d(state), true);
    }

    /// <summary>
    /// Installs a <see cref="WindowSynchronizationContext"/> as the current context for the calling thread,
    /// preserving the previous context for later restoration via <see cref="Uninstall"/>.
    /// </summary>
    public static void Install() => InstallCore();

    private static bool InstallCore()
    {
        var current = Current;
        if (current is WindowSynchronizationContext)
            return false;

        var context = new WindowSynchronizationContext { _previous = current };
        SetSynchronizationContext(context);
        return true;
    }

    /// <summary>
    /// Restores the previously active <see cref="SynchronizationContext"/> that was captured at <see cref="Install"/> time.
    /// </summary>
    public static void Uninstall()
    {
        if (Current is WindowSynchronizationContext context)
        {
            SetSynchronizationContext(context._previous);
        }
    }

    /// <summary>
    /// Executes <paramref name="action"/> with a <see cref="WindowSynchronizationContext"/> installed
    /// and restores the previous context afterward.
    /// </summary>
    /// <param name="action">The action to execute.</param>
    public static void WithContext(Action action)
    {
        ExceptionExtensions.ThrowIfNull(action, nameof(action));
        var installed = InstallCore();
        try
        {
            action();
        }
        finally
        {
            if (installed)
            {
                Uninstall();
            }
        }
    }

    /// <summary>
    /// Executes <paramref name="action"/> with a <see cref="WindowSynchronizationContext"/> installed,
    /// returns its result, and restores the previous context afterward.
    /// </summary>
    /// <typeparam name="T">The return type.</typeparam>
    /// <param name="action">The function to execute.</param>
    /// <returns>The value returned by <paramref name="action"/>.</returns>
    public static T WithContext<T>(Func<T> action)
    {
        ExceptionExtensions.ThrowIfNull(action, nameof(action));
        var installed = InstallCore();
        try
        {
            return action();
        }
        finally
        {
            if (installed)
            {
                Uninstall();
            }
        }
    }

    /// <summary>
    /// Resolves a window to use for marshaling work to the main thread.
    /// </summary>
    /// <returns>
    /// The first non-background <see cref="Window"/> with a scheduler when available; otherwise the first window
    /// with a scheduler; or <see langword="null"/> when no suitable window exists.
    /// </returns>
    protected virtual Window? GetWindow()
    {
        var windows = Application.GetApplication(ManagedThreadId)?.Windows;
        if (windows == null || windows.Count == 0)
            return null;

        return windows.FirstOrDefault(w => w.TaskScheduler != null && !w.IsBackground) ?? windows.FirstOrDefault(w => w.TaskScheduler != null);
    }
}
