using BelfProctor.Services.Clipboard;
using Xunit;

namespace BelfProctor.UnitTests;

public sealed class ClipboardFormatMetadataTests
{
    [Fact]
    public void Classification_DoesNotReturnClipboardContent()
    {
        Assert.Equal("Text", ClipboardFormatMetadata.Classify([13]));
        Assert.Equal("Image", ClipboardFormatMetadata.Classify([2, 13]));
        Assert.Equal("Files", ClipboardFormatMetadata.Classify([15, 13]));
        Assert.Equal("Other", ClipboardFormatMetadata.Classify([999]));
    }
}
