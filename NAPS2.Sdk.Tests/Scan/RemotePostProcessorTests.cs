using NAPS2.Images.Bitwise;
using NAPS2.Scan;
using NAPS2.Scan.Internal;
using NAPS2.Sdk.Tests.Asserts;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace NAPS2.Sdk.Tests.Scan;

public class RemotePostProcessorTests : ContextualTests
{
    // TODO: Add more tests

    private readonly RemotePostProcessor _remotePostProcessor;

    public RemotePostProcessorTests()
    {
        _remotePostProcessor = new RemotePostProcessor(ScanningContext);
    }

    [Fact]
    public void Blank()
    {
        var image = LoadImage(ImageResources.blank1);
        var options = new ScanOptions
        {
            ExcludeBlankPages = true
        };
        var result = _remotePostProcessor.PostProcess(image, options, new PostProcessingContext());
        Assert.Null(result);
    }

    [Fact]
    public void NotBlank()
    {
        var image = LoadImage(ImageResources.notblank);
        var options = new ScanOptions
        {
            ExcludeBlankPages = true
        };
        var result = _remotePostProcessor.PostProcess(image, options, new PostProcessingContext());
        Assert.NotNull(result);
    }

    [Fact]
    public void Brightness()
    {
        var image = LoadImage(ImageResources.dog);
        var options = new ScanOptions
        {
            Brightness = 300,
            ThumbnailSize = 256
        };
        var result = _remotePostProcessor.PostProcess(image, options, new PostProcessingContext());
        Assert.Single(result.TransformState.Transforms);
        Assert.Equal(300, Assert.IsType<BrightnessTransform>(result.TransformState.Transforms[0]).Brightness);
        ImageAsserts.Similar(ImageResources.dog_b_p300_thumb_256, result.PostProcessingData.Thumbnail, ignoreResolution: true, rmseThreshold: ImageAsserts.XPLAT_RMSE_THRESHOLD);
    }

    [Fact]
    public void AutoDeskew()
    {
        var image = LoadImage(ImageResources.skewed);
        var options = new ScanOptions
        {
            AutoDeskew = true
        };
        var result = _remotePostProcessor.PostProcess(image, options, new PostProcessingContext());
        ImageAsserts.Similar(ImageResources.deskewed, result, ImageAsserts.XL_RMSE_THRESHOLD);
    }

    [Fact]
    public void AutoCrop()
    {
        var image = LoadImage(ImageResources.autocrop_doc);
        var options = new ScanOptions
        {
            AutoCrop = true
        };
        var result = _remotePostProcessor.PostProcess(image, options, new PostProcessingContext());
        using var rendered = result!.Render();
        // The page fills the width of the scan, with some scanner background at the bottom
        Assert.Equal(2550, rendered.Width);
        const int expectedHeight = 3318;
        const int autoCropTolerance = 20;
        Assert.InRange(rendered.Height, expectedHeight - autoCropTolerance, expectedHeight + autoCropTolerance);
    }

    [Fact]
    public void DocumentCorrection()
    {
        var image = LoadImage(ImageResources.dog);
        var options = new ScanOptions
        {
            CorrectionMode = CorrectionMode.Document
        };
        var result = _remotePostProcessor.PostProcess(image, options, new PostProcessingContext());
        Assert.Contains(new CorrectionTransform(CorrectionMode.Document), result!.TransformState.Transforms);
    }

    [Fact]
    public void Rotate()
    {
        var image = LoadImage(ImageResources.dog);
        var options = new ScanOptions
        {
            RotateDegrees = 90
        };
        var result = _remotePostProcessor.PostProcess(image, options, new PostProcessingContext());
        ImageAsserts.Similar(ImageResources.dog_r_p90, result, ImageAsserts.XPLAT_RMSE_THRESHOLD);
    }

    [Fact]
    public void CropToPageSize_BothPortrait()
    {
        var image = LoadImage(ImageResources.patcht);
        var options = new ScanOptions
        {
            CropToPageSize = true,
            PageSize = new PageSize(8m, 10m, PageSizeUnit.Inch)
        };
        var result = _remotePostProcessor.PostProcess(image, options, new PostProcessingContext());
        ImageAsserts.Similar(ImageResources.patcht_cropped_br, result);
    }

    [Fact]
    public void CropToPageSize_SizeLandscape()
    {
        var image = LoadImage(ImageResources.patcht);
        var options = new ScanOptions
        {
            CropToPageSize = true,
            PageSize = new PageSize(10m, 8m, PageSizeUnit.Inch)
        };
        var result = _remotePostProcessor.PostProcess(image, options, new PostProcessingContext());
        ImageAsserts.Similar(ImageResources.patcht_cropped_br, result);
    }

    [Fact]
    public void CropToPageSize_ImageLandscape()
    {
        var image = LoadImage(ImageResources.patcht).PerformTransform(new RotationTransform(-90));
        var options = new ScanOptions
        {
            CropToPageSize = true,
            PageSize = new PageSize(8m, 10m, PageSizeUnit.Inch)
        };
        var result = _remotePostProcessor.PostProcess(image, options, new PostProcessingContext());
        ImageAsserts.Similar(ImageResources.patcht_cropped_bl, result!.Render().PerformTransform(new RotationTransform(90)));
    }

    [Fact]
    public void CropToPageSize_BothLandscape()
    {
        var image = LoadImage(ImageResources.patcht).PerformTransform(new RotationTransform(-90));
        var options = new ScanOptions
        {
            CropToPageSize = true,
            PageSize = new PageSize(10m, 8m, PageSizeUnit.Inch)
        };
        var result = _remotePostProcessor.PostProcess(image, options, new PostProcessingContext());
        ImageAsserts.Similar(ImageResources.patcht_cropped_bl, result!.Render().PerformTransform(new RotationTransform(90)));
    }

    [Fact]
    public void CropToPageSize_Scaled()
    {
        var image = LoadImage(ImageResources.patcht);
        var options = new ScanOptions
        {
            CropToPageSize = true,
            ScaleRatio = 2,
            PageSize = new PageSize(8m, 10m, PageSizeUnit.Inch)
        };
        var result = _remotePostProcessor.PostProcess(image, options, new PostProcessingContext());
        using var expected = LoadImage(ImageResources.patcht_cropped_br).PerformTransform(new ScaleTransform(0.5));
        using var rendered = result!.Render();
        ImageAsserts.Similar(expected, rendered, ImageAsserts.XPLAT_RMSE_THRESHOLD, ignoreResolution: true);
    }

    [Fact]
    public void StretchToPageSize_Scaled()
    {
        var image = LoadImage(ImageResources.patcht);
        int originalWidth = image.Width, originalHeight = image.Height;
        var options = new ScanOptions
        {
            StretchToPageSize = true,
            ScaleRatio = 2,
            PageSize = new PageSize(8m, 10m, PageSizeUnit.Inch)
        };
        var result = _remotePostProcessor.PostProcess(image, options, new PostProcessingContext());
        using var rendered = result!.Render();
        Assert.Equal(Math.Round(originalWidth / 2.0), rendered.Width);
        Assert.Equal(Math.Round(originalHeight / 2.0), rendered.Height);
    }

    [Theory]
    [InlineData(600, 1000, 4, 8, 150, 125)]
    [InlineData(600, 1000, 8, 4, 150, 125)]
    [InlineData(1000, 600, 4, 8, 125, 150)]
    [InlineData(1000, 600, 8, 4, 125, 150)]
    public void StretchToPageSize_MatchesImageOrientation(int width, int height,
        decimal pageWidth, decimal pageHeight, float expectedXRes, float expectedYRes)
    {
        var image = ImageContext.Create(width, height, ImagePixelFormat.RGB24);
        image.SetResolution(200, 200);
        var options = new ScanOptions
        {
            StretchToPageSize = true,
            PageSize = new PageSize(pageWidth, pageHeight, PageSizeUnit.Inch)
        };
        using var result = _remotePostProcessor.PostProcess(image, options, new PostProcessingContext());
        using var rendered = result!.Render();
        Assert.Equal(expectedXRes, rendered.HorizontalResolution);
        Assert.Equal(expectedYRes, rendered.VerticalResolution);
    }

    // Only Linux can have zero resolution images
    [PlatformFact(include: PlatformFlags.GtkImage)]
    public void CropToPageSize_NoResolution()
    {
        var image = LoadImage(ImageResources.patcht);
        image.SetResolution(0, 0);
        var options = new ScanOptions
        {
            CropToPageSize = true,
            PageSize = new PageSize(8m, 10m, PageSizeUnit.Inch)
        };
        var result = _remotePostProcessor.PostProcess(image, options, new PostProcessingContext());
        ImageAsserts.Similar(ImageResources.patcht, result, ignoreResolution: true);
    }

    [Theory]
    [InlineData(Driver.Twain, 641, 997, 200, 200, 3.205, 4.985)]
    [InlineData(Driver.Twain, 997, 641, 100, 100, 9.97, 6.41)]
    [InlineData(Driver.Twain, 333, 333, 300, 300, 1.11, 1.11)]
    [InlineData(Driver.Wia, 641, 997, 200, 100, 3.205, 9.97)]
    public void AutoPageSizeUsesActualImageResolution(Driver driver, int width, int height, int xDpi, int yDpi,
        decimal expectedWidth, decimal expectedHeight)
    {
        var image = ImageContext.Create(width, height, ImagePixelFormat.RGB24);
        image.SetResolution(xDpi, yDpi);
        var options = new ScanOptions
        {
            Driver = driver,
            Dpi = 150,
            PageSize = NAPS2.Images.PageSize.Letter,
            AutoPageSize = true
        }.Clone();

        using var result = _remotePostProcessor.PostProcess(image, options, new PostProcessingContext());

        Assert.Equal(new PageSize(expectedWidth, expectedHeight, PageSizeUnit.Inch), result!.Metadata.PageSize);
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, false)]
    public void AutoPageSizeSkipsCropAndStretchToPageSize(bool cropToPageSize, bool stretchToPageSize,
        bool hasFixedPageSize)
    {
        var image = ImageContext.Create(641, 997, ImagePixelFormat.RGB24);
        image.SetResolution(200, 200);
        var options = new ScanOptions
        {
            Driver = Driver.Twain,
            PageSize = hasFixedPageSize ? NAPS2.Images.PageSize.Letter : null,
            AutoPageSize = true,
            CropToPageSize = cropToPageSize,
            StretchToPageSize = stretchToPageSize
        };

        using var result = _remotePostProcessor.PostProcess(image, options, new PostProcessingContext());
        using var rendered = result!.Render();

        Assert.Equal(641, rendered.Width);
        Assert.Equal(997, rendered.Height);
        Assert.Equal(200, rendered.HorizontalResolution);
        Assert.Equal(200, rendered.VerticalResolution);
        Assert.Equal(new PageSize(3.205m, 4.985m, PageSizeUnit.Inch), result.Metadata.PageSize);
    }

    [Theory]
    [InlineData(0f, 0f)]
    [InlineData(0f, 200f)]
    [InlineData(200f, 0f)]
    [InlineData(-100f, 200f)]
    [InlineData(float.NaN, 200f)]
    [InlineData(float.PositiveInfinity, 200f)]
    public void AutoPageSizeWithMissingResolutionUsesNullPageSize(float xDpi, float yDpi)
    {
        var clone = Substitute.For<IMemoryImage>();
        var image = Substitute.For<IMemoryImage>();
        image.Width.Returns(641);
        image.Height.Returns(997);
        image.HorizontalResolution.Returns(xDpi);
        image.VerticalResolution.Returns(yDpi);
        image.Clone().Returns(clone);
        var options = new ScanOptions
        {
            Driver = Driver.Twain,
            PageSize = NAPS2.Images.PageSize.Letter,
            AutoPageSize = true
        };

        using var result = _remotePostProcessor.PostProcess(image, options, new PostProcessingContext());

        Assert.NotNull(result);
        Assert.Null(result.Metadata.PageSize);
        image.Received(1).Dispose();
    }

    [Fact]
    public void PostProcessDisposesImageOnBlankDetectionException()
    {
        var image = Substitute.For<IMemoryImage>();
        image.Lock(Arg.Any<LockMode>(), out Arg.Any<BitwiseImageData>())
            .Throws(new InvalidOperationException("Blank check failed"));
        var options = new ScanOptions
        {
            ExcludeBlankPages = true
        };

        Assert.Throws<InvalidOperationException>(() =>
            _remotePostProcessor.PostProcess(image, options, new PostProcessingContext()));
        image.Received(1).Dispose();
    }

    [Fact]
    public void PostProcessDisposesImageOnMetadataException()
    {
        var image = Substitute.For<IMemoryImage>();
        image.HorizontalResolution.Throws(new InvalidOperationException("DPI read failed"));
        var options = new ScanOptions
        {
            AutoPageSize = true
        };

        Assert.Throws<InvalidOperationException>(() =>
            _remotePostProcessor.PostProcess(image, options, new PostProcessingContext()));
        image.Received(1).Dispose();
    }

    [Fact]
    public void PostProcessDisposesImageOnCreateProcessedImageException()
    {
        var image = Substitute.For<IMemoryImage>();
        image.Clone().Throws(new InvalidOperationException("Storage failed"));
        var options = new ScanOptions();

        Assert.Throws<InvalidOperationException>(() =>
            _remotePostProcessor.PostProcess(image, options, new PostProcessingContext()));
        image.Received(1).Dispose();
    }

    [Fact]
    public void PostProcessDisposesIntermediateImageOnInitialTransformException()
    {
        var imageContext = Substitute.For<ImageContext>(typeof(IMemoryImage));
        var original = Substitute.For<IMemoryImage>();
        var transformed = Substitute.For<IMemoryImage>();
        original.ImageContext.Returns(imageContext);
        transformed.ImageContext.Returns(imageContext);
        imageContext.PerformTransform(original, Arg.Any<BlackWhiteTransform>()).Returns(transformed);
        imageContext.PerformTransform(transformed, Arg.Any<ScaleTransform>())
            .Throws(new InvalidOperationException("Scale failed"));
        var options = new ScanOptions
        {
            BitDepth = BitDepth.BlackAndWhite,
            ScaleRatio = 2
        };

        Assert.Throws<InvalidOperationException>(() =>
            _remotePostProcessor.PostProcess(original, options, new PostProcessingContext()));
        transformed.Received(1).Dispose();
    }

    [Fact]
    public void FixedGeometryKeepsRequestedPageSize()
    {
        foreach (var pageSize in new[] { NAPS2.Images.PageSize.A4, null })
        {
            var image = LoadImage(ImageResources.dog);
            var options = new ScanOptions
            {
                PageSize = pageSize
            };

            using var result = _remotePostProcessor.PostProcess(image, options, new PostProcessingContext());

            Assert.Same(pageSize, result!.Metadata.PageSize);
        }
    }

    [Fact]
    public void NoFlipDuplexed()
    {
        var image1 = LoadImage(ImageResources.dog);
        var image2 = LoadImage(ImageResources.dog);
        var options = new ScanOptions
        {
            PaperSource = PaperSource.Duplex
        };
        var result1 = _remotePostProcessor.PostProcess(image1, options, new PostProcessingContext
        {
            PageNumber = 1
        })!;
        var result2 = _remotePostProcessor.PostProcess(image2, options, new PostProcessingContext
        {
            PageNumber = 2
        })!;
        Assert.Equal(1, result1.PostProcessingData.PageNumber);
        Assert.Equal(PageSide.Front, result1.PostProcessingData.PageSide);
        ImageAsserts.Similar(ImageResources.dog, result1);
        Assert.Equal(2, result2.PostProcessingData.PageNumber);
        Assert.Equal(PageSide.Back, result2.PostProcessingData.PageSide);
        ImageAsserts.Similar(ImageResources.dog, result2);
    }

    [Fact]
    public void FlipDuplexed()
    {
        var image1 = LoadImage(ImageResources.dog);
        var image2 = LoadImage(ImageResources.dog);
        var options = new ScanOptions
        {
            PaperSource = PaperSource.Duplex,
            FlipDuplexedPages = true
        };
        var result1 = _remotePostProcessor.PostProcess(image1, options, new PostProcessingContext
        {
            PageNumber = 1
        })!;
        var result2 = _remotePostProcessor.PostProcess(image2, options, new PostProcessingContext
        {
            PageNumber = 2
        })!;
        Assert.Equal(1, result1.PostProcessingData.PageNumber);
        Assert.Equal(PageSide.Front, result1.PostProcessingData.PageSide);
        ImageAsserts.Similar(ImageResources.dog, result1);
        Assert.Equal(2, result2.PostProcessingData.PageNumber);
        Assert.Equal(PageSide.Back, result2.PostProcessingData.PageSide);
        ImageAsserts.Similar(ImageResources.dog, result2.WithTransform(new RotationTransform(180)));
    }
}