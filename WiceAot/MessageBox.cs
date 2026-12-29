namespace Wice;

/// <summary>
/// Simple modal message dialog built on top of <see cref="DialogBox"/>.
/// </summary>
public partial class MessageBox : DialogBox
{
    /// <summary>
    /// Holds an explicit message box result chosen by command buttons.
    /// When set, it takes precedence over the base <see cref="Dialog.Result"/> mapping.
    /// </summary>
    protected MESSAGEBOX_RESULT? MessageBoxResult { get; set; }

    /// <summary>
    /// Gets the effective message box result.
    /// </summary>
    public new MESSAGEBOX_RESULT Result
    {
        get
        {
            if (MessageBoxResult.HasValue)
                return MessageBoxResult.Value;

            if (base.Result == true)
                return MESSAGEBOX_RESULT.IDOK;

            if (base.Result == false)
                return MESSAGEBOX_RESULT.IDCANCEL;

            return 0;
        }
    }

    /// <inheritdoc/>
    protected override void OnAttachedToComposition(object? sender, EventArgs e)
    {
        base.OnAttachedToComposition(sender, e);
        Window!.Resized += OnWindowResized;
    }

    /// <inheritdoc/>
    protected override void OnDetachingFromComposition(object? sender, EventArgs e)
    {
        Window!.Resized -= OnWindowResized;
        base.OnDetachingFromComposition(sender, e);
    }

    /// <inheritdoc/>
    protected override bool SetPropertyValue(BaseObjectProperty property, object? value, BaseObjectSetOptions? options = null)
    {
        if (!base.SetPropertyValue(property, value, options))
            return false;

        if (property == MaxWidthProperty && Window != null)
        {
            UpdateMessageTextLayout();
        }
        return true;
    }

    /// <inheritdoc/>
    protected override void OnThemeDpiEvent(object? sender, ThemeDpiEventArgs e)
    {
        base.OnThemeDpiEvent(sender, e);
        UpdateMessageTextLayout();
    }

    private void OnWindowResized(object? sender, EventArgs e) => UpdateMessageTextLayout();

    private void UpdateMessageTextLayout()
    {
        var theme = GetWindowTheme();
        var maxWidth = MaxWidth.IsSet() ? MaxWidth : theme.MessageBoxMaxWidth;
        var margin = DialogContent.Margin;
        var horizontalMargin = (margin.left.IsSet() ? margin.left : 0f) + (margin.right.IsSet() ? margin.right : 0f);

        var window = Window;
        if (window != null)
        {
            var windowWidth = window.ClientRect.Width;
            if (windowWidth > 0)
            {
                var windowMax = windowWidth * 0.9f;
                if (maxWidth > windowMax)
                {
                    maxWidth = windowMax;
                }
            }
        }

        var textMaxWidth = Math.Max(theme.ButtonMinWidth, maxWidth - horizontalMargin);
        foreach (var tb in DialogContent.Children.OfType<MessageTextBox>())
        {
            tb.Padding = D2D_RECT_F.Thickness(theme.MessageBoxPadding);
            tb.MaxWidth = textMaxWidth;
        }
    }

    /// <summary>
    /// Displays a message box with the specified text and optional title, attached to the given window.
    /// </summary>
    /// <param name="window">The parent <see cref="Window"/> to which the message box will be attached. Cannot be <see langword="null"/>.</param>
    /// <param name="text">The message text to display in the message box. Cannot be <see langword="null"/>.</param>
    /// <param name="title">The optional title of the message box. If <see langword="null"/>, the title is derived from the parent window.</param>
    /// <param name="onClose">An optional callback to execute when the message box is closed. The callback receives the <see
    /// cref="MessageBox"/> instance as a parameter.</param>
    public static void Show(Window window, string text, string? title = null, Action<MessageBox>? onClose = null)
    {
        ExceptionExtensions.ThrowIfNull(window, nameof(window));
        ExceptionExtensions.ThrowIfNull(text, nameof(text));
        var dlg = new MessageBox { Title = title ?? Application.GetTitle(window.Handle) };
        var button = dlg.AddCloseButton();
        button.Click += (s, e) => dlg.MessageBoxResult = MESSAGEBOX_RESULT.IDOK;

        var tb = new MessageTextBox
        {
#if DEBUG
            Name = "messageBoxText",
#endif
            WordWrapping = DWRITE_WORD_WRAPPING.DWRITE_WORD_WRAPPING_EMERGENCY_BREAK,
            Text = text
        };

        dlg.DialogContent.Children.Add(tb);
        window.Children.Add(dlg);

        if (onClose != null)
        {
            dlg.DoWhenDetachedFromParent(() => onClose(dlg));
        }
    }

    // Private text host used as the message body inside the dialog content.
    private sealed partial class MessageTextBox : TextBox
    {
    }
}
