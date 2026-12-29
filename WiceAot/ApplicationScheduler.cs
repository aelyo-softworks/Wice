namespace Wice;

/// <summary>
/// A custom TaskScheduler that integrates with the Win32 message loop to schedule and execute tasks
/// on the thread processing window messages.
/// </summary>
public partial class ApplicationScheduler : TaskScheduler, IDisposable
{
    private const int StopIndex = 0;
    private const int DequeueIndex = StopIndex + 1;

    private readonly ConcurrentQueue<Task> _tasks = new();
    private readonly AutoResetEvent _stop = new(false);
    private readonly AutoResetEvent _dequeue = new(false);
    private readonly nint[] _waitHandles = new nint[DequeueIndex + 1];
    private readonly Lock _handleLock = new();
    private long _lastDequeueTicks;
    private volatile bool _disposedValue;

    /// <summary>
    /// Occurs immediately before a queued task is executed by <see cref="Dequeue(bool)"/>.
    /// </summary>
    public event EventHandler? Executing;

    /// <summary>
    /// Initializes a new instance of the <see cref="ApplicationScheduler"/> class.
    /// </summary>
    public ApplicationScheduler()
    {
        WaitTimeout = 1000;
        _waitHandles[StopIndex] = _stop.SafeWaitHandle.DangerousGetHandle();
        _waitHandles[DequeueIndex] = _dequeue.SafeWaitHandle.DangerousGetHandle();
    }

    /// <summary>
    /// Gets the number of tasks currently queued.
    /// </summary>
    public int QueueCount => _tasks.Count;

    /// <summary>
    /// Gets the timestamp of the last successful dequeue trigger, used to throttle <see cref="TriggerDequeue()"/>.
    /// </summary>
    public DateTime LastDequeue { get; protected set; }

    /// <summary>
    /// Gets or sets the minimum time, in milliseconds, between consecutive dequeue triggers.
    /// </summary>
    public virtual int DequeueTimeout { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether to dequeue and execute remaining tasks during disposal.
    /// </summary>
    public virtual bool DequeueOnDispose { get; set; }

    /// <summary>
    /// Gets or sets the maximum wait time, in milliseconds, for <see cref="GetMessage(out MSG, HWND, uint, uint)"/>
    /// when waiting for either new input or internal events.
    /// </summary>
    public virtual int WaitTimeout { get; set; }

    /// <inheritdoc/>
    protected override IEnumerable<Task>? GetScheduledTasks() => _tasks;

    /// <inheritdoc/>
    protected override bool TryExecuteTaskInline(Task task, bool taskWasPreviouslyQueued) => false;

    /// <inheritdoc/>
    protected override void QueueTask(Task task)
    {
        ArgumentNullException.ThrowIfNull(task);
        if (_disposedValue)
            return;

        _tasks.Enqueue(task);
        TriggerDequeue();
    }

    /// <summary>
    /// Waits for either window messages, a stop request, or a dequeue signal and optionally executes queued tasks.
    /// </summary>
    /// <param name="msg">When the method returns TRUE, receives the next message removed from the queue.</param>
    /// <param name="hWnd">A window handle to filter messages, or <see cref="HWND.Null"/> for all.</param>
    /// <param name="wMsgFilterMin">The integer value of the lowest message value to be retrieved.</param>
    /// <param name="wMsgFilterMax">The integer value of the highest message value to be retrieved.</param>
    /// <returns>
    /// - TRUE if a message was removed and returned in <paramref name="msg"/>.<br/>
    /// - FALSE if a quit/stop condition was encountered; in this case, <paramref name="msg"/> contains a sentinel
    ///   (e.g., <c>WM_QUIT</c> or <see cref="Application.WM_HOSTQUIT"/>).<br/>
    /// - In non-DEBUG builds, may return -1 (error) on wait failure.
    /// </returns>
    protected unsafe internal BOOL GetMessage(out MSG msg, HWND hWnd, uint wMsgFilterMin, uint wMsgFilterMax)
    {
        if (_disposedValue)
        {
            msg = new MSG { message = Application.WM_HOSTQUIT };
            return false;
        }

        var stopRef = false;
        var dequeueRef = false;
        lock (_handleLock)
        {
            if (_disposedValue || _stop.SafeWaitHandle.IsInvalid || _dequeue.SafeWaitHandle.IsInvalid)
            {
                msg = new MSG { message = Application.WM_HOSTQUIT };
                return false;
            }

            _stop.SafeWaitHandle.DangerousAddRef(ref stopRef);
            _dequeue.SafeWaitHandle.DangerousAddRef(ref dequeueRef);
        }

        try
        {
            var count = _waitHandles.Length;
            fixed (nint* waitHandles = _waitHandles)
            {
                do
                {
                    if (_disposedValue)
                    {
                        msg = new MSG { message = Application.WM_HOSTQUIT };
                        return false;
                    }

                    var waitMs = (uint)WaitTimeout;
                    if (DequeueTimeout > 0 && !_tasks.IsEmpty)
                    {
                        waitMs = (uint)Math.Min(WaitTimeout, Math.Max(1, DequeueTimeout));
                    }

                    var evt = Functions.MsgWaitForMultipleObjectsEx(
                        (uint)count,
                        (nint)waitHandles,
                        waitMs,
                        QUEUE_STATUS_FLAGS.QS_ALLINPUT,
                        MSG_WAIT_FOR_MULTIPLE_OBJECTS_EX_FLAGS.MWMO_INPUTAVAILABLE);
                    if (evt == WAIT_EVENT.WAIT_FAILED)
                    {
                        if (_disposedValue)
                        {
                            msg = new MSG { message = Application.WM_HOSTQUIT };
                            return false;
                        }
#if DEBUG
                        throw new WiceException("0034: GetMessage wait failed.");
#else
                        msg = new MSG { message = Application.WM_HOSTQUIT };
                        return -1;
#endif
                    }

                    if (evt == WAIT_EVENT.WAIT_TIMEOUT)
                    {
                        if (!_tasks.IsEmpty)
                        {
                            Dequeue(true);
                        }
                        continue;
                    }

                    var ie = (int)evt;
                    if (ie == count) // new input available
                    {
                        var ret = Functions.PeekMessageW(out msg, hWnd, wMsgFilterMin, wMsgFilterMax, PEEK_MESSAGE_REMOVE_TYPE.PM_REMOVE);
                        if (ret)
                        {
                            if (msg.message == MessageDecoder.WM_QUIT) // WM_QUIT is a special message that indicates the application should stop processing messages
                                return false;

                            return ret;
                        }

                        continue;
                    }

                    if (ie == StopIndex)
                    {
                        msg = new MSG { message = Application.WM_HOSTQUIT };
                        return false;
                    }

                    if (ie == DequeueIndex)
                    {
                        Dequeue(true);
                    }
                }
                while (true);
            }
        }
        finally
        {
            if (dequeueRef)
            {
                _dequeue.SafeWaitHandle.DangerousRelease();
            }

            if (stopRef)
            {
                _stop.SafeWaitHandle.DangerousRelease();
            }
        }
    }

    /// <summary>
    /// Raises the <see cref="Executing"/> event.
    /// </summary>
    /// <param name="sender">The sender, typically <see langword="this"/>.</param>
    /// <param name="e">Event arguments.</param>
    protected virtual void OnExecuting(object sender, EventArgs e) => Executing?.Invoke(this, e);

    /// <summary>
    /// Removes all queued tasks without executing them.
    /// </summary>
    public virtual void ClearQueue() => Dequeue(false);

    /// <summary>
    /// Signals the internal dequeue event, optionally throttled by <see cref="DequeueTimeout"/>.
    /// </summary>
    /// <returns>
    /// <see langword="true"/> if the signal was sent; otherwise, <see langword="false"/> (e.g., throttled or disposed).
    /// </returns>
    public virtual bool TriggerDequeue()
    {
        if (_disposedValue)
            return false;

        var timeout = DequeueTimeout;
        if (timeout > 0)
        {
            var now = Environment.TickCount64;
            var last = Interlocked.Read(ref _lastDequeueTicks);
            if ((now - last) < timeout)
                return false;

            if (Interlocked.CompareExchange(ref _lastDequeueTicks, now, last) != last)
                return false;

            LastDequeue = DateTime.Now;
        }

        lock (_handleLock)
        {
            if (_disposedValue)
                return false;

            return _dequeue.Set();
        }
    }

    /// <summary>
    /// Removes and optionally executes all tasks from the queue.
    /// </summary>
    /// <param name="execute">A value indicating whether the dequeued tasks should be executed.  If <see langword="true"/>, each task is
    /// executed as it is dequeued; otherwise, tasks are only removed from the queue.</param>
    /// <returns>The number of tasks that were removed from the queue.</returns>
    protected virtual int Dequeue(bool execute)
    {
        if (_disposedValue)
            return 0;

        var count = 0;
        do
        {
            if (!_tasks.TryDequeue(out var task))
                break;

            if (execute)
            {
                OnExecuting(this, EventArgs.Empty);
                TryExecuteTask(task);
            }
            count++;
        }
        while (true);
        return count;
    }

    /// <summary>
    /// Releases resources used by the scheduler and signals termination to any waiting loops.
    /// </summary>
    public void Dispose() { Dispose(disposing: true); GC.SuppressFinalize(this); }

    /// <summary>
    /// Disposes the scheduler, signaling stop and releasing native handles. Optionally executes remaining tasks.
    /// </summary>
    /// <param name="disposing">
    /// <see langword="true"/> when called from <see cref="Dispose()"/>; otherwise, from a finalizer (not used).
    /// </param>
    protected virtual void Dispose(bool disposing)
    {
        if (!_disposedValue)
        {
            if (disposing)
            {
                if (DequeueOnDispose)
                {
                    Dequeue(true);
                }

                lock (_handleLock)
                {
                    _disposedValue = true;
                    _stop.Set();
                    _stop.SafeDispose();
                    _dequeue.SafeDispose();
                }
            }
            else
            {
                _disposedValue = true;
            }
        }
    }
}
