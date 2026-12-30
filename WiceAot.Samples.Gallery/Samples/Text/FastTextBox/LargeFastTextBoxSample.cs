namespace Wice.Samples.Gallery.Samples.Text.FastTextBox;

public partial class LargeFastTextBoxSample : Sample
{
    public override string Description => "A virtualized FastTextBox displaying tens of thousands of lines inside a ScrollViewer with deferred background parsing.";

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
            VerticalAlignment = Alignment.Near,
            HorizontalAlignment = Alignment.Near,
            FontFamilyName = "Consolas",
            RenderBrush = Compositor!.CreateColorBrush(D3DCOLORVALUE.White.ToColor()),
            Padding = parent.Window!.DipsToPixels(8)
        };
        scrollViewer.Viewer.Child = ftb;

        // remove from display start
        var lastLine = -1;
        var lastCount = -1;
        void updateStatus()
        {
            if (ftb.Window == null)
                return;

            var count = ftb.LineCount;
            var line = ftb.CurrentLineNumber + 1;
            if (count == lastCount && line == lastLine)
                return;

            lastCount = count;
            lastLine = line;
            status.Text = count > 0
                ? $"Lines: {count:N0} | Top line: {line:N0}"
                : "Loading...";
        }

        ftb.Loaded += (s, e) => updateStatus();
        ftb.Arranged += (s, e) => updateStatus();

        void loadLines(int count)
        {
            lastLine = -1;
            lastCount = -1;
            status.Text = $"Loading {count:N0} lines...";
            scrollViewer.VerticalOffset = 0;
            scrollViewer.HorizontalOffset = 0;
            ftb.Text = BuildSampleText(count);
        }

        addLoadButton("10,000 lines", 10_000);
        addLoadButton("50,000 lines", 50_000);
        addLoadButton("100,000 lines", 100_000);

        void addLoadButton(string label, int count)
        {
            var btn = new Wice.Button
            {
                Margin = D2D_RECT_F.Thickness(0, 0, parent.Window!.DipsToPixels(8), 0),
                Padding = D2D_RECT_F.Thickness(parent.Window!.DipsToPixels(8), parent.Window!.DipsToPixels(4))
            };
            btn.Text.Text = label;
            btn.Click += (s, e) => loadLines(count);
            Dock.SetDockType(btn, DockType.Left);
            toolbar.Children.Add(btn);
        }

        // remove from display end
        ftb.Text = BuildSampleText(20_000);
    }

    private static string BuildSampleText(int lineCount)
    {
        var sb = new StringBuilder(lineCount * 72);
        for (var i = 1; i <= lineCount; i++)
        {
            sb.Append("Line ");
            sb.Append(i.ToString("D6", CultureInfo.InvariantCulture));
            sb.Append(": FastTextBox virtualized viewport rendering sample, row ");
            sb.Append(i);
            if (i < lineCount)
            {
                sb.AppendLine();
            }
        }
        return sb.ToString();
    }
}
