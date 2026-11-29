namespace UglyToad.PdfPig.Tests.Images
{
    using JpegHandler = UglyToad.PdfPig.Images.JpegHandler;
    using JpegMarker = UglyToad.PdfPig.Images.JpegMarker;

    public class JpegHandlerTests
    {
        [Fact]
        public void CanGetJpegInformation()
        {
            var dataJpg = LoadJpg("218995467-ccb746b0-dc28-4616-bcb1-4ad685f81876.jpg");

            using (var ms = new MemoryStream(dataJpg))
            {
                var jpegInfo = JpegHandler.GetInformation(ms);

                Assert.Equal(8, jpegInfo.BitsPerComponent);
                Assert.Equal(2290, jpegInfo.Height);
                Assert.Equal(1648, jpegInfo.Width);                
                Assert.Equal(JpegMarker.StartOfBaselineDctFrame, jpegInfo.StartOfFrameMarker);
            }
        }

        [Theory]
        [InlineData(0xC0)]
        [InlineData(0xC1)]
        [InlineData(0xC2)]
        [InlineData(0xC3)]
        [InlineData(0xC5)]
        [InlineData(0xC6)]
        [InlineData(0xC7)]
        [InlineData(0xC9)]
        [InlineData(0xCA)]
        [InlineData(0xCB)]
        [InlineData(0xCD)]
        [InlineData(0xCE)]
        [InlineData(0xCF)]
        public void ReadsSizeFromEveryStartOfFrameMarker(byte marker)
        {
            var jpeg = JpegHeaderBuilder.Build(startOfFrameMarker: marker, width: 300, height: 200, components: 1);

            var info = JpegHandler.GetInformation(new MemoryStream(jpeg));

            Assert.Equal(300, info.Width);
            Assert.Equal(200, info.Height);
            Assert.Equal(1, info.NumberOfComponents);
            Assert.Equal(8, info.BitsPerComponent);
            Assert.Equal((JpegMarker)marker, info.StartOfFrameMarker);
        }

        [Fact]
        public void ReadsExtendedSequentialFrame()
        {
            var jpeg = JpegHeaderBuilder.Build(startOfFrameMarker: 0xC1, precision: 12, width: 640, height: 480);

            var info = JpegHandler.GetInformation(new MemoryStream(jpeg));

            Assert.Equal(640, info.Width);
            Assert.Equal(480, info.Height);
            Assert.Equal(12, info.BitsPerComponent);
            Assert.Equal(3, info.NumberOfComponents);
            Assert.False(info.IsLossless);
            Assert.False(info.IsHierarchical);
            Assert.False(info.IsArithmeticCoded);
        }

        [Theory]
        [InlineData(0xC0, false, false, false)]
        [InlineData(0xC1, false, false, false)]
        [InlineData(0xC2, false, false, false)]
        [InlineData(0xC3, true, false, false)]
        [InlineData(0xC5, false, true, false)]
        [InlineData(0xC6, false, true, false)]
        [InlineData(0xC7, true, true, false)]
        [InlineData(0xC9, false, false, true)]
        [InlineData(0xCA, false, false, true)]
        [InlineData(0xCB, true, false, true)]
        [InlineData(0xCD, false, true, true)]
        [InlineData(0xCE, false, true, true)]
        [InlineData(0xCF, true, true, true)]
        public void ClassifiesFrameTypes(byte marker, bool lossless, bool hierarchical, bool arithmetic)
        {
            var info = JpegHandler.GetInformation(new MemoryStream(JpegHeaderBuilder.Build(startOfFrameMarker: marker)));

            Assert.Equal(lossless, info.IsLossless);
            Assert.Equal(hierarchical, info.IsHierarchical);
            Assert.Equal(arithmetic, info.IsArithmeticCoded);
        }

        [Fact]
        public void HuffmanTableJpgAndArithmeticConditioningAreNotFrames()
        {
            var segments = new[]
            {
                // DHT, JPG and DAC segments whose contents would be read as a 1x1 frame if taken for a start of frame.
                new byte[] { 0xFF, 0xC4, 0x00, 0x08, 0x08, 0x00, 0x01, 0x00, 0x01, 0x01 },
                new byte[] { 0xFF, 0xC8, 0x00, 0x08, 0x08, 0x00, 0x01, 0x00, 0x01, 0x01 },
                new byte[] { 0xFF, 0xCC, 0x00, 0x08, 0x08, 0x00, 0x01, 0x00, 0x01, 0x01 },
            };

            var jpeg = JpegHeaderBuilder.Build(width: 50, height: 40, segmentsBeforeFrame: segments);

            var info = JpegHandler.GetInformation(new MemoryStream(jpeg));

            Assert.Equal(50, info.Width);
            Assert.Equal(40, info.Height);
            Assert.Equal(JpegMarker.StartOfBaselineDctFrame, info.StartOfFrameMarker);
        }

        [Theory]
        [InlineData(0, false)]
        [InlineData(1, false)]
        [InlineData(2, false)]
        [InlineData(0, true)]
        [InlineData(2, true)]
        public void ReadsAdobeMarker(byte transform, bool afterFrame)
        {
            var jpeg = JpegHeaderBuilder.Build(components: 4, adobeTransform: transform, adobeAfterFrame: afterFrame);

            var info = JpegHandler.GetInformation(new MemoryStream(jpeg));

            Assert.True(info.HasAdobeMarker);
            Assert.Equal(transform, info.AdobeColorTransform);
            Assert.Equal(4, info.NumberOfComponents);
        }

        [Fact]
        public void NoAdobeMarker()
        {
            var info = JpegHandler.GetInformation(new MemoryStream(JpegHeaderBuilder.Build(components: 4)));

            Assert.False(info.HasAdobeMarker);
            Assert.Null(info.AdobeColorTransform);
        }

        [Fact]
        public void IgnoresApp14WhichIsNotAdobe()
        {
            var notAdobe = JpegHeaderBuilder.Adobe(0);
            notAdobe[4] = (byte)'X';

            var info = JpegHandler.GetInformation(new MemoryStream(JpegHeaderBuilder.Build(components: 4, segmentsBeforeFrame: new[] { notAdobe })));

            Assert.False(info.HasAdobeMarker);
            Assert.Null(info.AdobeColorTransform);
        }

        [Fact]
        public void SkipsFillBytesAndMarkersWithoutLength()
        {
            var segments = new[]
            {
                // Fill bytes before a TEM marker, then a restart marker, then fill bytes before a comment segment.
                new byte[] { 0xFF, 0xFF, 0xFF, 0x01 },
                new byte[] { 0xFF, 0xD3 },
                new byte[] { 0xFF, 0xFF, 0xFE, 0x00, 0x04, (byte)'h', (byte)'i' },
            };

            var jpeg = JpegHeaderBuilder.Build(width: 77, height: 66, segmentsBeforeFrame: segments);

            var info = JpegHandler.GetInformation(new MemoryStream(jpeg));

            Assert.Equal(77, info.Width);
            Assert.Equal(66, info.Height);
            Assert.Equal(JpegMarker.StartOfBaselineDctFrame, info.StartOfFrameMarker);
        }

        [Fact]
        public void App14ShorterThanTheAdobeSegmentIsSkipped()
        {
            var shortApp14 = new byte[] { 0xFF, 0xEE, 0x00, 0x08, (byte)'A', (byte)'d', (byte)'o', (byte)'b', (byte)'e', 0x00 };

            var jpeg = JpegHeaderBuilder.Build(width: 30, height: 20, components: 4, segmentsBeforeFrame: new[] { shortApp14 });

            var info = JpegHandler.GetInformation(new MemoryStream(jpeg));

            Assert.False(info.HasAdobeMarker);
            Assert.Null(info.AdobeColorTransform);
            Assert.Equal(30, info.Width);
            Assert.Equal(20, info.Height);
        }

        [Theory]
        [InlineData(0xDE, 0xC1)]
        [InlineData(0xDE, 0xC2)]
        [InlineData(0xDF, 0xC0)]
        public void HierarchicalMarkerBeforeTheFrameMakesTheImageHierarchical(byte hierarchicalMarker, byte frameMarker)
        {
            var segment = HierarchicalSegment(hierarchicalMarker);

            var jpeg = JpegHeaderBuilder.Build(startOfFrameMarker: frameMarker, segmentsBeforeFrame: new[] { segment });

            var info = JpegHandler.GetInformation(new MemoryStream(jpeg));

            Assert.True(info.HasHierarchicalMarker);
            Assert.True(info.IsHierarchical);
            Assert.Equal((JpegMarker)frameMarker, info.StartOfFrameMarker);
        }

        [Fact]
        public void SequentialImageIsNotHierarchical()
        {
            var info = JpegHandler.GetInformation(new MemoryStream(JpegHeaderBuilder.Build(startOfFrameMarker: 0xC1)));

            Assert.False(info.HasHierarchicalMarker);
            Assert.False(info.IsHierarchical);
        }

        /// <summary>
        /// A DHP segment (a frame header without a frame) or an EXP segment.
        /// </summary>
        internal static byte[] HierarchicalSegment(byte marker)
        {
            return marker == 0xDE
                ? new byte[] { 0xFF, 0xDE, 0x00, 0x0B, 0x08, 0x00, 0x03, 0x00, 0x04, 0x01, 0x01, 0x11, 0x00 }
                : new byte[] { 0xFF, 0xDF, 0x00, 0x03, 0x11 };
        }

        [Fact]
        public void ReadsFromStreamWhichCannotSeek()
        {
            var jpeg = JpegHeaderBuilder.Build(width: 123, height: 45, components: 4, adobeTransform: 2);

            var info = JpegHandler.GetInformation(new NonSeekableStream(jpeg));

            Assert.Equal(123, info.Width);
            Assert.Equal(45, info.Height);
            Assert.True(info.HasAdobeMarker);
            Assert.Equal((byte)2, info.AdobeColorTransform);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        public void SegmentLengthLessThanTwoThrows(byte length)
        {
            var segment = new byte[] { 0xFF, 0xE1, 0x00, length };

            var jpeg = JpegHeaderBuilder.Build(segmentsBeforeFrame: new[] { segment });

            Assert.Throws<InvalidOperationException>(() => JpegHandler.GetInformation(new MemoryStream(jpeg)));
        }

        [Fact]
        public void StartOfFrameTooShortForComponentsThrows()
        {
            var jpeg = JpegHeaderBuilder.Build(components: 3);

            // Find the start of frame and declare a length which only covers 2 components.
            var index = FindMarker(jpeg, 0xC0);
            jpeg[index + 3] = 8 + (3 * 2);

            Assert.Throws<InvalidOperationException>(() => JpegHandler.GetInformation(new MemoryStream(jpeg)));
        }

        [Fact]
        public void TruncatedStartOfFrameThrows()
        {
            var jpeg = JpegHeaderBuilder.Build();

            var index = FindMarker(jpeg, 0xC0);
            var truncated = jpeg.Take(index + 7).ToArray();

            Assert.Throws<InvalidOperationException>(() => JpegHandler.GetInformation(new MemoryStream(truncated)));
        }

        [Fact]
        public void TruncatedSegmentBeforeFrameThrows()
        {
            var jpeg = new byte[] { 0xFF, 0xD8, 0xFF, 0xE1, 0x01, 0x00, 0x01, 0x02 };

            Assert.Throws<InvalidOperationException>(() => JpegHandler.GetInformation(new MemoryStream(jpeg)));
            Assert.Throws<InvalidOperationException>(() => JpegHandler.GetInformation(new NonSeekableStream(jpeg)));
        }

        [Fact]
        public void NoFrameBeforeScanThrows()
        {
            var jpeg = new byte[] { 0xFF, 0xD8, 0xFF, 0xDA, 0x00, 0x02, 0x00, 0xFF, 0xC0, 0x00, 0x0B, 0x08, 0x00, 0x01, 0x00, 0x01, 0x01, 0x01, 0x11, 0x00, 0xFF, 0xD9 };

            var ex = Assert.Throws<InvalidOperationException>(() => JpegHandler.GetInformation(new MemoryStream(jpeg)));
            Assert.Contains("width and height could not be determined", ex.Message);
        }

        private static int FindMarker(byte[] jpeg, byte marker)
        {
            for (var i = 0; i < jpeg.Length - 1; i++)
            {
                if (jpeg[i] == 0xFF && jpeg[i + 1] == marker)
                {
                    return i;
                }
            }

            throw new InvalidOperationException($"Marker {marker:X2} not found.");
        }

        private static byte[] LoadJpg(string name)
        {
            var baseFolder = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory);
            var JpgFilesFolder = Path.Combine(baseFolder, "..", "..", "..", "Images", "Files", "Jpg"); ;
            var JpgFilePath = Path.Combine(JpgFilesFolder, name);
            return File.ReadAllBytes(JpgFilePath); 
        }
    }
}
