namespace Wice.Samples.Gallery.Pages;

public partial class AboutPage : Page
{
#if NETFRAMEWORK
    private PropertyGrid.PropertyGrid? _pg;
#else
    private PropertyGrid.PropertyGrid<SystemInformation>? _pg;
#endif
    private readonly TextBox _mouseInPointerText = new();
    private readonly RoundedButton _systemInfoButton = new();
    private readonly CheckBox _mouseInPointerCheck = new();
    private ScrollViewer? _sv;
    private DialogBox? _sysInfoDialog;

    public AboutPage()
    {
        var stack = new Stack { Orientation = Orientation.Horizontal };
        SetDockType(stack, DockType.Top);
        Children.Add(stack);

        // load logo from embedded resource
        var logo = new Image
        {
            HorizontalAlignment = Alignment.Near,
            VerticalAlignment = Alignment.Near,
            Stretch = Stretch.None,
            Source = Application.CurrentResourceManager.GetWicBitmapSource(Assembly.GetExecutingAssembly(), typeof(Program).Namespace + ".Resources.aelyo_flat.png")!
        };
        stack.Children.Add(logo);

        // about & copyright
        var tb = new TextBox { VerticalAlignment = Alignment.Near, WordWrapping = DWRITE_WORD_WRAPPING.DWRITE_WORD_WRAPPING_WHOLE_WORD };
        var asm = typeof(Application).Assembly;
        var url = "https://github.com/aelyo-softworks/Wice";
#if NETFRAMEWORK
        tb.Text = "Wice for .NET Framework v" + asm.GetInformationalVersion() + " based on DirectN v" + typeof(ComObject).Assembly.GetInformationalVersion() + Environment.NewLine
#else
        tb.Text = $"Wice {RuntimeInformation.ProcessArchitecture} for .NET Native AOT v{asm.GetInformationalVersion()} based on DirectN AOT v{typeof(ComObject).Assembly.GetInformationalVersion()}" + Environment.NewLine
#endif
        + RuntimeInformation.FrameworkDescription + " - " + DiagnosticsInformation.GetBitness() + Environment.NewLine
            + asm.GetCopyright() + Environment.NewLine
            + "Source code: " + url;
        stack.Children.Add(tb);

        tb.SetHyperLinkRange(url);

        // disclaimer
        var disc = new TextBox
        {
            WordWrapping = DWRITE_WORD_WRAPPING.DWRITE_WORD_WRAPPING_WHOLE_WORD,
            Text = "THIS CODE AND INFORMATION IS PROVIDED ‘AS IS’ WITHOUT WARRANTY OF ANY KIND, EITHER EXPRESSED OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE IMPLIED WARRANTIES OF MERCHANTABILITY AND/OR FITNESS FOR A PARTICULAR PURPOSE." + Environment.NewLine
        };
        SetDockType(disc, DockType.Top);
        Children.Add(disc);

        var settings = new Stack { Orientation = Orientation.Horizontal };
        SetDockType(settings, DockType.Top);
        Children.Add(settings);

        var mipEnabled = WiceCommons.IsMouseInPointerEnabled();
        _mouseInPointerCheck.IsEnabled = !mipEnabled;
        _mouseInPointerCheck.Value = mipEnabled;
        _mouseInPointerCheck.VerticalAlignment = Alignment.Center;
        _mouseInPointerCheck.Click += (s, e) =>
        {
            WiceCommons.EnableMouseInPointer(new BOOL(true));
            _mouseInPointerCheck.IsEnabled = false;
        };
        settings.Children.Add(_mouseInPointerCheck);

        _mouseInPointerText.Text = "Is Mouse In Pointer Enabled";
        _mouseInPointerText.ToolTipContentCreator = (tt) => Window.CreateDefaultToolTipContent(tt,
                "Enables the mouse to act as a pointer input device and send WM_POINTER messages." + Environment.NewLine +
                "Can only be set once in the context of a process lifetime.");
        settings.Children.Add(_mouseInPointerText);

        _systemInfoButton.VerticalAlignment = Alignment.Near;
        _systemInfoButton.HorizontalAlignment = Alignment.Near;
        _systemInfoButton.Text.Text = "System Info ...";
        _systemInfoButton.Click += (s, e) =>
        {
            if (_sysInfoDialog != null)
                return;

            _sysInfoDialog = new DialogBox();
#if NETFRAMEWORK
            _pg = new PropertyGrid.PropertyGrid();
#else
            _pg = new PropertyGrid<SystemInformation>();
#endif
            _sysInfoDialog.Closed += (s2, e2) =>
            {
                _sysInfoDialog = null;
                if (_pg != null)
                {
                    _pg.SelectedObject = null;
                    _pg = null;
                }
                _sv = null;
            };
            Children.Add(_sysInfoDialog);

            var tlb = new TitleBar();
            tlb.MaxButton!.IsVisible = false;
            tlb.MinButton!.IsVisible = false;
            _sysInfoDialog.Content.Children.Add(tlb);

            _sv?.Dispose();
            _sv = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            _sysInfoDialog.Content.Children.Add(_sv);
            //TextBox.FontSizeProperty.SetValue(_pg, 12f);
            _pg.GroupByCategory = true;
            _pg.LiveSync = true;
            _pg.CellMargin = ((GalleryTheme)GetWindowTheme()).AboutPagePropertyGridCellMargin;
            _pg.Margin = ((GalleryTheme)GetWindowTheme()).AboutPagePropertyGridMargin;

#if NETFRAMEWORK
            _pg.SelectedObject = new DiagnosticsInformation(Assembly.GetExecutingAssembly(), Window);
#else
            _pg.SelectedObject = new SystemInformation(Assembly.GetExecutingAssembly(), Window);
#endif
            _sv.Child = _pg;
        };
        SetDockType(_systemInfoButton, DockType.Top);
        Children.Add(_systemInfoButton);
    }

    public override string HeaderText => base.HeaderText + " Wice";
    public override string ToolTipText => HeaderText;
    public override string IconText => MDL2GlyphResource.Info;
    public override int SortOrder => int.MaxValue;
    public override DockType DockType => DockType.Bottom;

    protected override void OnAttachedToComposition(object? sender, EventArgs e)
    {
        base.OnAttachedToComposition(sender, e);
        if (Window != null)
        {
            Window.MonitorChanged += OnWindowMonitorChanged;
        }
    }

    protected override void OnDetachingFromComposition(object? sender, EventArgs e)
    {
        if (Window != null)
        {
            Window.MonitorChanged -= OnWindowMonitorChanged;
        }

        base.OnDetachingFromComposition(sender, e);
        _sysInfoDialog?.Close(animate: false);
        _sysInfoDialog = null;
        if (_pg != null)
        {
            _pg.SelectedObject = null;
            _pg = null;
        }
        _sv = null;
    }

    private void OnWindowMonitorChanged(object? sender, EventArgs e) => _pg?.Source?.UpdatePropertiesValues();

    protected override void OnArranged(object? sender, EventArgs e)
    {
        base.OnArranged(sender, e);
        var sv = _sv;
        if (sv != null)
        {
            sv.MaxWidth = DesiredSize.width * .8f;
            sv.MaxHeight = DesiredSize.height * .7f;
        }
    }

    protected override void OnThemeDpiEvent(object? sender, ThemeDpiEventArgs e)
    {
        var theme = (GalleryTheme)GetWindowTheme();

        _systemInfoButton.Height = theme.AboutPageSystemInfoButtonHeight;
        _mouseInPointerText.Padding = theme.AboutPageMouseInPointerTextBoxPadding;
        _systemInfoButton.Margin = theme.AboutPageSystemInfoButtonMargin;

        if (_pg != null)
        {
            _pg.CellMargin = theme.AboutPagePropertyGridCellMargin;
            _pg.Margin = theme.AboutPagePropertyGridMargin;

            if (_pg.SelectedObject != null)
            {
                _pg.Source?.UpdatePropertiesValues();
            }
        }
    }
}
