namespace Wice;

/// <summary>
/// Specifies the output format when exporting or saving content from a <see cref="RichTextBox"/>.
/// </summary>
public enum RichTextBoxSaveFormat
{
    /// <summary>
    /// Plain text (.txt).
    /// </summary>
    Text,

    /// <summary>
    /// Rich Text Format (.rtf).
    /// </summary>
    Rtf,

    /// <summary>
    /// HTML document (.html). Uses native Office RichEdit HTML export when available and falls back to TOM run export on Windows RichEdit.
    /// </summary>
    Html
}
