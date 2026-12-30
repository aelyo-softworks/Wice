namespace Wice.Samples.Gallery.Samples.Text.RichTextBox;

public partial class EditableRichTextBoxSample : Sample
{
    public override string Description => "An editable rich text box supporting keyboard shortcuts (Ctrl+B/I/U, Ctrl+Z/Y, Ctrl+C/X/V) and saving as Text, RTF, or HTML.";
    public override int SortOrder => 3;

    public override void Layout(Visual parent)
    {
        var rtb = new Wice.RichTextBox
        {
            IsEditable = true,
            Options = TextHostOptions.Multiline | TextHostOptions.WordWrap,
            FontSize = 11,
            MinHeight = parent.Window!.DipsToPixels(100),
            RenderBrush = Compositor!.CreateColorBrush(D3DCOLORVALUE.White.ToColor()),
            Padding = parent.Window!.DipsToPixels(10),
            Margin = parent.Window!.DipsToPixels(10)
        };
        parent.Children.Add(rtb);
        Dock.SetDockType(rtb, DockType.Top);

        rtb.RtfText = @"{\rtf1\ansi\deff0
            {\colortbl;\red0\green0\blue0;\red0\green102\blue204;}
            Click here and start editing!\par
            Try \b bold (Ctrl+B)\b0 , \i italic (Ctrl+I)\i0 , \ul underline (Ctrl+U)\ulnone , \cf2 undo/redo (Ctrl+Z/Y)\cf1 , and copy/paste!
            }";

        // remove from display start
        var toolbar = new Dock
        {
            LastChildFill = false,
            Margin = D2D_RECT_F.Thickness(parent.Window!.DipsToPixels(10), 0, parent.Window!.DipsToPixels(10), parent.Window!.DipsToPixels(10))
        };
        Dock.SetDockType(toolbar, DockType.Top);
        parent.Children.Add(toolbar);

        addSaveButton("Save Text", RichTextBoxSaveFormat.Text, ".txt");
        addSaveButton("Save RTF", RichTextBoxSaveFormat.Rtf, ".rtf");
        addSaveButton("Save HTML", RichTextBoxSaveFormat.Html, ".html");

        void addSaveButton(string label, RichTextBoxSaveFormat format, string extension)
        {
            var btn = new Wice.Button
            {
                Margin = D2D_RECT_F.Thickness(0, 0, parent.Window!.DipsToPixels(8), 0),
                Padding = D2D_RECT_F.Thickness(parent.Window!.DipsToPixels(8), parent.Window!.DipsToPixels(4))
            };
            btn.Icon.Text = MDL2GlyphResource.Save;
            btn.Text.Text = label;
            btn.Click += (s, e) =>
            {
                var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "WiceRichTextBox" + extension);
                rtb.Save(path, format);
                var content = File.ReadAllText(path);
                if (content.Length > 600)
                {
                    content = content.Substring(0, 600) + "...";
                }

                MessageBox.Show(parent.Window!, $"Saved {format} to:\n{path}\n\n{content}", label);
            };
            Dock.SetDockType(btn, DockType.Left);
            toolbar.Children.Add(btn);
        }
        // remove from display end
    }
}
