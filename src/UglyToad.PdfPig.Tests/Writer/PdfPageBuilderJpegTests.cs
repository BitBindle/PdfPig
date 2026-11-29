namespace UglyToad.PdfPig.Tests.Writer
{
    using System.IO;
    using System.Linq;
    using UglyToad.PdfPig;
    using UglyToad.PdfPig.Content;
    using UglyToad.PdfPig.Core;
    using UglyToad.PdfPig.Tests.Images;
    using UglyToad.PdfPig.Tests.Integration;
    using UglyToad.PdfPig.Tokens;
    using UglyToad.PdfPig.Writer;

    /// <summary>Tests the image dictionary written by <see cref="PdfPageBuilder.AddJpeg(Stream, PdfRectangle)"/>.</summary>
    /// <remarks>Most tests use JPEG headers without decodable image data and only inspect the image dictionary.</remarks>
    public class PdfPageBuilderJpegTests
    {
        [Fact]
        public void ExistingJpegStillWorks()
        {
            var imageBytes = File.ReadAllBytes(IntegrationHelpers.GetDocumentPath("smile-250-by-160.jpg", false));

            var image = AddJpegAndReadBack(imageBytes);

            Assert.Equal(250, image.WidthInSamples);
            Assert.Equal(160, image.HeightInSamples);
            Assert.Equal(8, image.BitsPerComponent);
            Assert.Equal(NameToken.DctDecode, image.ImageDictionary.Data[NameToken.Filter]);
            Assert.False(image.ImageDictionary.Data.ContainsKey(NameToken.Decode));
            Assert.Equal(imageBytes, image.RawMemory.ToArray());
        }

        [Theory]
        [InlineData(0xC0)]
        [InlineData(0xC1)]
        [InlineData(0xC2)]
        public void AcceptsBaselineExtendedSequentialAndProgressive(byte marker)
        {
            var jpeg = JpegHeaderBuilder.Build(startOfFrameMarker: marker, width: 20, height: 10, components: 3);

            var image = AddJpegAndReadBack(jpeg);

            Assert.Equal(20, image.WidthInSamples);
            Assert.Equal(10, image.HeightInSamples);
            Assert.Equal(8, image.BitsPerComponent);
            Assert.Equal(NameToken.Devicergb, image.ImageDictionary.Data[NameToken.ColorSpace]);
            Assert.Equal(jpeg, image.RawMemory.ToArray());
        }

        [Theory]
        [InlineData(1, "DeviceGray")]
        [InlineData(3, "DeviceRGB")]
        [InlineData(4, "DeviceCMYK")]
        public void WritesColorSpaceForComponents(byte components, string colorSpace)
        {
            var image = AddJpegAndReadBack(JpegHeaderBuilder.Build(components: components));

            Assert.Equal(NameToken.Create(colorSpace), image.ImageDictionary.Data[NameToken.ColorSpace]);
            Assert.False(image.ImageDictionary.Data.ContainsKey(NameToken.Decode));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(2)]
        public void AdobeCmykGetsInvertingDecode(byte transform)
        {
            var image = AddJpegAndReadBack(JpegHeaderBuilder.Build(components: 4, adobeTransform: transform));

            Assert.Equal(NameToken.Devicecmyk, image.ImageDictionary.Data[NameToken.ColorSpace]);

            var decode = Assert.IsType<ArrayToken>(image.ImageDictionary.Data[NameToken.Decode]);
            Assert.Equal([1, 0, 1, 0, 1, 0, 1, 0], decode.Data.OfType<NumericToken>().Select(x => x.Data).ToArray());
        }

        [Fact]
        public void PlainCmykGetsNoDecode()
        {
            var image = AddJpegAndReadBack(JpegHeaderBuilder.Build(components: 4));

            Assert.Equal(NameToken.Devicecmyk, image.ImageDictionary.Data[NameToken.ColorSpace]);
            Assert.False(image.ImageDictionary.Data.ContainsKey(NameToken.Decode));
        }

        [Theory]
        [InlineData(1)]
        [InlineData(3)]
        public void AdobeGrayAndRgbGetNoDecode(byte components)
        {
            var image = AddJpegAndReadBack(JpegHeaderBuilder.Build(components: components, adobeTransform: (byte)(components == 3 ? 1 : 0)));

            Assert.False(image.ImageDictionary.Data.ContainsKey(NameToken.Decode));
        }

        [Theory]
        [InlineData(0xC1, 12)]
        [InlineData(0xC2, 12)]
        [InlineData(0xC0, 16)]
        public void RefusesPrecisionOtherThan8(byte marker, byte precision)
        {
            var jpeg = JpegHeaderBuilder.Build(startOfFrameMarker: marker, precision: precision);

            var ex = Assert.Throws<NotSupportedException>(() => AddJpeg(jpeg));
            Assert.Contains($"{precision} bits per component", ex.Message);
        }

        [Theory]
        [InlineData(2)]
        [InlineData(5)]
        public void RefusesComponentCountOtherThan1Or3Or4(byte components)
        {
            var jpeg = JpegHeaderBuilder.Build(components: components);

            var ex = Assert.Throws<NotSupportedException>(() => AddJpeg(jpeg));
            Assert.Contains($"{components} components", ex.Message);
        }

        [Theory]
        [InlineData(0xC3, "lossless")]
        [InlineData(0xC5, "hierarchical")]
        [InlineData(0xC6, "hierarchical")]
        [InlineData(0xC7, "lossless")]
        [InlineData(0xC9, "arithmetic")]
        [InlineData(0xCA, "arithmetic")]
        [InlineData(0xCB, "lossless")]
        [InlineData(0xCD, "hierarchical")]
        [InlineData(0xCE, "hierarchical")]
        [InlineData(0xCF, "lossless")]
        public void RefusesFramesDctDecodeCannotRead(byte marker, string expectedKind)
        {
            var jpeg = JpegHeaderBuilder.Build(startOfFrameMarker: marker);

            var ex = Assert.Throws<NotSupportedException>(() => AddJpeg(jpeg));
            Assert.Contains(expectedKind, ex.Message);
            Assert.Contains($"SOF{marker - 0xC0}", ex.Message);
        }

        [Theory]
        [InlineData(0xDE, 0xC0)]
        [InlineData(0xDE, 0xC1)]
        [InlineData(0xDE, 0xC2)]
        [InlineData(0xDF, 0xC1)]
        public void RefusesHierarchicalImageWhoseFirstFrameIsNotDifferential(byte hierarchicalMarker, byte frameMarker)
        {
            var jpeg = JpegHeaderBuilder.Build(
                startOfFrameMarker: frameMarker,
                segmentsBeforeFrame: new[] { JpegHandlerTests.HierarchicalSegment(hierarchicalMarker) });

            var ex = Assert.Throws<NotSupportedException>(() => AddJpeg(jpeg));
            Assert.Contains("hierarchical", ex.Message);
            Assert.Contains($"SOF{frameMarker - 0xC0}", ex.Message);
        }

        [Fact]
        public void RefusesHeightDefinedByDnlMarker()
        {
            var jpeg = JpegHeaderBuilder.Build(height: 0);

            var ex = Assert.Throws<NotSupportedException>(() => AddJpeg(jpeg));
            Assert.Contains("DNL", ex.Message);
        }

        [Fact]
        public void RefusesWidthZero()
        {
            var jpeg = JpegHeaderBuilder.Build(width: 0);

            var ex = Assert.Throws<NotSupportedException>(() => AddJpeg(jpeg));
            Assert.Contains("width of 0", ex.Message);
            Assert.DoesNotContain("DNL", ex.Message);
        }

        [Fact]
        public void DefaultPlacementRectangleUsesTheImageSize()
        {
            var jpeg = JpegHeaderBuilder.Build(width: 64, height: 48);

            byte[] pdfBytes;
            using (var builder = new PdfDocumentBuilder())
            {
                var page = builder.AddPage(PageSize.A4);
                page.AddJpeg(jpeg, default(PdfRectangle));
                pdfBytes = builder.Build();
            }

            using var document = PdfDocument.Open(pdfBytes);
            var image = Assert.Single(document.GetPage(1).GetImages());

            Assert.Equal(64, image.Bounds.Width, 3);
            Assert.Equal(48, image.Bounds.Height, 3);
            Assert.Equal(0, image.Bounds.Left, 3);
            Assert.Equal(0, image.Bounds.Bottom, 3);
        }

        private static void AddJpeg(byte[] jpeg)
        {
            using var builder = new PdfDocumentBuilder();
            var page = builder.AddPage(PageSize.A4);
            page.AddJpeg(jpeg, new PdfRectangle(10, 10, 110, 110));
        }

        private static IPdfImage AddJpegAndReadBack(byte[] jpeg)
        {
            byte[] pdfBytes;
            using (var builder = new PdfDocumentBuilder())
            {
                var page = builder.AddPage(PageSize.A4);
                page.AddJpeg(jpeg, new PdfRectangle(10, 10, 110, 110));
                pdfBytes = builder.Build();
            }

            using var document = PdfDocument.Open(pdfBytes);

            return Assert.Single(document.GetPage(1).GetImages());
        }
    }
}
