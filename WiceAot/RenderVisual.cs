namespace Wice;

/// <summary>
/// Base visual that renders into a Direct2D-backed <see cref="SpriteVisual"/> surface.
/// Adds background clearing, optional transparent fallback, and handles extremely large surfaces
/// by clamping the composition bitmap size and applying a device-context transform when needed.
/// </summary>
public abstract class RenderVisual : Visual
{
    /// <summary>
    /// Attached property that stores the background color filled in <see cref="RenderBackgroundCore(RenderContext)"/>.
    /// Changing this property invalidates the render pass.
    /// </summary>
    public static VisualProperty BackgroundColorProperty { get; } = VisualProperty.Add<D3DCOLORVALUE?>(typeof(RenderVisual), nameof(BackgroundColor), VisualPropertyInvalidateModes.Render);

    private float? _widthMaxed;
    private float? _heightMaxed;
    private bool _surfaceDirty = true;
    private CompositionSurfaceBrush? _ownedSurfaceBrush;
    private CompositionDrawingSurface? _ownedSurface;
    private Vector2 _lastSurfaceSize;
    private float? _lastWidthMaxed;
    private float? _lastHeightMaxed;
    private int _lastDeviceGeneration = -1;
    private bool _forceSurfaceRedraw;

    /// <summary>
    /// Gets a value indicating whether this visual renders into a Direct2D drawing surface
    /// rather than relying on <see cref="Visual.RenderBrushes"/> composition brushes.
    /// </summary>
    protected virtual bool UsesD2DSurface => true;

    /// <summary>
    /// Initializes a new instance of <see cref="RenderVisual"/>.
    /// </summary>
    protected RenderVisual()
    {
    }

    /// <summary>
    /// Optional Direct2D render rectangle to use when creating the drawing surface.
    /// Derived classes can override to restrict/expand the painted area.
    /// </summary>
    protected virtual RECT? Direct2DRenderRect => null;

    /// <summary>
    /// Gets a value indicating whether this visual should render during the pass.
    /// Derived classes can override to skip drawing under specific conditions.
    /// </summary>
    protected virtual bool ShouldRender => true;

    /// <summary>
    /// Gets a value indicating whether, in absence of a <see cref="BackgroundColor"/>, the background should be cleared to transparent.
    /// </summary>
    protected virtual bool FallbackToTransparentBackground => false;

    /// <summary>
    /// Gets a value indicating whether device-context rendering should snap to pixels.
    /// Provided for derived classes; not directly used here.
    /// </summary>
    protected virtual bool RenderSnapToPixels => true;

    /// <summary>
    /// Gets a value indicating whether to apply a translation transform on the D2D device context when the composition visual was clamped.
    /// </summary>
    protected virtual bool TransformMaxed => true;

    /// <summary>
    /// Gets the X translation used when the composition visual has been clamped due to exceeding maximum surface size.
    /// Non-null means clamping occurred and translation must be applied during rendering.
    /// </summary>
    protected float? CompositionWidthMaxed => _widthMaxed;

    /// <summary>
    /// Gets the Y translation used when the composition visual has been clamped due to exceeding maximum surface size.
    /// Non-null means clamping occurred and translation must be applied during rendering.
    /// </summary>
    protected float? CompositionHeightMaxed => _heightMaxed;

    /// <summary>
    /// Gets or sets the background color cleared at the start of the D2D draw pass.
    /// When set, the device context is cleared using this color in <see cref="RenderBackgroundCore(RenderContext)"/>.
    /// </summary>
    [Category(CategoryRender)]
    public D3DCOLORVALUE? BackgroundColor { get => (D3DCOLORVALUE?)GetPropertyValue(BackgroundColorProperty); set => SetPropertyValue(BackgroundColorProperty, value); }

    /// <summary>
    /// Gets the background color applied to ascendant elements in the rendering hierarchy.
    /// </summary>
    [Category(CategoryRender)]
    public D3DCOLORVALUE? AscendantsBackgroundColor => GetAscendantsBackgroundColor(this);

    private static D3DCOLORVALUE? GetAscendantsBackgroundColor(Visual? visual)
    {
        if (visual == null)
            return null;

        if (visual is RenderVisual rv && rv.BackgroundColor.HasValue)
            return rv.BackgroundColor.Value;

        if (visual.RenderBrush is CompositionColorBrush colorBrush)
            return colorBrush.Color.ToColor();

        if (visual.RenderBrush is CompositionEffectBrush effectBrush)
        {
            var color = AcrylicBrush.GetTintColor(effectBrush);
            if (color.HasValue)
                return color.Value;
        }

        return GetAscendantsBackgroundColor(visual.Parent);
    }

    /// <inheritdoc/>
    public override void Invalidate(VisualPropertyInvalidateModes modes, InvalidateReason? reason = null)
    {
        if (modes != VisualPropertyInvalidateModes.None)
        {
            _surfaceDirty = true;
        }
        base.Invalidate(modes, reason);
    }

    /// <inheritdoc/>
    protected override void OnAttachedToComposition(object? sender, EventArgs e)
    {
        _surfaceDirty = true;
        _ownedSurfaceBrush = null;
        _ownedSurface = null;
        _lastDeviceGeneration = -1;
        base.OnAttachedToComposition(sender, e);
    }

    /// <inheritdoc/>
    protected override void OnDetachingFromComposition(object? sender, EventArgs e)
    {
        DisposeOwnedSurfaceBrush();
        _surfaceDirty = true;
        _lastDeviceGeneration = -1;
        base.OnDetachingFromComposition(sender, e);
    }

    private void DisposeOwnedSurfaceBrush()
    {
        var brush = _ownedSurfaceBrush;
        var surface = _ownedSurface;
        _ownedSurfaceBrush = null;
        _ownedSurface = null;
        if (brush == null && surface == null)
            return;

        if (CompositionVisual is SpriteVisual sprite && ReferenceEquals(sprite.Brush, brush))
        {
            sprite.Brush = null;
        }
        surface?.Dispose();
        brush?.Dispose();
    }

    /// <inheritdoc/>
    protected override void RenderBrushes()
    {
        // When using a D2D drawing surface, do not overwrite sprite.Brush with RenderBrush/null,
        // otherwise EnsureDrawingSurface cannot reuse the existing CompositionDrawingSurface.
        if (UsesD2DSurface)
            return;

        DisposeOwnedSurfaceBrush();
        base.RenderBrushes();
    }

    /// <inheritdoc/>
    protected override bool SetPropertyValue(BaseObjectProperty property, object? value, BaseObjectSetOptions? options = null)
    {
        if (property == RenderBrushProperty)
        {
            var brush = (CompositionBrush)value!;
            if (CompositionObjectEqualityComparer.Default.Equals(brush, RenderBrush))
                return false;

            if (value != null)
            {
                if (value is not CompositionColorBrush colorBrush)
                    throw new NotSupportedException();

                BackgroundColor = colorBrush.Color.ToColor();
                if (!base.SetPropertyValue(property, value, options))
                    return false;

                _surfaceDirty = true;
                return true;
            } // else continue
        }

        if (!base.SetPropertyValue(property, value, options))
            return false;

        _surfaceDirty = true;
        return true;
    }

    internal override void InternalRender(bool forceSurfaceRedraw)
    {
        _forceSurfaceRedraw = forceSurfaceRedraw;
        try
        {
            base.InternalRender(forceSurfaceRedraw);
        }
        finally
        {
            _forceSurfaceRedraw = false;
        }
    }

    /// <inheritdoc/>
    protected override void Render()
    {
        _widthMaxed = null;
        _heightMaxed = null;

        base.Render();
        RenderD2DSurface(null, null);
    }

    /// <summary>
    /// Draws the content on a Direct2D surface associated with the underlying <see cref="SpriteVisual"/>.
    /// Applies an extra translation transform when the composition surface size is clamped.
    /// </summary>
    /// <param name="creationOptions">Optional surface creation options (e.g., pixel format).</param>
    /// <param name="rect">Optional drawing rectangle. If null, the full visual rect is used.</param>
    protected virtual void RenderD2DSurface(SurfaceCreationOptions? creationOptions = null, RECT? rect = null) => RenderD2DSurface(RenderCore, creationOptions, rect);

    /// <summary>
    /// Draws the content on a Direct2D surface associated with the underlying <see cref="SpriteVisual"/>.
    /// Applies an extra translation transform when the composition surface size is clamped.
    /// </summary>
    /// <param name="action">The action to perform on the render context. This should contain the actual drawing logic.</param>
    /// <param name="creationOptions">Optional surface creation options (e.g., pixel format).</param>
    /// <param name="rect">Optional drawing rectangle. If null, the full visual rect is used.</param>
    protected virtual void RenderD2DSurface(Action<RenderContext> action, SurfaceCreationOptions? creationOptions = null, RECT? rect = null)
    {
        ExceptionExtensions.ThrowIfNull(action, nameof(action));
        if (CompositionVisual is not SpriteVisual visual)
            return;

        if (!_lastCompositionVisible)
            return;

        if (SuspendedCompositionParts.HasFlag(CompositionUpdateParts.D2DSurface))
            return;

        var win = Window;
        if (win == null)
            return;

        var currentSize = SuspendedCompositionParts.HasFlag(CompositionUpdateParts.Size) ? visual.Size : _lastCompositionSize;
        var hasValidSurface = _ownedSurface != null && _ownedSurfaceBrush != null;
        var geometryOrDeviceChanged = !hasValidSurface
            || currentSize != _lastSurfaceSize
            || _widthMaxed != _lastWidthMaxed
            || _heightMaxed != _lastHeightMaxed
            || win._renderingDeviceGeneration != _lastDeviceGeneration;

        if (!_surfaceDirty && !_forceSurfaceRedraw && !rect.HasValue && !geometryOrDeviceChanged)
            return;

        if (!ShouldRender && !geometryOrDeviceChanged && !_forceSurfaceRedraw && !rect.HasValue)
            return;

        visual.DrawOnSurface(win.CompositionDevice, dc => RenderContext.WithRenderContext(dc, rc =>
        {
            var transform = dc.GetTransform();
            if (TransformMaxed && _widthMaxed.HasValue && _heightMaxed.HasValue)
            {
                dc.SetTransform(transform * D2D_MATRIX_3X2_F.Translation(_widthMaxed.Value, _heightMaxed.Value));
            }

            Parent?.BeforeRenderChildCore(rc, this);
            action(rc);
            Parent?.AfterRenderChildCore(rc, this);

            if (TransformMaxed && _widthMaxed.HasValue && _heightMaxed.HasValue)
            {
                dc.SetTransform(transform);
            }
        }, creationOptions, rect), creationOptions, rect);

        if (_ownedSurfaceBrush == null && visual.Brush is CompositionSurfaceBrush newSurfaceBrush && newSurfaceBrush.Surface is CompositionDrawingSurface newSurface)
        {
            _ownedSurfaceBrush = newSurfaceBrush;
            _ownedSurface = newSurface;
        }

        if (_ownedSurface != null)
        {
            _surfaceDirty = false;
            _lastSurfaceSize = currentSize;
            _lastWidthMaxed = _widthMaxed;
            _lastHeightMaxed = _heightMaxed;
            _lastDeviceGeneration = win._renderingDeviceGeneration;
        }
    }

    /// <summary>
    /// Core drawing routine for derived classes. Default behavior clears the background via <see cref="RenderBackgroundCore(RenderContext)"/>.
    /// </summary>
    /// <param name="context">The active render context for this draw call.</param>
    protected internal virtual void RenderCore(RenderContext context) => RenderBackgroundCore(context);

    /// <summary>
    /// Clears the device context to <see cref="BackgroundColor"/> if set; otherwise clears to transparent when
    /// <see cref="FallbackToTransparentBackground"/> is true. Does nothing if neither condition is met.
    /// </summary>
    /// <param name="context">The active render context.</param>
    protected virtual void RenderBackgroundCore(RenderContext context)
    {
        ExceptionExtensions.ThrowIfNull(context, nameof(context));
        if (context.DeviceContext == null)
            throw new InvalidOperationException();

        var bg = BackgroundColor;
        if (bg.HasValue)
        {
            context.DeviceContext.Clear(bg.Value);
        }
        else if (FallbackToTransparentBackground)
        {
            context.DeviceContext.Clear(D3DCOLORVALUE.Transparent);
        }
    }

    /// <summary>
    /// Marks the Direct2D drawing surface dirty so the next render pass redraws it.
    /// </summary>
    protected void MarkSurfaceDirty() => _surfaceDirty = true;

    /// <summary>
    /// Clamps the composition visual surface size when it exceeds backend limits or viewport bounds.
    /// </summary>
    /// <param name="size">The requested render size.</param>
    /// <param name="maxed">Set to <see langword="true"/> when either dimension was clamped.</param>
    /// <returns>The clamped composition surface size.</returns>
    protected virtual D2D_SIZE_F ClampCompositionSurfaceSize(D2D_SIZE_F size, out bool maxed)
    {
        // MaximumBitmapSize is 16384, remove 2 to stay below the internal DComp limit.
        var max = Window.MaximumBitmapSize - 2;
        maxed = false;
        if (size.width > max)
        {
            size.width = max;
            maxed = true;
        }

        if (size.height > max)
        {
            size.height = max;
            maxed = true;
        }

        return size;
    }

    /// <inheritdoc/>
    protected override void SetCompositionVisualSizeAndOffset(ContainerVisual visual)
    {
        ExceptionExtensions.ThrowIfNull(visual, nameof(visual));

        var rr = RelativeRenderRect;
        var size = ClampCompositionSurfaceSize(rr.Size, out var maxed);
        if (!SuspendedCompositionParts.HasFlag(CompositionUpdateParts.Size))
        {
            var vecSize = size.ToVector2();
            if (!_hasLastCompositionSize || _lastCompositionSize != vecSize)
            {
                visual.Size = vecSize;
                _lastCompositionSize = vecSize;
                _hasLastCompositionSize = true;
            }
        }

        if (!SuspendedCompositionParts.HasFlag(CompositionUpdateParts.Offset))
        {
            var offset = RenderOffset + new Vector3(rr.left, rr.top, 0);
            if (maxed)
            {
                // this must be handled by a D2D transform
                _widthMaxed = offset.X;
                _heightMaxed = offset.Y;

                if (!_hasLastCompositionOffset || _lastCompositionOffset != default)
                {
                    visual.Offset = new Vector3();
                    _lastCompositionOffset = default;
                    _hasLastCompositionOffset = true;
                }
            }
            else
            {
                _widthMaxed = null;
                _heightMaxed = null;

                if (!_hasLastCompositionOffset || _lastCompositionOffset != offset)
                {
                    visual.Offset = offset;
                    _lastCompositionOffset = offset;
                    _hasLastCompositionOffset = true;
                }
            }
        }
    }
}
