using NAPS2.Scan;
using NAPS2.Serialization;
using Xunit;

namespace NAPS2.Sdk.Tests.Serialization;

public class ScanCapsSerializationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AutoPageSizeSurvivesWorkerSerialization(bool supported)
    {
        var caps = new ScanCaps { SupportsAutoPageSize = supported };

        var copy = caps.ToXml().FromXml<ScanCaps>();

        Assert.Equal(supported, copy.SupportsAutoPageSize);
    }

    [Fact]
    public void MissingCapabilityDefaultsToFalse()
    {
        Assert.False("<ScanCaps />".FromXml<ScanCaps>().SupportsAutoPageSize);
        Assert.False(new ScanCaps().SupportsAutoPageSize);
    }
}
