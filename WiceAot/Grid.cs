namespace Wice;

/// <summary>
/// A flexible grid panel that arranges child <see cref="Visual"/>s in rows and columns.
/// Supports Auto, Fixed, and Star sizing for both rows and columns and honors child alignments,
/// spans, and explicit size constraints during measure and arrange passes.
/// </summary>
public partial class Grid : Visual
{
    /// <summary>
    /// Attached property that sets the target row (zero-based) for a child in the grid.
    /// </summary>
    public static VisualProperty RowProperty { get; } = VisualProperty.Add(typeof(Grid), "Row", VisualPropertyInvalidateModes.Measure, 0, convert: ValidateRowCol);

    /// <summary>
    /// Attached property that sets the target column (zero-based) for a child in the grid.
    /// </summary>
    public static VisualProperty ColumnProperty { get; } = VisualProperty.Add(typeof(Grid), "Column", VisualPropertyInvalidateModes.Measure, 0, convert: ValidateRowCol);

    /// <summary>
    /// Attached property that sets the number of rows a child spans. Minimum is 1. <see cref="int.MaxValue"/> means "to the end".
    /// </summary>
    public static VisualProperty RowSpanProperty { get; } = VisualProperty.Add(typeof(Grid), "RowSpan", VisualPropertyInvalidateModes.Measure, 1, convert: ValidateSpan);

    /// <summary>
    /// Attached property that sets the number of columns a child spans. Minimum is 1. <see cref="int.MaxValue"/> means "to the end".
    /// </summary>
    public static VisualProperty ColumnSpanProperty { get; } = VisualProperty.Add(typeof(Grid), "ColumnSpan", VisualPropertyInvalidateModes.Measure, 1, convert: ValidateSpan);

    private static object? ValidateRowCol(BaseObject obj, object? value)
    {
        var i = (int)value!;
        if (i < 0)
            throw new ArgumentOutOfRangeException(nameof(value));

        return i;
    }

    private static object? ValidateSpan(BaseObject obj, object? value)
    {
        var i = (int)value!;
        if (i <= 0)
            throw new ArgumentOutOfRangeException(nameof(value));

        return i;
    }

    private Dictionary<GridDimension, List<Visual>>? _childrenByDimensions;

    /// <summary>
    /// Initializes a grid with a single auto row and a single auto column.
    /// </summary>
    public Grid()
    {
        Rows = new RowCollection(this)
        {
            new GridRow()
        };

        Columns = new ColumnCollection(this)
        {
            new GridColumn()
        };
    }

    /// <summary>
    /// Gets the collection of row definitions for this grid.
    /// </summary>
    [Category(CategoryLayout)]
    public BaseObjectCollection<GridRow> Rows { get; }

    /// <summary>
    /// Gets the collection of column definitions for this grid.
    /// </summary>
    [Category(CategoryLayout)]
    public BaseObjectCollection<GridColumn> Columns { get; }

    private sealed partial class RowCollection(Grid grid) : BaseObjectCollection<GridRow>
    {
        private readonly Grid _grid = grid;

        protected override void ProtectedRemoveAt(int index)
        {
            foreach (var child in _grid.Children)
            {
                var childIndex = GetRow(child);
                // note we keep current children in the old row with their row index
                if (childIndex > index)
                {
                    SetRow(child, childIndex - 1);
                }
            }

            var item = this[index];
            base.ProtectedRemoveAt(index);
            item.Parent = null;
            if (Count == 0)
            {
                Add(new GridRow());
            }
            _grid.Invalidate(VisualPropertyInvalidateModes.Measure);
        }

        protected override void ProtectedAdd(GridRow item, bool checkMaxChildrenCount)
        {
            base.ProtectedAdd(item, checkMaxChildrenCount);
            item.Parent = _grid;
            _grid.Invalidate(VisualPropertyInvalidateModes.Measure);
        }

        protected override void ProtectedInsert(int index, GridRow item)
        {
            base.ProtectedInsert(index, item);
            item.Parent = _grid;
            foreach (var child in _grid.Children)
            {
                var childIndex = GetRow(child);
                if (childIndex >= index)
                {
                    SetRow(child, childIndex + 1);
                }
            }
            _grid.Invalidate(VisualPropertyInvalidateModes.Measure);
        }
    }

    private sealed partial class ColumnCollection(Grid grid) : BaseObjectCollection<GridColumn>
    {
        private readonly Grid _grid = grid;

        protected override void ProtectedRemoveAt(int index)
        {
            foreach (var child in _grid.Children)
            {
                var childIndex = GetColumn(child);
                // note we keep current children in the old col with their col index
                if (childIndex > index)
                {
                    SetColumn(child, childIndex - 1);
                }
            }

            var item = this[index];
            base.ProtectedRemoveAt(index);
            item.Parent = null;
            if (Count == 0)
            {
                Add(new GridColumn());
            }
            _grid.Invalidate(VisualPropertyInvalidateModes.Measure);
        }

        protected override void ProtectedAdd(GridColumn item, bool checkMaxChildrenCount)
        {
            base.ProtectedAdd(item, checkMaxChildrenCount);
            item.Parent = _grid;
            _grid.Invalidate(VisualPropertyInvalidateModes.Measure);
        }

        protected override void ProtectedInsert(int index, GridColumn item)
        {
            base.ProtectedInsert(index, item);
            item.Parent = _grid;
            foreach (var child in _grid.Children)
            {
                var childIndex = GetColumn(child);
                if (childIndex >= index)
                {
                    SetColumn(child, childIndex + 1);
                }
            }
            _grid.Invalidate(VisualPropertyInvalidateModes.Measure);
        }
    }

    /// <summary>
    /// Enumerates child visuals that occupy an optional column and/or row.
    /// </summary>
    /// <param name="columnIndex">Optional column index filter.</param>
    /// <param name="rowIndex">Optional row index filter.</param>
    /// <returns>Children placed at the specified coordinates.</returns>
    public IEnumerable<Visual> GetCells(int? columnIndex = null, int? rowIndex = null)
    {
        foreach (var child in Children)
        {
            if (columnIndex.HasValue)
            {
                var col = GetColumn(child);
                if (col != columnIndex.Value)
                    continue;
            }

            if (rowIndex.HasValue)
            {
                var row = GetRow(child);
                if (row != rowIndex.Value)
                    continue;
            }

            yield return child;
        }
    }

    /// <summary>
    /// Sets the column index for a child.
    /// </summary>
    /// <param name="properties">The child.</param>
    /// <param name="columnIndex">Zero-based column index (must be non-negative).</param>
    public static void SetColumn(IPropertyOwner properties, int columnIndex)
    {
        ExceptionExtensions.ThrowIfNull(properties, nameof(properties));
        if (columnIndex < 0)
            throw new ArgumentException(null, nameof(columnIndex));

        properties.SetPropertyValue(ColumnProperty, columnIndex);
    }

    /// <summary>
    /// Gets the effective column index for a child (clamped to non-negative).
    /// </summary>
    public static int GetColumn(IPropertyOwner properties)
    {
        ExceptionExtensions.ThrowIfNull(properties, nameof(properties));
        return Math.Max(0, (int)properties.GetPropertyValue(ColumnProperty)!);
    }

    /// <summary>
    /// Sets the column span for a child. Use <see cref="int.MaxValue"/> to span to the end.
    /// </summary>
    public static void SetColumnSpan(IPropertyOwner properties, int span)
    {
        ExceptionExtensions.ThrowIfNull(properties, nameof(properties));
        if (span < 1)
            throw new ArgumentException(null, nameof(span));

        // int.MaxValue means always stick to the number of columns even if it changes
        properties.SetPropertyValue(ColumnSpanProperty, span);
    }

    /// <summary>
    /// Gets the effective column span for a child (at least 1).
    /// </summary>
    public static int GetColumnSpan(IPropertyOwner properties)
    {
        ExceptionExtensions.ThrowIfNull(properties, nameof(properties));
        return Math.Max(1, (int)properties.GetPropertyValue(ColumnSpanProperty)!);
    }

    /// <summary>
    /// Sets the row span for a child. Use <see cref="int.MaxValue"/> to span to the end.
    /// </summary>
    public static void SetRowSpan(IPropertyOwner properties, int span)
    {
        ExceptionExtensions.ThrowIfNull(properties, nameof(properties));
        if (span < 1)
            throw new ArgumentException(null, nameof(span));

        // int.MaxValue means always stick to the number of rows even if it changes
        properties.SetPropertyValue(RowSpanProperty, span);
    }

    /// <summary>
    /// Gets the effective row span for a child (at least 1).
    /// </summary>
    public static int GetRowSpan(IPropertyOwner properties)
    {
        ExceptionExtensions.ThrowIfNull(properties, nameof(properties));
        return Math.Max(1, (int)properties.GetPropertyValue(RowSpanProperty)!);
    }

    /// <summary>
    /// Sets the row index for a child.
    /// </summary>
    /// <param name="properties">The child.</param>
    /// <param name="rowIndex">Zero-based row index (must be non-negative).</param>
    public static void SetRow(IPropertyOwner properties, int rowIndex)
    {
        ExceptionExtensions.ThrowIfNull(properties, nameof(properties));
        if (rowIndex < 0)
            throw new ArgumentException(null, nameof(rowIndex));

        properties.SetPropertyValue(RowProperty, rowIndex);
    }

    /// <summary>
    /// Gets the effective row index for a child (clamped to non-negative).
    /// </summary>
    public static int GetRow(IPropertyOwner properties)
    {
        ExceptionExtensions.ThrowIfNull(properties, nameof(properties));
        return Math.Max(0, (int)properties.GetPropertyValue(RowProperty)!);
    }

    /// <inheritdoc/>
    protected override D2D_SIZE_F MeasureCore(D2D_SIZE_F constraint)
    {
        var totalColStars = 0f;
        var totalDefinedColSize = 0f;
        for (var i = 0; i < Columns.Count; i++)
        {
            var col = Columns[i];
            col.FinalStartPosition = null;
            col.DesiredSize = null;
            if (col.HasStarSize)
            {
                totalColStars += col.Stars;
            }
            else if (col.HasDefinedSize)
            {
                totalDefinedColSize += col.Size;
            }
        }

        var totalRowStars = 0f;
        var totalDefinedRowSize = 0f;
        for (var i = 0; i < Rows.Count; i++)
        {
            var row = Rows[i];
            row.FinalStartPosition = null;
            row.DesiredSize = null;
            if (row.HasStarSize)
            {
                totalRowStars += row.Stars;
            }
            else if (row.HasDefinedSize)
            {
                totalDefinedRowSize += row.Size;
            }
        }

        _childrenByDimensions = [];
        var spannedCols = new List<(GridDimension[] dimensions, float size)>();
        var spannedRows = new List<(GridDimension[] dimensions, float size)>();

        // measure children & build dic dim => children
        var children = Children;
        for (var i = 0; i < children.Count; i++)
        {
            var child = children[i];
            if (!child.IsVisible || child.Parent == null)
                continue;

            var gs = GridSet.Get(this, child);

            for (var c = gs.ColIndex; c <= gs.LastColIndex; c++)
            {
                var col = Columns[c];
                if (!_childrenByDimensions.TryGetValue(col, out var list))
                {
                    list = [];
                    _childrenByDimensions.Add(col, list);
                }
                list.Add(child);
            }

            for (var r = gs.RowIndex; r <= gs.LastRowIndex; r++)
            {
                var row = Rows[r];
                if (!_childrenByDimensions.TryGetValue(row, out var list))
                {
                    list = [];
                    _childrenByDimensions.Add(row, list);
                }
                list.Add(child);
            }

            var cw = gs.GetDefinedColSize(this);
            var ch = gs.GetDefinedRowSize(this);
            var childConstraint = new D2D_SIZE_F(cw ?? constraint.width, ch ?? constraint.height);

            if (!cw.HasValue && childConstraint.width.IsSet())
            {
                var outw = gs.GetOutDefinedColSize(this, totalDefinedColSize);
                if (outw > 0)
                {
                    childConstraint.width = Math.Max(0, childConstraint.width - outw);
                }
            }

            if (!ch.HasValue && childConstraint.height.IsSet())
            {
                var outh = gs.GetOutDefinedRowSize(this, totalDefinedRowSize);
                if (outh > 0)
                {
                    childConstraint.height = Math.Max(0, childConstraint.height - outh);
                }
            }

            var maxw = gs.GetMaxWidth(this, totalColStars, childConstraint.width);
            if (maxw.HasValue && maxw < childConstraint.width)
            {
                childConstraint.width = maxw.Value;
            }

            var maxh = gs.GetMaxHeight(this, totalRowStars, childConstraint.height);
            if (maxh.HasValue && maxh < childConstraint.height)
            {
                childConstraint.height = maxh.Value;
            }

            child.Measure(childConstraint);
            var childSize = child.DesiredSize;
            if (gs.ColSpan > 1)
            {
                spannedCols.Add(([.. gs.GetCols(this)], childSize.width));
            }
            else
            {
                foreach (var col in gs.GetCols(this).Where(d => d.HasAutoSize))
                {
                    if (!col.DesiredSize.HasValue)
                    {
                        col.DesiredSize = childSize.width;
                    }
                    else
                    {
                        col.DesiredSize = Math.Max(col.DesiredSize.Value, childSize.width);
                    }
                }
            }

            if (gs.RowSpan > 1)
            {
                spannedRows.Add(([.. gs.GetRows(this)], childSize.height));
            }
            else
            {
                foreach (var row in gs.GetRows(this).Where(d => d.HasAutoSize))
                {
                    if (!row.DesiredSize.HasValue)
                    {
                        row.DesiredSize = childSize.height;
                    }
                    else
                    {
                        row.DesiredSize = Math.Max(row.DesiredSize.Value, childSize.height);
                    }
                }
            }
        }

        foreach (var (dimensions, size) in spannedCols)
        {
            DistributeSpannedSize(dimensions, size);
        }

        foreach (var (dimensions, size) in spannedRows)
        {
            DistributeSpannedSize(dimensions, size);
        }

        // handle defined size cols/rows and finish others
        foreach (var col in Columns)
        {
            if (col.HasDefinedSize)
            {
                col.DesiredSize = col.Size;
            }
            else if (!col.DesiredSize.HasValue)
            {
                col.DesiredSize = 0;
            }
        }

        foreach (var row in Rows)
        {
            if (row.HasDefinedSize)
            {
                row.DesiredSize = row.Size;
            }
            else if (!row.DesiredSize.HasValue)
            {
                row.DesiredSize = 0;
            }
        }

        MeasureStarDimensions(constraint);

        // all dimensions with auto size that only contains float.NaN did take the maximum size which has the effect of artificially make the desired size too big!
        // reduce them now.
        var maxSizedCols = new List<GridColumn>();
        var othersSize = 0f;
        var stretch = HorizontalAlignment == Alignment.Stretch;
        foreach (var col in Columns)
        {
            if (stretch &&
                col.HasAutoSize &&
                _childrenByDimensions.TryGetValue(col, out var list) &&
                list.All(c => c.Width.IsNotSet()))
            {
                maxSizedCols.Add(col);
                continue;
            }

            othersSize += col.DesiredSize!.Value;
        }

        if (maxSizedCols.Count > 0)
        {
            var maxSize = Math.Max(0, constraint.width - othersSize) / maxSizedCols.Count;
            if (maxSize.IsSet())
            {
                foreach (var col in maxSizedCols)
                {
                    col.DesiredSize = maxSize;
                }
            }
        }

        var maxSizedRows = new List<GridRow>();
        othersSize = 0f;
        stretch = VerticalAlignment == Alignment.Stretch;
        foreach (var row in Rows)
        {
            if (stretch &&
                row.HasAutoSize &&
                _childrenByDimensions.TryGetValue(row, out var list) &&
                list.All(c => c.Height.IsNotSet()))
            {
                maxSizedRows.Add(row);
                continue;
            }

            othersSize += row.DesiredSize!.Value;
        }

        if (maxSizedRows.Count > 0)
        {
            var maxSize = Math.Max(0, constraint.height - othersSize) / maxSizedRows.Count;
            if (maxSize.IsSet())
            {
                foreach (var row in maxSizedRows)
                {
                    row.DesiredSize = maxSize;
                }
            }
        }

        var width = Columns.Sum(d => d.DesiredSize!.Value);
        var height = Rows.Sum(d => d.DesiredSize!.Value);
        return new D2D_SIZE_F(width, height);
    }

#if !NETFRAMEWORK
    [MemberNotNull(nameof(_childrenByDimensions))]
#endif
    private void InitializeDimensionsChildren()
    {
        _childrenByDimensions = [];
        var children = Children;
        for (var i = 0; i < children.Count; i++)
        {
            var child = children[i];
            if (!child.IsVisible || child.Parent == null)
                continue;

            var gs = GridSet.Get(this, child);

            // build dic dim => children
            for (var c = gs.ColIndex; c <= gs.LastColIndex; c++)
            {
                var col = Columns[c];
                if (!_childrenByDimensions.TryGetValue(col, out var list))
                {
                    list = [];
                    _childrenByDimensions.Add(col, list);
                }
                list.Add(child);
            }

            for (var r = gs.RowIndex; r <= gs.LastRowIndex; r++)
            {
                var row = Rows[r];
                if (!_childrenByDimensions.TryGetValue(row, out var list))
                {
                    list = [];
                    _childrenByDimensions.Add(row, list);
                }
                list.Add(child);
            }
        }
    }

    private void MeasureStarDimensions(D2D_SIZE_F constraint)
    {
        if (_childrenByDimensions == null)
        {
            InitializeDimensionsChildren();
        }

        var padding = Padding;

        var colsStars = 0f;
        var starCols = new List<GridColumn>();
        foreach (var col in Columns.Where(d => d.HasStarSize))
        {
            colsStars += col.Stars;
            starCols.Add(col);
        }

        if (starCols.Count > 0)
        {
            if (Width.IsNotSet() && constraint.width.IsSet())
            {
                var left = Math.Max(0, constraint.width - Columns.Where(d => !d.HasStarSize).Sum(d => d.DesiredSize!.Value));
                var colSizeUnit = (left - padding.Width * Columns.Count) / colsStars;
                foreach (var col in starCols)
                {
                    col.DesiredSize = colSizeUnit * col.Stars;
                }
            }
            else
            {
                if (Width.IsSet())
                {
                    // if grid's width is set, we need a ratio to apply to all star cols
                    // first compute the size left from width - non star cols
                    var left = Math.Max(0, Width - Columns.Where(d => !d.HasStarSize).Sum(d => d.DesiredSize!.Value));
                    var totalStars = starCols.Sum(d => d.Stars);
                    foreach (var col in starCols)
                    {
                        col.DesiredSize = totalStars != 0 ? left * col.Stars / totalStars : 0;
                    }
                }
                else
                {
                    // find out the max per-star unit size across star cols and apply proportionally
                    var maxUnit = 0f;
                    foreach (var col in starCols)
                    {
                        if (!_childrenByDimensions.TryGetValue(col, out var list))
                            continue;

                        foreach (var child in list)
                        {
                            col.DesiredSize = Math.Max(col.DesiredSize!.Value, child.DesiredSize.width);
                        }

                        if (col.Stars > 0)
                        {
                            maxUnit = Math.Max(maxUnit, col.DesiredSize!.Value / col.Stars);
                        }
                    }

                    // we may have maxUnit = 0 here (ex: star cols w/o children)
                    foreach (var col in starCols)
                    {
                        col.DesiredSize = maxUnit * col.Stars;
                    }
                }
            }
        }

        var rowsStars = 0f;
        var starRows = new List<GridRow>();
        foreach (var row in Rows.Where(d => d.HasStarSize))
        {
            rowsStars += row.Stars;
            starRows.Add(row);
        }

        if (starRows.Count > 0)
        {
            if (Height.IsNotSet() && constraint.height.IsSet())
            {
                var left = Math.Max(0, constraint.height - Rows.Where(d => !d.HasStarSize).Sum(d => d.DesiredSize!.Value));
                var rowSizeUnit = (left - padding.Height * Rows.Count) / rowsStars;
                foreach (var row in starRows)
                {
                    row.DesiredSize = rowSizeUnit * row.Stars;
                }
            }
            else
            {
                if (Height.IsSet())
                {
                    // if grid's height is set, we need a ratio to apply to all star rows
                    // first compute the size left from height - non star rows
                    var left = Math.Max(0, Height - Rows.Where(d => !d.HasStarSize).Sum(d => d.DesiredSize!.Value));
                    var totalStars = starRows.Sum(d => d.Stars);
                    foreach (var row in starRows)
                    {
                        row.DesiredSize = totalStars != 0 ? left * row.Stars / totalStars : 0;
                    }
                }
                else
                {
                    // find out the max per-star unit size across all star rows so every star row fits its children
                    var maxUnit = 0f;
                    foreach (var row in starRows)
                    {
                        if (!_childrenByDimensions.TryGetValue(row, out var list))
                            continue;

                        foreach (var child in list)
                        {
                            row.DesiredSize = Math.Max(row.DesiredSize!.Value, child.DesiredSize.height);
                        }

                        if (row.Stars > 0)
                        {
                            maxUnit = Math.Max(maxUnit, row.DesiredSize!.Value / row.Stars);
                        }
                    }

                    // we may have maxUnit = 0 here (star rows w/o children)
                    foreach (var row in starRows)
                    {
                        row.DesiredSize = maxUnit * row.Stars;
                    }
                }
            }
        }
    }

    /// <inheritdoc/>
    protected override void ArrangeCore(D2D_RECT_F finalRect)
    {
        if (Rows.Any(r => !r.DesiredSize.HasValue) || Columns.Any(c => !c.DesiredSize.HasValue))
        {
            // TODO: this is suspect
            MeasureCore(_lastMeasureSize!.Value);
        }

        var finalSize = finalRect.Size;
        var padding = Padding;
        var position = 0f;

        // resize row/cols if needed
        // note this may change their DesiredSize
        MeasureStarDimensions(finalSize);

        foreach (var col in Columns)
        {
            position += padding.left;
            if (position > finalSize.width)
            {
                col.FinalStartPosition = null;
                // and for all next columns
            }
            else
            {
                col.FinalStartPosition = position;
                position += col.DesiredSize!.Value;
                position += padding.right;
            }
        }

        position = 0f;
        foreach (var row in Rows)
        {
            position += padding.top;
            if (position > finalSize.height)
            {
                row.FinalStartPosition = null;
                // and for all next rows
            }
            else
            {
                row.FinalStartPosition = position;
                position += row.DesiredSize!.Value;
                position += padding.bottom;
            }
        }

        var children = Children;
        for (var i = 0; i < children.Count; i++)
        {
            var child = children[i];
            if (!child.IsVisible || child.Parent == null)
                continue;

            var gs = GridSet.Get(this, child);

            // row & col visible?
            if (gs.Col!.FinalStartPosition.HasValue && gs.Row!.FinalStartPosition.HasValue)
            {
                var colsWidth = 0f;
                for (var c = gs.ColIndex; c <= gs.LastColIndex; c++)
                {
                    colsWidth += Columns[c].DesiredSize!.Value;
                }

                var rowsHeight = 0f;
                for (var r = gs.RowIndex; r <= gs.LastRowIndex; r++)
                {
                    rowsHeight += Rows[r].DesiredSize!.Value;
                }

                var finalWidth = Math.Min(child.DesiredSize.width, colsWidth);
                var finalHeight = Math.Min(child.DesiredSize.height, rowsHeight);

                var rect = D2D_RECT_F.Sized(gs.Col.FinalStartPosition.Value, gs.Row.FinalStartPosition.Value, finalWidth, finalHeight);
                rect.right = Math.Min(finalSize.width, rect.right);
                rect.bottom = Math.Min(finalSize.height, rect.bottom);

                var horizontalAlignment = child.HorizontalAlignment;
                // if width is set, don't use Stretch
                if (horizontalAlignment == Alignment.Stretch && child.Width.IsSet())
                {
                    horizontalAlignment = Alignment.Near;
                }

                var verticalAlignment = child.VerticalAlignment;
                // if height is set, don't use Stretch
                if (verticalAlignment == Alignment.Stretch && child.Height.IsSet())
                {
                    verticalAlignment = Alignment.Near;
                }

                var colSize = new D2D_SIZE_F(colsWidth, rowsHeight);
                rect = GetRect(colSize, horizontalAlignment, verticalAlignment, rect);

                // integralize child
                rect = D2D_RECT_F.Sized(rect.left.Floor(), rect.top.Floor(), rect.Width.Ceiling(), rect.Height.Ceiling());
                child.Arrange(rect);
            }
            else
            {
                child.Arrange(new D2D_RECT_F());
            }
        }

        _childrenByDimensions?.Clear();
        _childrenByDimensions = null;
    }

    private static D2D_RECT_F GetRect(D2D_SIZE_F parentSize, Alignment horizontalAlignment, Alignment verticalAlignment, D2D_RECT_F childRect)
    {
        switch (horizontalAlignment)
        {
            case Alignment.Center:
                childRect.left += (parentSize.width - childRect.Width) / 2;
                break;

            case Alignment.Far:
                childRect.left += parentSize.width - childRect.Width;
                break;

            case Alignment.Stretch:
                childRect.Width = parentSize.width;
                break;
        }

        switch (verticalAlignment)
        {
            case Alignment.Center:
                childRect.top += (parentSize.height - childRect.Height) / 2;
                break;

            case Alignment.Far:
                childRect.top += parentSize.height - childRect.Height;
                break;

            case Alignment.Stretch:
                childRect.Height = parentSize.height;
                break;
        }

        return childRect;
    }

    private GridColumn GetColumn(int index)
    {
        index = Math.Min(index, Columns.Count - 1);
        index = Math.Max(0, index);
        return Columns[index];
    }

    private static void DistributeSpannedSize(GridDimension[] dimensions, float size)
    {
        if (dimensions.Any(d => d.HasStarSize))
            return;

        var autos = dimensions.Where(d => d.HasAutoSize).ToArray();
        if (autos.Length == 0)
            return;

        var current = dimensions.Sum(d => d.HasDefinedSize ? d.Size : d.DesiredSize ?? 0);
        var share = Math.Max(0, size - current) / autos.Length;
        foreach (var dimension in autos)
        {
            dimension.DesiredSize = (dimension.DesiredSize ?? 0) + share;
        }
    }

    private GridRow GetRow(int index)
    {
        index = Math.Min(index, Rows.Count - 1);
        index = Math.Max(0, index);
        return Rows[index];
    }

    private struct GridSet
    {
        public int ColIndex;
        public int ColSpan;
        public int RowIndex;
        public int RowSpan;
        public readonly int LastColIndex => ColIndex + ColSpan - 1;
        public readonly int LastRowIndex => RowIndex + RowSpan - 1;
        public GridColumn? Col;
        public GridRow? Row;
        public GridColumn? LastCol;
        public GridRow? LastRow;

        public readonly float? GetMaxWidth(Grid grid, float totalColStars, float widthForStars)
        {
            var max = 0f;
            var totalStars = 0f;
            for (var i = ColIndex; i <= LastColIndex; i++)
            {
                var col = grid.Columns[i];
                if (col.HasAutoSize)
                    return null;

                if (col.HasStarSize)
                {
                    totalStars += col.Stars;
                }
                else if (col.HasDefinedSize)
                {
                    max += col.Size;
                }
            }

            if (totalStars > 0 && totalColStars != 0)
            {
                max += widthForStars * totalStars / totalColStars;
            }
            return max;
        }

        public readonly float? GetMaxHeight(Grid grid, float totalRowStars, float heightForStars)
        {
            var max = 0f;
            var totalStars = 0f;
            for (var i = RowIndex; i <= LastRowIndex; i++)
            {
                var row = grid.Rows[i];
                if (row.HasAutoSize)
                    return null;

                if (row.HasStarSize)
                {
                    totalStars += row.Stars;
                }
                else if (row.HasDefinedSize)
                {
                    max += row.Size;
                }
            }

            if (totalStars > 0 && totalRowStars != 0)
            {
                max += heightForStars * totalStars / totalRowStars;
            }
            return max;
        }

        public readonly float? GetDefinedColSize(Grid grid)
        {
            var sum = 0f;
            for (var i = ColIndex; i <= LastColIndex; i++)
            {
                var col = grid.Columns[i];
                if (!col.HasDefinedSize)
                    return null;

                sum += col.Size;
            }
            return sum;
        }

        public readonly float GetOutDefinedRowSize(Grid grid, float totalDefinedRowSize)
        {
            var inSum = 0f;
            for (var i = RowIndex; i <= LastRowIndex; i++)
            {
                var row = grid.Rows[i];
                if (row.HasDefinedSize)
                {
                    inSum += row.Size;
                }
            }
            return Math.Max(0, totalDefinedRowSize - inSum);
        }

        public readonly float GetOutDefinedColSize(Grid grid, float totalDefinedColSize)
        {
            var inSum = 0f;
            for (var i = ColIndex; i <= LastColIndex; i++)
            {
                var col = grid.Columns[i];
                if (col.HasDefinedSize)
                {
                    inSum += col.Size;
                }
            }
            return Math.Max(0, totalDefinedColSize - inSum);
        }

        public readonly float? GetDefinedRowSize(Grid grid)
        {
            var sum = 0f;
            for (var i = RowIndex; i <= LastRowIndex; i++)
            {
                var row = grid.Rows[i];
                if (!row.HasDefinedSize)
                    return null;

                sum += row.Size;
            }
            return sum;
        }

        public readonly IEnumerable<GridColumn> GetCols(Grid grid)
        {
            for (var i = ColIndex; i <= LastColIndex; i++)
            {
                yield return grid.Columns[i];
            }
        }

        public readonly IEnumerable<GridRow> GetRows(Grid grid)
        {
            for (var i = RowIndex; i <= LastRowIndex; i++)
            {
                yield return grid.Rows[i];
            }
        }

        public override readonly string ToString() => "C: " + ColIndex + (LastColIndex > ColIndex ? "-" + LastColIndex : null) + ",R: " + RowIndex + (LastRowIndex > RowIndex ? "-" + LastRowIndex : null);

        public static GridSet Get(Grid grid, Visual visual)
        {
            var colIndex = Math.Max(0, Math.Min(grid.Columns.Count - 1, GetColumn(visual)));
            var rowIndex = Math.Max(0, Math.Min(grid.Rows.Count - 1, GetRow(visual)));
            var colSpan = GetColumnSpan(visual);
            colSpan = colSpan == int.MaxValue
                ? Math.Max(1, grid.Columns.Count - colIndex)
                : Math.Max(1, Math.Min(grid.Columns.Count - colIndex, colSpan));
            var rowSpan = GetRowSpan(visual);
            rowSpan = rowSpan == int.MaxValue
                ? Math.Max(1, grid.Rows.Count - rowIndex)
                : Math.Max(1, Math.Min(grid.Rows.Count - rowIndex, rowSpan));

            var gs = new GridSet
            {
                ColIndex = colIndex,
                ColSpan = colSpan,
                RowIndex = rowIndex,
                RowSpan = rowSpan,
                Col = grid.GetColumn(colIndex),
                Row = grid.GetRow(rowIndex),
            };
            gs.LastCol = grid.GetColumn(gs.LastColIndex);
            gs.LastRow = grid.GetRow(gs.LastRowIndex);
            return gs;
        }
    }
}
