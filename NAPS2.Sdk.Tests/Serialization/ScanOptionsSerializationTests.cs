using NAPS2.Scan;
using NAPS2.Serialization;
using Xunit;

namespace NAPS2.Sdk.Tests.Serialization;

public class ScanOptionsSerializationTests
{
    [Theory]
    [InlineData(Driver.Twain, false)]
    [InlineData(Driver.Twain, true)]
    [InlineData(Driver.Wia, false)]
    [InlineData(Driver.Wia, true)]
    public void AutoPageSizeSurvivesWorkerSerializationAndDefaulting(Driver driver, bool autoPageSize)
    {
        var original = new ScanOptions
        {
            Driver = driver,
            AutoPageSize = autoPageSize,
            RotateDegrees = -90,
            FlipDuplexedPages = true
        };
        using var context = new ScanningContext(new NAPS2.Images.ImageSharp.ImageSharpImageContext());
        var validated = new NAPS2.Scan.Internal.ScanOptionsValidator().ValidateAll(original, context, false);
        var copy = validated.ToXml().FromXml<ScanOptions>();

        Assert.Equal(driver, copy.Driver);
        Assert.Equal(autoPageSize, copy.AutoPageSize);
        Assert.Equal(PageSize.Letter, copy.PageSize);
        Assert.Equal(-90, copy.RotateDegrees);
        Assert.True(copy.FlipDuplexedPages);
        Assert.Null(original.PageSize);
        Assert.False(new ScanOptions().AutoPageSize);
    }

    [Fact]
    public void MissingAutoPageSizeDefaultsToFixedGeometry()
    {
        Assert.False("<ScanOptions />".FromXml<ScanOptions>().AutoPageSize);
    }

    [Fact]
    public void ScanOptions()
    {
        // TODO: More stuff
        var original = new ScanOptions
        {
            PageSize = PageSize.Letter
        };
        var serializer = new XmlSerializer<ScanOptions>();
        var doc = serializer.SerializeToXDocument(original);

        var copy = serializer.DeserializeFromXDocument(doc);
        Assert.NotNull(copy);
        Assert.NotNull(copy.PageSize);
        Assert.Equal(8.5m, copy.PageSize.Width);
        Assert.Equal(11m, copy.PageSize.Height);
        Assert.Equal(PageSizeUnit.Inch, copy.PageSize.Unit);
    }
}