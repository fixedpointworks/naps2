using NAPS2.Scan;
using NAPS2.Serialization;
using Xunit;

namespace NAPS2.Sdk.Tests.Serialization;

public class ScanCapsSerializationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TwainAutoPageSizeSurvivesWorkerSerialization(bool supported)
    {
        var caps = new ScanCaps { TwainSupportsAutoPageSize = supported };

        var copy = caps.ToXml().FromXml<ScanCaps>();

        Assert.Equal(supported, copy.TwainSupportsAutoPageSize);
    }

    [Fact]
    public void MissingTwainCapabilityDefaultsToFalse()
    {
        Assert.False("<ScanCaps />".FromXml<ScanCaps>().TwainSupportsAutoPageSize);
        Assert.False(new ScanCaps().TwainSupportsAutoPageSize);
    }
}
