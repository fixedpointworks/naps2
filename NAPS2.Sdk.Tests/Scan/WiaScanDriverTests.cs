using NAPS2.Scan;
using NAPS2.Scan.Internal.Wia;
using NAPS2.Wia;
using Xunit;

namespace NAPS2.Sdk.Tests.Scan;

public class WiaScanDriverTests : ContextualTests
{
    private readonly WiaScanDriver _driver;

    public WiaScanDriverTests()
    {
        _driver = new WiaScanDriver(ScanningContext);
    }

    [Theory]
    [InlineData(WiaVersion.Wia20, new[] { 100 }, true)]
    [InlineData(WiaVersion.Wia20, new[] { 0, 1 }, false)]
    [InlineData(WiaVersion.Wia20, null, false)]
    [InlineData(WiaVersion.Wia10, new[] { 100 }, false)]
    public void AutoPageSizeRequiresWia20PageAuto(WiaVersion version, int[] pageSizes, bool supported)
    {
        Assert.Equal(supported, WiaScanDriver.SupportsAutoPageSize(version, pageSizes?.Cast<object>().ToArray()));
    }

    [Theory]
    [InlineData(WiaVersion.Wia10, "1.0")]
    [InlineData(WiaVersion.Wia20, "2.0")]
    [InlineData(WiaVersion.Default, null)]     // Edge case: default/unspecified WIA version
    public void GetWiaScanCaps_SetsProtocolVersionFromWiaVersion(WiaVersion wiaVersion, string expected)
    {
        var caps = _driver.GetWiaScanCaps("Naps2", "Scanner 3000", wiaVersion,
            false, false, false, null, null, false);

        Assert.Equal(expected, caps.MetadataCaps!.ProtocolVersion);
    }

    [Fact]
    public void GetWiaScanCaps_MapsManufacturerAndModel()
    {
        var caps = _driver.GetWiaScanCaps("Naps2", "Scanner 3000", WiaVersion.Wia20,
            false, false, false, null, null, false);

        Assert.Equal("Naps2", caps.MetadataCaps!.Manufacturer);
        Assert.Equal("Scanner 3000", caps.MetadataCaps!.Model);
    }

    [Fact]
    public void GetWiaScanCaps_OnlyIncludesCapsForSupportedPaperSources()
    {
        var flatbedCaps = new PerSourceCaps();
        var feederCaps = new PerSourceCaps();

        var caps = _driver.GetWiaScanCaps(null, null, WiaVersion.Wia20,
            true, true, true, flatbedCaps, feederCaps, true);

        Assert.True(caps.PaperSourceCaps!.SupportsFlatbed);
        Assert.True(caps.PaperSourceCaps!.SupportsFeeder);
        Assert.True(caps.PaperSourceCaps!.SupportsDuplex);
        Assert.True(caps.SupportsAutoPageSize);
        Assert.Same(flatbedCaps, caps.FlatbedCaps);
        Assert.Same(feederCaps, caps.FeederCaps);
        Assert.Same(feederCaps, caps.DuplexCaps); // duplex reuses feeder caps
    }

    [Fact]
    public void GetWiaScanCaps_ExcludesCapsForUnsupportedPaperSources()
    {
        var flatbedCaps = new PerSourceCaps();
        var feederCaps = new PerSourceCaps();

        var caps = _driver.GetWiaScanCaps(null, null, WiaVersion.Wia20,
            false, false, false, flatbedCaps, feederCaps, false);

        Assert.False(caps.PaperSourceCaps!.SupportsFlatbed);
        Assert.False(caps.PaperSourceCaps!.SupportsFeeder);
        Assert.False(caps.PaperSourceCaps!.SupportsDuplex);
        Assert.False(caps.SupportsAutoPageSize);
        Assert.Null(caps.FlatbedCaps);
        Assert.Null(caps.FeederCaps);
        Assert.Null(caps.DuplexCaps);
    }

    [Theory]
    [InlineData(WiaVersion.Wia20, true, false, false, new[] { 100 }, new[] { 0 }, true, 1, 0)]
    [InlineData(WiaVersion.Wia20, false, true, false, new[] { 0 }, new[] { 100 }, true, 0, 1)]
    [InlineData(WiaVersion.Wia20, false, false, true, new[] { 0 }, new[] { 100 }, true, 0, 1)]
    [InlineData(WiaVersion.Wia20, true, true, false, new[] { 100 }, new[] { 0 }, true, 1, 0)]
    [InlineData(WiaVersion.Wia20, true, true, false, new[] { 0 }, new[] { 100 }, true, 1, 1)]
    [InlineData(WiaVersion.Wia20, true, true, true, new[] { 0 }, new[] { 1 }, false, 1, 1)]
    [InlineData(WiaVersion.Wia20, true, true, true, null, null, false, 1, 1)]
    [InlineData(WiaVersion.Wia20, false, true, false, new[] { 100 }, new[] { 0 }, false, 0, 1)]
    [InlineData(WiaVersion.Wia20, true, false, false, new[] { 0 }, new[] { 100 }, false, 1, 0)]
    [InlineData(WiaVersion.Wia20, false, false, false, new[] { 100 }, new[] { 100 }, false, 0, 0)]
    [InlineData(WiaVersion.Wia10, true, true, true, new[] { 100 }, new[] { 100 }, false, 0, 0)]
    public void SupportsAutoPageSize_AggregatesAcrossSupportedSources(
        WiaVersion version,
        bool supportsFlatbed, bool supportsFeeder, bool supportsDuplex,
        int[] flatbedPageSizes, int[] feederPageSizes,
        bool expected, int expectedFlatbedReads, int expectedFeederReads)
    {
        int flatbedReads = 0;
        int feederReads = 0;
        var actual = WiaScanDriver.SupportsAutoPageSize(version,
            supportsFlatbed, supportsFeeder, supportsDuplex,
            () =>
            {
                flatbedReads++;
                return flatbedPageSizes?.Cast<object>().ToArray();
            },
            () =>
            {
                feederReads++;
                return feederPageSizes?.Cast<object>().ToArray();
            });

        Assert.Equal(expected, actual);
        Assert.Equal(expectedFlatbedReads, flatbedReads);
        Assert.Equal(expectedFeederReads, feederReads);
    }
}
