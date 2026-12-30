using Wice.Samples.Gallery.Samples.Text.FastTextBox;

namespace Wice.Samples.Gallery.Samples.Text;

public class FastTextBoxSampleList : SampleList
{
    public override string IconText => MDL2GlyphResource.ScrollUpDown;
    public override string Description => "Use a FastTextBox to display and edit very large plain-text documents with virtualized viewport rendering and deferred background parsing.";
    public override string SubTitle => "A virtualized TextBox optimized for viewing and editing tens of thousands of lines.";

    protected override IEnumerable<Sample> Types
    {
        get
        {
            yield return new LargeFastTextBoxSample();
            yield return new EditableFastTextBoxSample();
        }
    }
}
