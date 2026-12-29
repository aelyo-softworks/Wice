namespace Wice;

/// <summary>
/// Vertical item presenter with selectable items and simple data-binding support.
/// </summary>
public partial class ListBox : Visual, IDataSourceVisual, ISelectorVisual
{
    /// <summary>
    /// Data source backing the list. Accepts any enumerable or a <see cref="DataSource"/>. Changes trigger Measure invalidation.
    /// </summary>
    public static VisualProperty DataSourceProperty { get; } = VisualProperty.Add<object>(typeof(ListBox), nameof(DataSource), VisualPropertyInvalidateModes.Measure);

    /// <summary>
    /// Optional member name projected from each item during enumeration. Null is normalized via <c>NullifyString</c>.
    /// </summary>
    public static VisualProperty DataItemMemberProperty { get; } = VisualProperty.Add<string>(typeof(ListBox), nameof(DataItemMember), VisualPropertyInvalidateModes.Measure, convert: NullifyString);

    /// <summary>
    /// Optional item display format applied after member projection (e.g., "{0:G}"). Null is normalized via <c>NullifyString</c>.
    /// </summary>
    public static VisualProperty DataItemFormatProperty { get; } = VisualProperty.Add<string>(typeof(ListBox), nameof(DataItemFormat), VisualPropertyInvalidateModes.Measure, convert: NullifyString);

    /// <summary>
    /// Binder used to create/bind item visuals. When null, a new <see cref="DataBinder"/> is used.
    /// </summary>
    public static VisualProperty DataBinderProperty { get; } = VisualProperty.Add<DataBinder>(typeof(ListBox), nameof(DataBinder), VisualPropertyInvalidateModes.Measure);

    /// <summary>
    /// When true, arranges to an integral multiple of the first item's height (trims bottom). Defaults to false.
    /// </summary>
    public static VisualProperty IntegralHeightProperty { get; } = VisualProperty.Add(typeof(ListBox), nameof(IntegralHeight), VisualPropertyInvalidateModes.Measure, false);

    /// <summary>
    /// Selection mode. Changing validates current selection and triggers arrange invalidation. Defaults to <see cref="SelectionMode.Single"/>.
    /// </summary>
    public static VisualProperty SelectionModeProperty { get; } = VisualProperty.Add(typeof(ListBox), nameof(SelectionMode), VisualPropertyInvalidateModes.Arrange, SelectionMode.Single);

    /// <summary>
    /// Enables viewport UI virtualization so only visible items (plus a small buffer) are realized as visuals.
    /// Defaults to false for backward compatibility with code that inspects all <see cref="Visual.Children"/>.
    /// </summary>
    public static VisualProperty IsVirtualizingProperty { get; } = VisualProperty.Add(typeof(ListBox), nameof(IsVirtualizing), VisualPropertyInvalidateModes.Measure, false);

    /// <summary>
    /// Optional fixed item height (DIPs) used when <see cref="IsVirtualizing"/> is true.
    /// When <see cref="float.NaN"/> (default), the first item is measured once to determine the uniform row height.
    /// </summary>
    public static VisualProperty VirtualizingItemHeightProperty { get; } = VisualProperty.Add(typeof(ListBox), nameof(VirtualizingItemHeight), VisualPropertyInvalidateModes.Measure, float.NaN);

    private const int _virtualizationOverscan = 4;
    private readonly List<object?> _virtualItems = [];
    private readonly HashSet<int> _virtualSelectedIndices = [];
    private readonly Dictionary<int, ItemVisual> _realizedItems = [];
    private readonly Stack<ItemVisual> _recycledItems = new();
    private DataBinder? _activeVirtualBinder;
    private float _virtualItemHeight;
    private float _virtualMaxWidth;

    private CompositionColorBrush? _sharedItemBrush;
    private CompositionColorBrush? _sharedHoverBrush;
    private CompositionColorBrush? _sharedSelectedBrush;
    private D3DCOLORVALUE _sharedItemColor;
    private D3DCOLORVALUE _sharedHoverColor;
    private D3DCOLORVALUE _sharedSelectedColor;

    /// <summary>
    /// Raised when the selection set changes (after validation).
    /// </summary>
    public event EventHandler<EventArgs>? SelectionChanged;

    /// <summary>
    /// Raised after data-binding has rebuilt children.
    /// </summary>
    public event EventHandler<EventArgs>? DataBound;

    /// <summary>
    /// Raised for each item created/bound during data-binding.
    /// </summary>
    public event EventHandler<ValueEventArgs<ListBoxDataBindContext>>? ItemDataBound;

    /// <summary>
    /// Initializes a new <see cref="ListBox"/>. Focusable by default; centered alignment; pinned to top in a <see cref="Canvas"/>.
    /// </summary>
    public ListBox()
    {
        IsFocusable = true;
        RaiseOnSelectionChanged = true;
        VerticalAlignment = Alignment.Center; // by default we don't stretch to parent
        HorizontalAlignment = Alignment.Center;

        // make sure we show the beginning otherwise it will be centered vertically
        Canvas.SetTop(this, 0);
    }

    bool ISelectorVisual.RaiseOnSelectionChanged { get => RaiseOnSelectionChanged; set => RaiseOnSelectionChanged = value; }

    /// <summary>
    /// When true, <see cref="OnSelectionChanged()"/> raises <see cref="SelectionChanged"/> automatically.
    /// </summary>
    [Browsable(false)]
    public virtual bool RaiseOnSelectionChanged { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the user is allowed to deselect a currently selected item.
    /// Only applicable in single-select mode.
    /// </summary>
    [Browsable(false)]
    public virtual bool AllowUnselect { get; set; } = true;

    /// <summary>
    /// Gets or sets the selection mode (<see cref="SelectionMode.Single"/> or multi-select).
    /// </summary>
    [Category(CategoryBehavior)]
    public SelectionMode SelectionMode { get => (SelectionMode)GetPropertyValue(SelectionModeProperty)!; set => SetPropertyValue(SelectionModeProperty, value); }

    /// <summary>
    /// Gets or sets whether the arranged height snaps to an integral number of item heights.
    /// </summary>
    [Category(CategoryBehavior)]
    public bool IntegralHeight { get => (bool)GetPropertyValue(IntegralHeightProperty)!; set => SetPropertyValue(IntegralHeightProperty, value); }

    /// <summary>
    /// Gets or sets the data source. Can be any enumerable, array, or <see cref="DataSource"/>.
    /// Setting rebinds items.
    /// </summary>
    [Category(CategoryBehavior)]
    public object? DataSource { get => GetPropertyValue(DataSourceProperty); set => SetPropertyValue(DataSourceProperty, value); }

    /// <summary>
    /// Gets or sets the item member name to display/project during enumeration.
    /// </summary>
    [Category(CategoryBehavior)]
    public string? DataItemMember { get => (string?)GetPropertyValue(DataItemMemberProperty); set => SetPropertyValue(DataItemMemberProperty, value); }

    /// <summary>
    /// Gets or sets the format string applied to the projected value.
    /// </summary>
    [Category(CategoryBehavior)]
    public string? DataItemFormat { get => (string?)GetPropertyValue(DataItemFormatProperty); set => SetPropertyValue(DataItemFormatProperty, value); }

    /// <summary>
    /// Gets or sets the binder used for item creation/binding. When null, a <see cref="DataBinder"/> is created on demand.
    /// </summary>
    [Browsable(false)]
    public DataBinder? DataBinder { get => (DataBinder?)GetPropertyValue(DataBinderProperty); set => SetPropertyValue(DataBinderProperty, value); }

    /// <summary>
    /// Gets or sets whether viewport UI virtualization is enabled for large data sources.
    /// </summary>
    [Category(CategoryBehavior)]
    public bool IsVirtualizing { get => (bool)GetPropertyValue(IsVirtualizingProperty)!; set => SetPropertyValue(IsVirtualizingProperty, value); }

    /// <summary>
    /// Gets or sets an optional explicit uniform item height used when <see cref="IsVirtualizing"/> is true.
    /// </summary>
    [Category(CategoryLayout)]
    public float VirtualizingItemHeight { get => (float)GetPropertyValue(VirtualizingItemHeightProperty)!; set => SetPropertyValue(VirtualizingItemHeightProperty, value); }

    /// <summary>
    /// Gets the total number of logical items (works in both virtualized and non-virtualized modes).
    /// </summary>
    [Browsable(false)]
    public int ItemCount => IsVirtualizing ? _virtualItems.Count : Items.Count();

    /// <summary>
    /// Enumerates item visuals (excludes separator visuals).
    /// </summary>
    [Browsable(false)]
    public IEnumerable<ItemVisual> Items => Children.OfType<ItemVisual>();

    /// <summary>
    /// Enumerates selected item visuals.
    /// </summary>
    [Browsable(false)]
    public IEnumerable<ItemVisual> SelectedItems => Items.Where(v => v.IsSelected);

    /// <summary>
    /// Gets the first selected item or null.
    /// </summary>
    [Browsable(false)]
    public ItemVisual? SelectedItem => Items.FirstOrDefault(v => v.IsSelected);

    private CompositionColorBrush? GetSharedItemBrush()
    {
        var compositor = Compositor;
        if (compositor == null)
            return null;

        var color = GetWindowTheme().ListBoxItemColor;
        if (_sharedItemBrush == null || _sharedItemColor != color)
        {
            _sharedItemBrush?.Dispose();
            _sharedItemColor = color;
            _sharedItemBrush = compositor.CreateColorBrush(color.ToColor());
        }
        return _sharedItemBrush;
    }

    private CompositionColorBrush? GetSharedHoverBrush()
    {
        var compositor = Compositor;
        if (compositor == null)
            return null;

        var color = GetWindowTheme().ListBoxHoverColor;
        if (_sharedHoverBrush == null || _sharedHoverColor != color)
        {
            _sharedHoverBrush?.Dispose();
            _sharedHoverColor = color;
            _sharedHoverBrush = compositor.CreateColorBrush(color.ToColor());
        }
        return _sharedHoverBrush;
    }

    private CompositionColorBrush? GetSharedSelectedBrush()
    {
        var compositor = Compositor;
        if (compositor == null)
            return null;

        var color = GetWindowTheme().SelectedColor;
        if (_sharedSelectedBrush == null || _sharedSelectedColor != color)
        {
            _sharedSelectedBrush?.Dispose();
            _sharedSelectedColor = color;
            _sharedSelectedBrush = compositor.CreateColorBrush(color.ToColor());
        }
        return _sharedSelectedBrush;
    }

    private void DisposeSharedBrushes()
    {
        _sharedItemBrush?.Dispose();
        _sharedItemBrush = null;
        _sharedHoverBrush?.Dispose();
        _sharedHoverBrush = null;
        _sharedSelectedBrush?.Dispose();
        _sharedSelectedBrush = null;
    }

    /// <inheritdoc />
    protected override D2D_SIZE_F MeasureCore(D2D_SIZE_F constraint)
    {
        if (IsVirtualizing)
        {
            var count = _virtualItems.Count;
            if (count == 0)
                return base.MeasureCore(constraint);

            var explicitHeight = VirtualizingItemHeight;
            if (explicitHeight.IsSet() && explicitHeight > 0)
            {
                _virtualItemHeight = explicitHeight;
            }

            if (_virtualItemHeight <= 0 || _virtualMaxWidth <= 0)
            {
                var sample = GetOrRealizeVirtualItem(0);
                if (sample != null)
                {
                    sample.Measure(new D2D_SIZE_F(constraint.width, float.PositiveInfinity));
                    if (_virtualItemHeight <= 0)
                    {
                        _virtualItemHeight = Math.Max(1f, sample.DesiredSize.height);
                    }
                    _virtualMaxWidth = Math.Max(_virtualMaxWidth, sample.DesiredSize.width);
                }
            }

            var width = constraint.width.IsSet() ? Math.Max(_virtualMaxWidth, constraint.width) : _virtualMaxWidth;
            return new D2D_SIZE_F(width, count * Math.Max(1f, _virtualItemHeight));
        }

        var children = Children;
        var hasVisible = false;
        var childConstraint = new D2D_SIZE_F(constraint.width, float.PositiveInfinity);
        var maxChildDesiredWidth = 0f;
        var height = 0f;

        for (var i = 0; i < children.Count; i++)
        {
            var child = children[i];
            if (!child.IsVisible)
                continue;

            hasVisible = true;
            if (child.Parent == null)
                continue;

            child.Measure(childConstraint);
            var childDesiredSize = child.DesiredSize;

            if (maxChildDesiredWidth < childDesiredSize.width)
            {
                maxChildDesiredWidth = childDesiredSize.width;
            }

            height += childDesiredSize.height;
        }

        if (!hasVisible)
            return base.MeasureCore(constraint);

        return new D2D_SIZE_F(maxChildDesiredWidth, height);
    }

    /// <inheritdoc />
    protected override void ArrangeCore(D2D_RECT_F finalRect)
    {
        if (IsVirtualizing)
        {
            ArrangeVirtualItems(finalRect);
            return;
        }

        var children = Children;
        Visual? firstVisible = null;
        for (var i = 0; i < children.Count; i++)
        {
            if (children[i].IsVisible)
            {
                firstVisible = children[i];
                break;
            }
        }

        if (firstVisible == null)
        {
            base.ArrangeCore(finalRect);
            return;
        }

        if (IntegralHeight && firstVisible.DesiredSize.height > 0)
        {
            var mod = finalRect.Height % firstVisible.DesiredSize.height;
            if (mod != 0)
            {
                finalRect = new D2D_RECT_F(finalRect.left, finalRect.top, finalRect.right, finalRect.bottom - mod);
            }
        }

        var finalSize = finalRect.Size;
        var top = 0f;
        var width = finalSize.width;

        for (var i = 0; i < children.Count; i++)
        {
            var child = children[i];
            if (!child.IsVisible || child.Parent == null)
                continue;

            var h = child.DesiredSize.height;
            var bounds = D2D_RECT_F.Sized(0, top, width, h);
            child.Arrange(bounds);
            top += h;
        }
    }

    private void ArrangeVirtualItems(D2D_RECT_F finalRect)
    {
        var count = _virtualItems.Count;
        var itemHeight = _virtualItemHeight;
        if (count == 0 || itemHeight <= 0)
        {
            base.ArrangeCore(finalRect);
            return;
        }

        var viewTop = 0f;
        var viewHeight = finalRect.Height;
        if (Parent is Viewer viewer)
        {
            if (viewer._lastArrangeRect.HasValue)
            {
                viewTop = Math.Max(0f, -finalRect.top);
                viewHeight = viewer._lastArrangeRect.Value.Height;
            }
            else if (viewer.ArrangedRect.IsValid)
            {
                viewTop = Math.Max(0f, -finalRect.top);
                viewHeight = viewer.ArrangedRect.Height;
            }
        }

        var first = Math.Max(0, (int)(viewTop / itemHeight) - _virtualizationOverscan);
        var last = Math.Min(count - 1, (int)Math.Ceiling((viewTop + viewHeight) / itemHeight) + _virtualizationOverscan);

        // Recycle containers that scrolled out of the active viewport window
        List<int>? toRecycle = null;
        foreach (var kv in _realizedItems)
        {
            if (kv.Key < first || kv.Key > last)
            {
                toRecycle ??= [];
                toRecycle.Add(kv.Key);
            }
        }

        if (toRecycle != null)
        {
            for (var i = 0; i < toRecycle.Count; i++)
            {
                var idx = toRecycle[i];
                if (_realizedItems.TryGetValue(idx, out var container))
                {
                    _realizedItems.Remove(idx);
                    container.IsVisible = false;
                    _recycledItems.Push(container);
                }
            }
        }

        var width = finalRect.Width;
        var measureConstraint = new D2D_SIZE_F(width, float.PositiveInfinity);
        for (var idx = first; idx <= last; idx++)
        {
            var container = GetOrRealizeVirtualItem(idx);
            if (container == null)
                continue;

            if (container.DesiredSize.IsInvalid || container.DesiredSize.height != itemHeight)
            {
                container.Measure(measureConstraint);
            }
            container.Arrange(D2D_RECT_F.Sized(0, idx * itemHeight, width, itemHeight));
        }
    }

    private ItemVisual? GetOrRealizeVirtualItem(int index)
    {
        if (index < 0 || index >= _virtualItems.Count)
            return null;

        if (_realizedItems.TryGetValue(index, out var existing))
        {
            if (!existing.IsVisible)
            {
                existing.IsVisible = true;
            }
            return existing;
        }

        var binder = _activeVirtualBinder;
        if (binder == null)
            return null;

        var data = _virtualItems[index];
        var isLast = index == _virtualItems.Count - 1;
        var ctx = new ListBoxDataBindContext(this, data, index, isLast);

        ItemVisual? item;
        if (_recycledItems.Count > 0)
        {
            item = _recycledItems.Pop();
            item.Data = data;
            ctx.ItemVisual = item;
            ctx.DataVisual = item.Child;
            item.IsVisible = true;
            binder.DataItemVisualBinder?.Invoke(ctx);
            UpdateItemSelection(item, _virtualSelectedIndices.Contains(index));
            OnItemDataBound(this, new ValueEventArgs<ListBoxDataBindContext>(ctx));
        }
        else
        {
            binder.DataItemVisualCreator?.Invoke(ctx);
            if (ctx.DataVisual == null || binder.ItemVisualAdder == null)
                return null;

            binder.ItemVisualAdder(ctx);
            item = ctx.ItemVisual;
            if (item == null)
                return null;

            item.Children.Add(ctx.DataVisual);
            Children.Add(item);
            binder.DataItemVisualBinder?.Invoke(ctx);
            UpdateItemSelection(item, _virtualSelectedIndices.Contains(index));
            OnItemDataBound(this, new ValueEventArgs<ListBoxDataBindContext>(ctx));
        }

        _realizedItems[index] = item;
        return item;
    }

    /// <summary>
    /// Raises <see cref="DataBound"/>.
    /// </summary>
    protected virtual void OnDataBound(object? sender, EventArgs e) => DataBound?.Invoke(sender, e);

    /// <summary>
    /// Raises <see cref="ItemDataBound"/> for a newly created/bound item.
    /// </summary>
    protected virtual void OnItemDataBound(object sender, ValueEventArgs<ListBoxDataBindContext> e) => ItemDataBound?.Invoke(sender, e);

    /// <summary>
    /// Raises <see cref="SelectionChanged"/>.
    /// </summary>
    protected virtual void OnSelectionChanged(object? sender, EventArgs e) => SelectionChanged?.Invoke(sender, e);

    /// <summary>
    /// Validates selection then raises <see cref="SelectionChanged"/> if <see cref="RaiseOnSelectionChanged"/> is true.
    /// </summary>
    protected virtual void OnSelectionChanged()
    {
        ValidateSelection();

        if (RaiseOnSelectionChanged)
        {
            OnSelectionChanged(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Enforces <see cref="SelectionMode.Single"/> by clearing extra selected items if any.
    /// </summary>
    protected virtual void ValidateSelection()
    {
        if (SelectionMode == SelectionMode.Single)
        {
            var count = 0;
            var changed = false;
            foreach (var item in Items.ToArray())
            {
                if (item.IsSelected)
                {
                    count++;
                }

                if (count > 1)
                {
                    if (UpdateItemSelection(item, false))
                    {
                        changed = true;
                    }
                }
            }

            if (changed)
            {
                OnSelectionChanged();
            }
        }
    }

    /// <inheritdoc />
    protected override bool SetPropertyValue(BaseObjectProperty property, object? value, BaseObjectSetOptions? options = null)
    {
        if (!base.SetPropertyValue(property, value, options))
            return false;

        if (property == SelectionModeProperty)
        {
            ValidateSelection();
        }
        else if (property == DataSourceProperty || property == IsVirtualizingProperty)
        {
            BindDataSource();
        }
        return true;
    }

    /// <inheritdoc />
    protected override void OnAttachedToComposition(object? sender, EventArgs e)
    {
        base.OnAttachedToComposition(sender, e);
        BindDataSource();
        OnThemeDpiEvent(Window, ThemeDpiEventArgs.FromWindow(Window));
        Window!.ThemeDpiEvent += OnThemeDpiEvent;
    }

    private DataSource? _boundDataSource;
    private bool _ownsBoundDataSource;

    /// <inheritdoc />
    protected override void OnDetachingFromComposition(object? sender, EventArgs e)
    {
        UnbindDataSource();
        DisposeSharedBrushes();
        base.OnDetachingFromComposition(sender, e);
        Window!.ThemeDpiEvent -= OnThemeDpiEvent;
    }

    private void UnbindDataSource()
    {
        var bound = Interlocked.Exchange(ref _boundDataSource, null);
        var owns = _ownsBoundDataSource;
        _ownsBoundDataSource = false;
        if (bound != null)
        {
            bound.SourceChanged -= OnBoundDataSourceChanged;
            if (owns)
            {
                bound.Dispose();
            }
        }
    }

    private void OnBoundDataSourceChanged(object? sender, EventArgs e) => UpdateDataSourceItems();

    /// <summary>
    /// Called when theme DPI changes. Override to adjust item visuals. No action by default.
    /// </summary>
    /// <param name="sender">Event sender. Typically the window. Can be <see langword="null"/>.</param>
    /// <param name="e">Event args containing old and new DPI values. Cannot be <see langword="null"/>.</param>
    protected virtual void OnThemeDpiEvent(object? sender, ThemeDpiEventArgs e)
    {
        // do nothing by default
    }

    /// <summary>
    /// Returns the content visual for a mouse event hit by resolving the last <see cref="IOneChildParent"/> child.
    /// </summary>
    /// <param name="e">Mouse event args containing the visuals stack. Cannot be <see langword="null"/>.</param>    
    public virtual Visual? GetVisualForMouseEvent(MouseEventArgs e)
    {
        if (e == null)
            return null;

        return ((IOneChildParent?)e.VisualsStack.OfType<Visual>().LastOrDefault(v => IsChild(v) && v is IOneChildParent))?.Child;
    }

    /// <summary>
    /// Resolves an <see cref="ItemVisual"/> from either an <see cref="ItemVisual"/> instance or a data item.
    /// </summary>
    /// <param name="obj">Item visual or data item to resolve.</param>
    public virtual ItemVisual? GetItemVisual(object? obj)
    {
        if (obj is ItemVisual visual)
            return Items.FirstOrDefault(v => Equals(visual, v));

        return Items.FirstOrDefault(v => Equals(obj, v.Data));
    }

    /// <summary>
    /// Toggles selection for the specified item or data item.
    /// </summary>
    /// <param name="obj">Item visual or data item to toggle selection for.</param>
    public virtual void Toggle(object? obj) => Toggle(GetItemVisual(obj));
    private void Toggle(ItemVisual? obj)
    {
        if (obj == null)
            return;

        if (obj.IsSelected)
        {
            UnselectChild(obj);
        }
        else
        {
            SelectChild(obj);
        }
    }

    /// <summary>
    /// Unselects the specified item or data item.
    /// </summary>
    /// <param name="obj">Item visual or data item to unselect.</param>
    public virtual void Unselect(object? obj) => UnselectChild(GetItemVisual(obj));
    private void UnselectChild(ItemVisual? obj)
    {
        if (SelectionMode == SelectionMode.Single && !AllowUnselect)
            return;

        if (obj == null)
            return;

        if (UpdateItemSelection(obj, false) || !SelectedItems.Any())
        {
            OnSelectionChanged();
        }
    }

    /// <summary>
    /// Selects the specified item or data item.
    /// </summary>
    /// <param name="obj">Item visual or data item to select.</param>
    public virtual void Select(object? obj) => SelectChild(GetItemVisual(obj));
    private void SelectChild(ItemVisual? obj)
    {
        if (obj == null)
            return;

        if (SelectionMode == SelectionMode.Single)
        {
            foreach (var item in Items.ToArray())
            {
                UpdateItemSelection(item, item == obj);
            }
        }
        else
        {
            UpdateItemSelection(obj, true);
        }

        OnSelectionChanged();
    }

    /// <summary>
    /// Applies a selection state to an item visual and updates its brushes. When <paramref name="select"/> is null,
    /// only visual state (brush) is refreshed. Returns true when selection state changed.
    /// </summary>
    /// <param name="visual">The item visual to update. Cannot be <see langword="null"/>.</param>
    /// <param name="select">True to select, false to unselect, null to refresh visual state only.</param>
    public virtual bool UpdateItemSelection(ItemVisual visual, bool? select)
    {
        ExceptionExtensions.ThrowIfNull(visual, nameof(visual));

        var selected = visual.IsSelected;
        if (select.HasValue)
        {
            visual.IsSelected = select.Value;
        }

        if (visual.IsSelected)
        {
            visual.DoWhenAttachedToComposition(() =>
            {
                visual.RenderBrush = GetSharedSelectedBrush();
            });
        }
        else
        {
            visual.RenderBrush = GetSharedItemBrush();
        }

        if (IsVirtualizing)
        {
            foreach (var kv in _realizedItems)
            {
                if (ReferenceEquals(kv.Value, visual))
                {
                    if (visual.IsSelected)
                    {
                        _virtualSelectedIndices.Add(kv.Key);
                    }
                    else
                    {
                        _virtualSelectedIndices.Remove(kv.Key);
                    }
                    break;
                }
            }
        }

        return selected != visual.IsSelected;
    }

    /// <summary>
    /// Selects a set of visuals. Raises <see cref="SelectionChanged"/> once if any change occurred.
    /// </summary>
    /// <param name="visuals">The visuals to select. Null or empty values are ignored.</param>
    public virtual void Select(IEnumerable<ItemVisual> visuals)
    {
        if (visuals == null)
            return;

        var changed = false;
        var mode = SelectionMode;
        if (mode == SelectionMode.Single)
        {
            var first = visuals.FirstOrDefault(v => v != null && IsChild(v));
            if (first != null)
            {
                foreach (var item in Items.ToArray())
                {
                    if (UpdateItemSelection(item, item == first))
                    {
                        changed = true;
                    }
                }
            }
        }
        else
        {
            foreach (var visual in visuals)
            {
                if (visual == null || !IsChild(visual))
                    continue;

                if (UpdateItemSelection(visual, true))
                {
                    changed = true;
                }
            }
        }

        if (changed)
        {
            OnSelectionChanged();
        }
    }

    /// <summary>
    /// Unselects a set of visuals. Raises <see cref="SelectionChanged"/> once if any change occurred.
    /// </summary>
    /// <param name="visuals"> The visuals to unselect. Null or empty values are ignored.</param>
    public virtual void Unselect(IEnumerable<ItemVisual> visuals)
    {
        if (visuals == null)
            return;

        var changed = false;
        foreach (var visual in visuals)
        {
            if (visual == null || !IsChild(visual))
                continue;

            if (UpdateItemSelection(visual, false))
            {
                changed = true;
            }
        }

        if (changed)
        {
            OnSelectionChanged();
        }
    }

    /// <summary>
    /// Selects all items. In single-select mode, only the first item is selected.
    /// </summary>
    public virtual void SelectAll()
    {
        var changed = false;
        var mode = SelectionMode;
        foreach (var item in Items)
        {
            if (UpdateItemSelection(item, true))
            {
                changed = true;
            }
            if (mode == SelectionMode.Single)
                break;
        }

        if (changed)
        {
            OnSelectionChanged();
        }
    }

    /// <summary>
    /// Unselects all items.
    /// </summary>
    public virtual void UnselectAll()
    {
        var changed = false;
        foreach (var item in Items)
        {
            if (UpdateItemSelection(item, false))
            {
                changed = true;
            }
        }

        if (changed)
        {
            OnSelectionChanged();
        }
    }

    /// <summary>
    /// Ensures the specified item (or its data) is scrolled into the viewable area of a parent <see cref="ScrollViewer"/>.
    /// </summary>
    /// <param name="obj">Item visual or data item to scroll into view.</param>
    /// <returns>True if a parent <see cref="ScrollViewer"/> was found; otherwise, false.</returns>
    public virtual bool ScrollIntoView(object obj)
    {
        if (Parent?.Parent is not ScrollViewer sv)
            return false;

        if (IsVirtualizing && _virtualItemHeight > 0)
        {
            var index = obj is ItemVisual iv ? _virtualItems.IndexOf(iv.Data) : _virtualItems.IndexOf(obj);
            if (index < 0)
                return false;

            if (sv.ArrangedRect.IsValid)
            {
                sv.VerticalOffset = Math.Max(0f, (index + 1) * _virtualItemHeight + Margin.top - sv.ArrangedRect.Height);
            }
            else
            {
                sv.Arranged += onArrangedVirtual;
            }

            void onArrangedVirtual(object? sender, EventArgs e)
            {
                sv.Arranged -= onArrangedVirtual;
                ScrollIntoView(obj);
            }
            return true;
        }

        var visual = GetItemVisual(obj);
        if (visual == null)
            return false;

        if (sv.ArrangedRect.IsValid)
        {
            sv.VerticalOffset = visual.ArrangedRect.bottom + Margin.top - sv.ArrangedRect.Height;
            sv.HorizontalOffset = visual.ArrangedRect.right + Margin.left - sv.ArrangedRect.Width;
        }
        else
        {
            sv.Arranged += onArranged;
        }

        void onArranged(object? sender, EventArgs e)
        {
            sv.Arranged -= onArranged;
            ScrollIntoView(visual);
        }
        return true;
    }

    void IDataSourceVisual.BindDataSource() => BindDataSource();

    /// <summary>
    /// Binds the data source to the visual elements of the control, creating and configuring item visuals based on the
    /// data source and binding logic.
    /// </summary>
    protected virtual void BindDataSource()
    {
        UnbindDataSource();

        var ds = DataSource;
        if (ds == null)
        {
            UpdateDataSourceItems();
            return;
        }

        if (ds is DataSource existingSource)
        {
            _boundDataSource = existingSource;
            _ownsBoundDataSource = false;
        }
        else
        {
            _boundDataSource = new DataSource(ds);
            _ownsBoundDataSource = true;
        }
        _boundDataSource.SourceChanged += OnBoundDataSourceChanged;
        UpdateDataSourceItems();
    }

    private void UpdateDataSourceItems()
    {
        if (Compositor == null)
            return;

        var ds = DataSource;
        var source = _boundDataSource;
        var selected = SelectedItems.Select(i => i.Data).ToArray();
        _virtualItems.Clear();
        _virtualSelectedIndices.Clear();
        _realizedItems.Clear();
        _recycledItems.Clear();
        _virtualItemHeight = 0f;
        _virtualMaxWidth = 0f;
        _activeVirtualBinder = null;
        Children.Clear();
        if (ds != null && source != null)
        {
            var binder = DataBinder ?? new DataBinder();
            binder.ItemVisualAdder ??= AddItemVisual;
            binder.DataItemVisualCreator ??= CreateDataItemVisual;
            binder.DataItemVisualBinder ??= BindDataItemVisual;
            var lbdb = binder as ListBoxDataBinder;
            lbdb?.SeparatorVisualCreator ??= CreateSeparatorVisual;

            var options = new DataSourceEnumerateOptions { Member = DataItemMember, Format = DataItemFormat };
            if (IsVirtualizing)
            {
                _activeVirtualBinder = binder;
                foreach (var data in source.Enumerate(options))
                {
                    var idx = _virtualItems.Count;
                    _virtualItems.Add(data);
                    if (data is ISelectable selectable && selectable.IsSelected)
                    {
                        _virtualSelectedIndices.Add(idx);
                    }
                }
                Invalidate(VisualPropertyInvalidateModes.Measure);
            }
            else
            {
                object? last = null;
                var lastSet = false;
                foreach (var data in source.Enumerate(options))
                {
                    if (lastSet)
                    {
                        bindItem(last, false);
                    }
                    last = data;
                    lastSet = true;
                }

                if (lastSet)
                {
                    bindItem(last, true);
                }
            }

            void bindItem(object? data, bool isLast)
            {
                var ctx = new ListBoxDataBindContext(this, data, Children.Count, isLast);
                binder.DataItemVisualCreator(ctx);
                if (ctx.DataVisual != null && binder.ItemVisualAdder != null)
                {
                    binder.ItemVisualAdder(ctx);
                    var item = ctx.ItemVisual;
                    if (item != null)
                    {
                        item.Children.Add(ctx.DataVisual!);
                        Children.Add(item);
                        binder.DataItemVisualBinder(ctx);
                        UpdateItemSelection(item, null);

                        OnItemDataBound(this, new ValueEventArgs<ListBoxDataBindContext>(ctx));

                        if (!isLast && lbdb != null && lbdb.SeparatorVisualCreator != null)
                        {
                            lbdb.SeparatorVisualCreator(ctx);
                            if (ctx.SeparatorVisual != null)
                            {
                                Children.Add(ctx.SeparatorVisual);
                            }
                        }
                    }
                }
            }
        }

        if (!selected.SequenceEqual(SelectedItems.Select(i => i.Data)))
        {
            OnSelectionChanged();
        }

        OnDataBound(this, EventArgs.Empty);
    }

    /// <summary>
    /// Binds the data item visual representation to the specified data binding context.
    /// </summary>
    /// <param name="context">The data binding context that provides the visual element and associated data. Cannot be <see langword="null"/>.</param>
    public virtual void BindDataItemVisual(DataBindContext context)
    {
        ExceptionExtensions.ThrowIfNull(context, nameof(context));
        if (context.DataVisual is not TextBox tb)
            return;

        tb.Text = context.GetDisplayName();
    }

    /// <summary>
    /// Default creator: creates a focusable <see cref="TextBox"/> for data display.
    /// </summary>
    /// <param name="context">The data binding context for the item visual being created. Cannot be <see langword="null"/>.</param>
    public virtual void CreateDataItemVisual(DataBindContext context)
    {
        ExceptionExtensions.ThrowIfNull(context, nameof(context));
        var visual = new TextBox { IsEnabled = false, IsFocusable = true };
        context.DataVisual = visual;
    }

    /// <summary>
    /// Default separator creator: no-op. Override in <see cref="ListBoxDataBinder"/> scenarios to add separators.
    /// </summary>
    /// <param name="context">The data binding context for the separator visual being created. Cannot be <see langword="null"/>.</param>
    public virtual void CreateSeparatorVisual(DataBindContext context)
    {
        ExceptionExtensions.ThrowIfNull(context, nameof(context));
        return;
    }

    /// <summary>
    /// Creates a new instance of an <see cref="ItemVisual"/> to represent an item.
    /// </summary>
    /// <returns>A new instance of <see cref="ItemVisual"/> representing the item.</returns>
    protected virtual ItemVisual CreateItemVisual() => new();

    /// <summary>
    /// Adds a new visual representation of an item to the control, binding it to the provided data context.
    /// </summary>
    /// <param name="context">The data binding context that provides the data and receives the created visual item. Cannot be <see
    /// langword="null"/>.</param>
    public virtual void AddItemVisual(DataBindContext context)
    {
        ExceptionExtensions.ThrowIfNull(context, nameof(context));
        var item = CreateItemVisual();
        if (item == null)
            return;

#if DEBUG
        item.Name ??= nameof(ItemVisual) + string.Format(" '{0}'", context.Data);
#endif

        item.ReceivesInputEvenWithModalShown = ReceivesInputEvenWithModalShown;
        item.DataBinder = DataBinder;
        item.ColorAnimationDuration = GetWindowTheme().SelectionBrushAnimationDuration;
        item.RenderBrush = GetSharedItemBrush();

        item.IsSelectedChanged += OnItemIsSelectedChanged;
        item.MouseOverChanged += OnItemMouseOverChanged;
        item.Data = context.Data;

        var mode = SelectionMode;
        if (context.Data is ISelectable selectable && selectable.IsSelected)
        {
            if (UpdateItemSelection(item, true))
            {
                OnSelectionChanged();
            }
        }
        context.ItemVisual = item;
    }

    private void OnItemMouseOverChanged(object? sender, ValueEventArgs<bool> e)
    {
        if (sender is ItemVisual item)
        {
            item.HoverRenderBrush = item.IsSelected || !IsEnabled ? null : GetSharedHoverBrush();
        }
    }

    /// <summary>
    /// Syncs selection when the item container selection state changes.
    /// </summary>
    protected virtual void OnItemIsSelectedChanged(object? sender, ValueEventArgs<bool> e)
    {
        if (e.Value)
        {
            Select(sender);
        }
        else
        {
            Unselect(sender);
        }
    }

    private int GetFocusedIndex() => Children.IndexOf(c => c.IsFocusedOrAnyChildrenFocused);

    /// <inheritdoc/>
    protected override void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (!IsEnabled)
            return;

        if (Children.Count > 0)
        {
            Visual? newChild = null;
            int index;
            switch (e.Key)
            {
                case VIRTUAL_KEY.VK_DOWN:
                    index = GetFocusedIndex();
                    if (index < 0)
                    {
                        newChild = Children[0];
                    }
                    else
                    {
                        if ((index + 1) < Children.Count)
                        {
                            newChild = Children[index + 1];
                        }
                        else
                        {
                            newChild = Children[0];
                        }
                    }
                    e.Handled = true;
                    break;

                case VIRTUAL_KEY.VK_UP:
                    index = GetFocusedIndex();
                    if (index < 0)
                    {
                        newChild = Children[0];
                    }
                    else
                    {
                        if ((index - 1) >= 0)
                        {
                            newChild = Children[index - 1];
                        }
                        else
                        {
#if NETFRAMEWORK
                            newChild = Children[Children.Count - 1];
#else
                            newChild = Children[^1];
#endif
                        }
                    }
                    e.Handled = true;
                    break;

                case VIRTUAL_KEY.VK_HOME:
                    newChild = Children[0];
                    e.Handled = true;
                    break;

                case VIRTUAL_KEY.VK_END:
#if NETFRAMEWORK
                    newChild = Children[Children.Count - 1];
#else
                    newChild = Children[^1];
#endif
                    e.Handled = true;
                    break;

                case VIRTUAL_KEY.VK_SPACE:
                    index = GetFocusedIndex();
                    if (index >= 0)
                    {
                        Toggle(Children[index] as ItemVisual);
                    }
                    e.Handled = true;
                    break;
            }

            if (newChild != null)
            {
                newChild.Focus();
                ScrollIntoView(newChild);
                if (SelectionMode == SelectionMode.Single && newChild is ItemVisual itemVisual)
                {
                    SelectChild(itemVisual);
                }
            }
        }
        base.OnKeyDown(sender, e);
    }
}
