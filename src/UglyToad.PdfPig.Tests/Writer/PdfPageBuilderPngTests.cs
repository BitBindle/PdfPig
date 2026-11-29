namespace UglyToad.PdfPig.Tests.Writer
{
    using UglyToad.PdfPig.Content;
    using UglyToad.PdfPig.Core;
    using UglyToad.PdfPig.Tests.Images;
    using UglyToad.PdfPig.Tokens;
    using UglyToad.PdfPig.Writer;

    public class PdfPageBuilderPngTests
    {
        public static IEnumerable<object[]> AllColorTypesAndBitDepths()
        {
            foreach (var bitDepth in new byte[] { 1, 2, 4, 8, 16 })
            {
                yield return [TestPngEncoder.Gray, bitDepth];
            }

            foreach (var bitDepth in new byte[] { 1, 2, 4, 8 })
            {
                yield return [TestPngEncoder.Palette, bitDepth];
            }

            foreach (var colorType in new[] { TestPngEncoder.Rgb, TestPngEncoder.GrayAlpha, TestPngEncoder.Rgba })
            {
                foreach (var bitDepth in new byte[] { 8, 16 })
                {
                    yield return [colorType, bitDepth];
                }
            }
        }

        [Theory]
        [MemberData(nameof(AllColorTypesAndBitDepths))]
        public void WritesTheColorSpaceAndSamplesOfThePng(byte colorType, byte bitDepth)
        {
            foreach (var interlaced in new[] { false, true })
            {
                var source = CreateImage(13, 7, colorType, bitDepth, interlaced, transparentPalette: false);

                var image = AddAndReadBack(source.Bytes, new PdfDocumentBuilder());

                Assert.Equal(bitDepth, image.BitsPerComponent);

                var colorSpace = image.ImageDictionary.Data[NameToken.ColorSpace.Data];
                var colorComponents = 1;
                switch (colorType)
                {
                    case TestPngEncoder.Gray:
                    case TestPngEncoder.GrayAlpha:
                        Assert.Equal(NameToken.Devicegray, colorSpace);
                        break;
                    case TestPngEncoder.Rgb:
                    case TestPngEncoder.Rgba:
                        Assert.Equal(NameToken.Devicergb, colorSpace);
                        colorComponents = 3;
                        break;
                    case TestPngEncoder.Palette:
                        var array = Assert.IsType<ArrayToken>(colorSpace);
                        Assert.Equal(NameToken.Indexed, array[0]);
                        Assert.Equal(NameToken.Devicergb, array[1]);
                        Assert.Equal((1 << bitDepth) - 1, ((NumericToken)array[2]).Int);
                        Assert.Equal(source.Palette, ((HexToken)array[3]).Bytes.ToArray());
                        break;
                }

                var hasAlpha = colorType == TestPngEncoder.GrayAlpha || colorType == TestPngEncoder.Rgba;
                Assert.Equal(hasAlpha, image.ImageDictionary.ContainsKey(NameToken.Smask));

                var spp = TestPngEncoder.SamplesPerPixel(colorType);
                AssertSamples(image, source, bitDepth, colorComponents, sourceOffset: 0, spp, reduceTo8Bits: false);

                if (hasAlpha)
                {
                    var mask = image.MaskImage;
                    Assert.NotNull(mask);
                    Assert.Equal(bitDepth, mask.BitsPerComponent);
                    AssertSamples(mask, source, bitDepth, 1, sourceOffset: spp - 1, spp, reduceTo8Bits: false);
                }
            }
        }

        [Fact]
        public void PaletteWithTransparencyGetsAnEightBitSoftMask()
        {
            var source = CreateImage(10, 5, TestPngEncoder.Palette, 2, interlaced: false, transparentPalette: true);

            var image = AddAndReadBack(source.Bytes, new PdfDocumentBuilder());

            Assert.Equal(2, image.BitsPerComponent);
            Assert.IsType<ArrayToken>(image.ImageDictionary.Data[NameToken.ColorSpace.Data]);

            var mask = image.MaskImage;
            Assert.NotNull(mask);
            Assert.Equal(8, mask.BitsPerComponent);
            Assert.True(mask.TryGetBytesAsMemory(out var maskBytes));

            for (var i = 0; i < source.Samples.Length; i++)
            {
                var expected = source.Samples[i] < source.Transparency.Length ? source.Transparency[source.Samples[i]] : 255;
                Assert.Equal(expected, maskBytes.Span[i]);
            }
        }

        [Fact]
        public void PaletteIndexOutsideThePaletteIsRefused()
        {
            var bytes = TestPngEncoder.Encode(2, 2, 1, TestPngEncoder.Palette, [0, 1, 1, 0], interlaced: false, plte: [10, 20, 30]);

            using var builder = new PdfDocumentBuilder();
            var page = builder.AddPage(PageSize.A4);

            var exception = Assert.Throws<InvalidOperationException>(() => page.AddPng(bytes, new PdfRectangle(0, 0, 10, 10)));
            Assert.Contains("palette index 1", exception.Message);
        }

        [Theory]
        [InlineData(TestPngEncoder.Gray)]
        [InlineData(TestPngEncoder.Rgba)]
        public void SixteenBitsAreReducedToEightBeforePdf15(byte colorType)
        {
            var source = CreateImage(9, 4, colorType, 16, interlaced: false, transparentPalette: false);

            var image = AddAndReadBack(source.Bytes, new PdfDocumentBuilder(1.4));

            Assert.Equal(8, image.BitsPerComponent);

            var spp = TestPngEncoder.SamplesPerPixel(colorType);
            var colorComponents = colorType == TestPngEncoder.Gray ? 1 : 3;
            AssertSamples(image, source, 8, colorComponents, sourceOffset: 0, spp, reduceTo8Bits: true);

            if (colorType == TestPngEncoder.Rgba)
            {
                Assert.Equal(8, image.MaskImage.BitsPerComponent);
                AssertSamples(image.MaskImage, source, 8, 1, sourceOffset: 3, spp, reduceTo8Bits: true);
            }
        }

        [Fact]
        public void PdfA1HasNoSoftMaskAndEightBits()
        {
            var source = CreateImage(9, 4, TestPngEncoder.Rgba, 16, interlaced: true, transparentPalette: false);

            var image = AddAndReadBack(source.Bytes, new PdfDocumentBuilder { ArchiveStandard = PdfAStandard.A1B });

            Assert.Equal(8, image.BitsPerComponent);
            Assert.False(image.ImageDictionary.ContainsKey(NameToken.Smask));
            AssertSamples(image, source, 8, 3, sourceOffset: 0, 4, reduceTo8Bits: true);
        }

#if NET
        [Theory]
        [InlineData(false, 2)]
        [InlineData(true, 4)]
        public void MemoryIsAFewCopiesOfTheImage(bool noise, int maximumCopies)
        {
            const int width = 3000;
            const int height = 2000;
            var samples = new int[width * height];
            var random = new Random(42);
            for (var i = 0; i < samples.Length; i++)
            {
                samples[i] = noise ? random.Next(256) : (i * 7 + i / width) & 0xFF;
            }

            var pngBytes = TestPngEncoder.Encode(width, height, 8, TestPngEncoder.Gray, samples, interlaced: false);

            // Write into a stream large enough from the start, so the growth of the document's own buffer is not measured.
            using var output = new MemoryStream(64 * 1024 * 1024);
            using var builder = new PdfDocumentBuilder(output);
            var page = builder.AddPage(PageSize.A4);

            // Warm up, so the measurement does not include one-time allocations.
            page.AddPng(TestPngEncoder.Encode(8, 8, 8, TestPngEncoder.Gray, new int[64], interlaced: false), new PdfRectangle(0, 0, 10, 10));

            var decodedSize = (long)(width + 1) * height;

            var before = GC.GetAllocatedBytesForCurrentThread();
            page.AddPng(pngBytes, new PdfRectangle(0, 0, 100, 100));
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            // One decoded copy, plus the compressed input and output. Data which compresses well needs little more than
            // the decoded copy, noise compresses to about its own size, so the compressed copies are as large as the image.
            // Before, AddPng held the decoded data, a 3 byte RGB copy of each pixel and copies of both while compressing,
            // in buffers which grew by doubling (about 13 and 34 copies for these images).
            Assert.True(allocated < decodedSize * maximumCopies, $"AddPng allocated {allocated} bytes for {decodedSize} bytes of decoded data.");
        }
#endif

        private static void AssertSamples(IPdfImage image, TestImage source, int bitsPerComponent, int components, int sourceOffset, int sourceSamplesPerPixel, bool reduceTo8Bits)
        {
            Assert.Equal(source.Width, image.WidthInSamples);
            Assert.Equal(source.Height, image.HeightInSamples);
            Assert.True(image.TryGetBytesAsMemory(out var memory));
            var bytes = memory.Span;

            var rowBytes = (source.Width * components * bitsPerComponent + 7) / 8;
            for (var y = 0; y < source.Height; y++)
            {
                for (var x = 0; x < source.Width; x++)
                {
                    for (var c = 0; c < components; c++)
                    {
                        var expected = source.Samples[((y * source.Width) + x) * sourceSamplesPerPixel + sourceOffset + c];
                        if (reduceTo8Bits)
                        {
                            expected = ((expected * 255) + 32767) / 65535;
                        }

                        var bit = ((x * components) + c) * bitsPerComponent;
                        var index = (y * rowBytes) + (bit / 8);
                        int actual;
                        if (bitsPerComponent == 16)
                        {
                            actual = (bytes[index] << 8) | bytes[index + 1];
                        }
                        else
                        {
                            actual = (bytes[index] >> (8 - bitsPerComponent - (bit % 8))) & ((1 << bitsPerComponent) - 1);
                        }

                        Assert.True(expected == actual, $"Sample {c} of pixel ({x}, {y}): expected {expected}, got {actual}.");
                    }
                }
            }
        }

        private static IPdfImage AddAndReadBack(byte[] pngBytes, PdfDocumentBuilder builder)
        {
            byte[] pdf;
            using (builder)
            {
                var page = builder.AddPage(PageSize.A4);
                page.AddPng(pngBytes, new PdfRectangle(0, 0, 100, 100));
                pdf = builder.Build();
            }

            using (var document = PdfDocument.Open(pdf))
            {
                return document.GetPage(1).GetImages().Single();
            }
        }

        private static TestImage CreateImage(int width, int height, byte colorType, byte bitDepth, bool interlaced, bool transparentPalette)
        {
            var spp = TestPngEncoder.SamplesPerPixel(colorType);
            var random = new Random(width * 1000 + height * 100 + colorType * 10 + bitDepth);
            var max = (1 << bitDepth) - 1;
            var samples = new int[width * height * spp];
            for (var i = 0; i < samples.Length; i++)
            {
                samples[i] = random.Next(max + 1);
            }

            byte[] palette = null;
            byte[] transparency = null;
            if (colorType == TestPngEncoder.Palette)
            {
                palette = new byte[(max + 1) * 3];
                random.NextBytes(palette);

                if (transparentPalette)
                {
                    transparency = [0, 100];
                }
            }

            var bytes = TestPngEncoder.Encode(width, height, bitDepth, colorType, samples, interlaced, palette, transparency);
            return new TestImage(width, height, samples, palette, transparency, bytes);
        }

        private sealed record TestImage(int Width, int Height, int[] Samples, byte[] Palette, byte[] Transparency, byte[] Bytes);
    }
}
