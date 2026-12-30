namespace Wice.Samples.Gallery.Samples.Text.FastTextBox;

public partial class EditableFastTextBoxSample : Sample
{
    public override string Description => "An editable FastTextBox supporting typing, selection, clipboard, and delta undo/redo on tens of thousands of lines.";
    public override int SortOrder => 1;

    public override void Layout(Visual parent)
    {
        // remove from display start
        var margin = parent.Window!.DipsToPixels(10);

        var toolbar = new Dock
        {
            LastChildFill = false,
            Margin = D2D_RECT_F.Thickness(margin, margin, margin, 0)
        };
        Dock.SetDockType(toolbar, DockType.Top);
        parent.Children.Add(toolbar);

        var status = new Wice.TextBox
        {
            Margin = D2D_RECT_F.Thickness(margin, parent.Window!.DipsToPixels(6), margin, parent.Window!.DipsToPixels(6)),
            Text = "Loading..."
        };
        Dock.SetDockType(status, DockType.Top);
        parent.Children.Add(status);
        // remove from display end

        var scrollViewer = new Wice.ScrollViewer
        {
            Height = parent.Window!.DipsToPixels(300),
            Margin = D2D_RECT_F.Thickness(margin, 0, margin, margin), // remove from display
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            RenderBrush = Compositor!.CreateColorBrush(D3DCOLORVALUE.White.ToColor())
        };
        Dock.SetDockType(scrollViewer, DockType.Top);
        parent.Children.Add(scrollViewer);

        var ftb = new Wice.FastTextBox
        {
            IsEditable = true,
            AcceptsTab = true,
            AcceptsReturn = true,
            VerticalAlignment = Alignment.Near,
            HorizontalAlignment = Alignment.Near,
            FontFamilyName = "Consolas",
            RenderBrush = Compositor!.CreateColorBrush(D3DCOLORVALUE.White.ToColor()),
            Padding = parent.Window!.DipsToPixels(8)
        };
        scrollViewer.Viewer.Child = ftb;

        // remove from display start
        var lastStatus = string.Empty;
        void updateStatus()
        {
            if (ftb.Window == null)
                return;

            var count = ftb.LineCount;
            var text = count > 0
                ? $"Lines: {count:N0} | Ln {ftb.CaretLine + 1:N0}, Col {ftb.CaretColumn + 1:N0}"
                : "Loading...";
            if (text == lastStatus)
                return;

            lastStatus = text;
            status.Text = text;
        }

        ftb.Loaded += (s, e) => updateStatus();
        ftb.SelectionChanged += (s, e) => updateStatus();
        ftb.Arranged += (s, e) => updateStatus();

        void addButton(string label, Action onClick)
        {
            var btn = new Wice.Button
            {
                Margin = D2D_RECT_F.Thickness(0, 0, parent.Window!.DipsToPixels(8), 0),
                Padding = D2D_RECT_F.Thickness(parent.Window!.DipsToPixels(8), parent.Window!.DipsToPixels(4))
            };
            btn.Text.Text = label;
            btn.Click += (s, e) => onClick();
            Dock.SetDockType(btn, DockType.Left);
            toolbar.Children.Add(btn);
        }

        addButton("Undo", () => { ftb.Undo(); ftb.Focus(); });
        addButton("Redo", () => { ftb.Redo(); ftb.Focus(); });
        addButton("Jump to Line 10,000", () =>
        {
            if (ftb.LineCount >= 10_000)
            {
                ftb.SetCaretPosition(9_999, 0);
                ftb.Focus();
            }
        });
        addButton("100,000 lines", () =>
        {
            lastStatus = string.Empty;
            status.Text = "Loading 100,000 lines...";
            scrollViewer.VerticalOffset = 0;
            scrollViewer.HorizontalOffset = 0;
            ftb.Text = BuildEditableSampleText(100_000);
        });
        // remove from display end

        ftb.Text = BuildEditableSampleText(20_000);
    }

    private static string BuildEditableSampleText(int lineCount)
    {
        var sb = new StringBuilder(lineCount * 68);
        sb.AppendLine("// Click anywhere to edit, select, copy/paste, or undo/redo (Ctrl+Z/Y).");
        for (var i = 2; i <= lineCount; i++)
        {
            sb.Append("Line ");
            sb.Append(i.ToString("D6", CultureInfo.InvariantCulture));
            sb.Append(": Editable FastTextBox content, row ");
            sb.Append(i);
            if (i < lineCount)
            {
                sb.AppendLine();
            }
        }
        return sb.ToString();
    }
}
