namespace Wice;

/// <summary>
/// Wraps an arbitrary source object and optionally a member on that source,
/// providing change notifications and enumeration utilities for data-binding scenarios.
/// </summary>
public class DataSource : IDisposable
{
    private static readonly ConcurrentDictionary<(Type Type, string Member), PropertyInfo?> _propertyCache = new();
    private WeakEventRelay? _relay;
    private bool _disposed;

    /// <summary>
    /// Raised when the observed source signals a change relevant to this instance.
    /// </summary>
    public event EventHandler<EventArgs>? SourceChanged;

    /// <summary>
    /// Initializes a new instance wrapping the specified source.
    /// </summary>
    /// <param name="source">The source object to observe and/or enumerate. May be null.</param>
    public DataSource(object? source)
    {
        Source = source;

        var ncc = source as INotifyCollectionChanged;
        var npc = source as INotifyPropertyChanged;
        if (ncc != null || npc != null)
        {
            _relay = new WeakEventRelay(this, ncc, npc);
        }
    }

    /// <summary>
    /// Initializes a new instance wrapping the specified source and member.
    /// </summary>
    /// <param name="source">The source object to observe and/or enumerate. May be null.</param>
    /// <param name="memberName">The name of the member (typically a property) on <paramref name="source"/> to observe/enumerate.</param>
    public DataSource(object? source, string memberName)
        : this(source)
    {
        ExceptionExtensions.ThrowIfNull(memberName, nameof(memberName));
        Source = source;
        MemberName = memberName;
    }

    /// <summary>
    /// Unsubscribes from source change notifications.
    /// </summary>
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Releases managed resources subscribed by this <see cref="DataSource"/>.
    /// </summary>
    protected virtual void Dispose(bool disposing)
    {
        if (_disposed)
            return;

        _disposed = true;
        if (disposing)
        {
            Interlocked.Exchange(ref _relay, null)?.Detach();
        }
    }

    private sealed class WeakEventRelay
    {
        private readonly WeakReference<DataSource> _target;
        private INotifyCollectionChanged? _ncc;
        private INotifyPropertyChanged? _npc;

        public WeakEventRelay(DataSource target, INotifyCollectionChanged? ncc, INotifyPropertyChanged? npc)
        {
            _target = new WeakReference<DataSource>(target);
            _ncc = ncc;
            _npc = npc;
            if (_ncc != null)
            {
                _ncc.CollectionChanged += OnCollectionChanged;
            }
            if (_npc != null)
            {
                _npc.PropertyChanged += OnPropertyChanged;
            }
        }

        private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            if (_target.TryGetTarget(out var ds))
            {
                ds.OnSourceCollectionChanged(e);
            }
            else
            {
                Detach();
            }
        }

        private void OnPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (_target.TryGetTarget(out var ds))
            {
                ds.OnSourcePropertyChanged(e);
            }
            else
            {
                Detach();
            }
        }

        public void Detach()
        {
            var ncc = Interlocked.Exchange(ref _ncc, null);
            if (ncc != null)
            {
                ncc.CollectionChanged -= OnCollectionChanged;
            }

            var npc = Interlocked.Exchange(ref _npc, null);
            if (npc != null)
            {
                npc.PropertyChanged -= OnPropertyChanged;
            }
        }
    }

    /// <summary>
    /// Gets the wrapped source instance. May be null.
    /// </summary>
    public object? Source { get; }

    /// <summary>
    /// Gets the optional member name on <see cref="Source"/> that this instance focuses on.
    /// </summary>
    public string? MemberName { get; }

    /// <summary>
    /// Invokes <see cref="SourceChanged"/> with the provided event arguments.
    /// </summary>
    /// <param name="sender">The sender of the change.</param>
    /// <param name="e">Event arguments.</param>
    protected virtual void OnSourceChanged(object? sender, EventArgs e) => SourceChanged?.Invoke(sender, e);

    /// <summary>
    /// Handles property change notifications from the source.
    /// </summary>
    /// <param name="e">The property change event data.</param>
    protected virtual void OnSourcePropertyChanged(PropertyChangedEventArgs e)
    {
        if (e.PropertyName.EqualsIgnoreCase(MemberName))
        {
            OnSourceChanged(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Handles collection change notifications from the source.
    /// </summary>
    /// <param name="e">The collection change event data.</param>
    protected virtual void OnSourceCollectionChanged(NotifyCollectionChangedEventArgs e) => OnSourceChanged(this, EventArgs.Empty);

    private static PropertyInfo? GetCachedProperty(Type type, string member) =>
        _propertyCache.GetOrAdd((type, member), static key => ResolveReadableProperty(key.Type, key.Member));

#if !NETFRAMEWORK
    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Binding by member name reads the application's own item types, which must keep the members they bind to. A member that was trimmed is not found and the item itself is used.")]
#endif
    private static PropertyInfo? ResolveReadableProperty(Type type, string member)
    {
        try
        {
            var p = type.GetProperty(member, BindingFlags.Instance | BindingFlags.Public);
            if (p != null && p.CanRead)
                return p;
        }
        catch (AmbiguousMatchException)
        {
            // fall back to scanning for shadowed property
        }

        return type.GetProperties(BindingFlags.Instance | BindingFlags.Public).FirstOrDefault(p => p.CanRead && p.Name == member);
    }

    /// <summary>
    /// Reads a value from <paramref name="item"/> using cached reflection lookup.
    /// </summary>
    /// <param name="member">Optional readable property name on <paramref name="item"/> to get.</param>
    /// <param name="item">The item to read the value from.</param>
    /// <returns>
    /// If <paramref name="member"/> is null or not found, returns <paramref name="item"/>; otherwise returns the property's value.
    /// </returns>
    protected virtual object? GetValue(string? member, object? item)
    {
        if (member == null || item == null)
            return item;

        var pi = GetCachedProperty(item.GetType(), member);
        if (pi == null)
            return item;

        return pi.GetValue(item);
    }

    /// <summary>
    /// Enumerates the wrapped source (or a member of it) and optionally projects and formats each item.
    /// </summary>
    /// <param name="options">
    /// Optional enumeration options:
    /// - <see cref="DataSourceEnumerateOptions.Member"/>: If set, for each item read that property via reflection.
    /// - <see cref="DataSourceEnumerateOptions.Format"/>: If set, apply <see cref="string.Format(string, object?)"/> to the selected value.
    /// </param>
    /// <returns>
    /// An <see cref="IEnumerable"/> that yields items (or projected values) from the source. If the source is null or not enumerable, yields nothing.
    /// </returns>
#if !NETFRAMEWORK
    [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "Binding by member name reads the application's own source type, which must keep the member it binds to. A member that was trimmed is not found and nothing is enumerated.")]
#endif
    public virtual IEnumerable Enumerate(DataSourceEnumerateOptions? options = null)
    {
        var source = Source;
        if (source == null)
            yield break;

        options ??= new DataSourceEnumerateOptions();
        IEnumerable? enumerable;
        if (MemberName == null)
        {
            enumerable = source as IEnumerable;
        }
        else
        {
            enumerable = GetCachedProperty(source.GetType(), MemberName)?.GetValue(source) as IEnumerable
                ?? source.GetType().GetUnambiguousProperty(MemberName)?.GetValue(source) as IEnumerable;
        }

        if (enumerable != null)
        {
            foreach (var obj in enumerable)
            {
                var value = GetValue(options.Member, obj);
                if (options.Format == null)
                {
                    yield return value;
                }
                else
                {
                    yield return string.Format(options.Format, value);
                }
            }
            yield break;
        }
    }
}
