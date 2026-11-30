namespace UglyToad.PdfPig.Tests.Writer
{
    using UglyToad.PdfPig.Content;
    using UglyToad.PdfPig.Core;
    using UglyToad.PdfPig.Filters;
    using UglyToad.PdfPig.Images.Png;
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

        [Theory]
        [InlineData(TestPngEncoder.Gray, 1)]
        [InlineData(TestPngEncoder.Gray, 2)]
        [InlineData(TestPngEncoder.Gray, 4)]
        [InlineData(TestPngEncoder.Gray, 8)]
        [InlineData(TestPngEncoder.Rgb, 8)]
        public void KeyColorOfTransparencyChunkIsAColorKeyMask(byte colorType, byte bitDepth)
        {
            foreach (var interlaced in new[] { false, true })
            {
                var source = CreateImageWithKeyColor(11, 6, colorType, bitDepth, interlaced, out var key);

                var image = AddAndReadBack(source.Bytes, new PdfDocumentBuilder());

                Assert.Equal(bitDepth, image.BitsPerComponent);
                Assert.False(image.ImageDictionary.ContainsKey(NameToken.Smask));

                // A color key mask: the minimum and the maximum of each component are the key sample, so exactly the
                // pixels whose (unchanged) samples equal the key are masked.
                var mask = Assert.IsType<ArrayToken>(image.ImageDictionary.Data[NameToken.Mask.Data]);
                Assert.Equal(key.Length * 2, mask.Length);
                for (var c = 0; c < key.Length; c++)
                {
                    Assert.Equal(key[c], ((NumericToken)mask[c * 2]).Int);
                    Assert.Equal(key[c], ((NumericToken)mask[(c * 2) + 1]).Int);
                }

                var spp = TestPngEncoder.SamplesPerPixel(colorType);
                AssertSamples(image, source, bitDepth, spp, sourceOffset: 0, spp, reduceTo8Bits: false);
            }
        }

        [Theory]
        [InlineData(TestPngEncoder.Gray, 1.7, false, 16)]
        [InlineData(TestPngEncoder.Rgb, 1.7, false, 16)]
        [InlineData(TestPngEncoder.Gray, 1.4, false, 8)]
        [InlineData(TestPngEncoder.Rgb, 1.4, false, 8)]
        [InlineData(TestPngEncoder.Gray, 1.7, true, 8)]
        [InlineData(TestPngEncoder.Rgb, 1.7, true, 8)]
        [InlineData(TestPngEncoder.Gray, 1.7, false, 16, true)]
        [InlineData(TestPngEncoder.Rgb, 1.4, false, 8, true)]
        public void SixteenBitKeyColorIsAnExplicitMask(byte colorType, double version, bool pdfA1, int expectedBitsPerComponent, bool interlaced = false)
        {
            var spp = TestPngEncoder.SamplesPerPixel(colorType);
            var key = new[] { 0x1234, 0x8000, 0xF0F0 }.Take(spp).ToArray();

            // The second pixel differs from the key only below 8 bits: each of its components reduces to the same 8 bits as
            // the key component, so a color key mask on the reduced samples would mask it too, and so would a reader which
            // compares a 16-bit color key with 8-bit samples.
            var nearKey = key.Select(k => k + 1).ToArray();
            for (var c = 0; c < spp; c++)
            {
                Assert.Equal(((key[c] * 255) + 32767) / 65535, ((nearKey[c] * 255) + 32767) / 65535);
            }

            var source = CreateImageWithKeyColor(13, 5, colorType, 16, interlaced, key, nearKey);

            var builder = pdfA1 ? new PdfDocumentBuilder { ArchiveStandard = PdfAStandard.A1B } : new PdfDocumentBuilder(version);

            var pdf = Build(source.Bytes, builder);
            using var document = PdfDocument.Open(pdf);
            var image = document.GetPage(1).GetImages().Single();

            Assert.Equal(expectedBitsPerComponent, image.BitsPerComponent);
            Assert.False(image.ImageDictionary.ContainsKey(NameToken.Smask));
            AssertSamples(image, source, expectedBitsPerComponent, spp, sourceOffset: 0, spp, reduceTo8Bits: expectedBitsPerComponent == 8);

            var mask = Assert.IsType<StreamToken>(image.ImageDictionary.Data[NameToken.Mask.Data]);
            Assert.NotNull(image.MaskImage);
            Assert.Equal(BooleanToken.True, mask.StreamDictionary.Data[NameToken.ImageMask.Data]);
            Assert.Equal(1, ((NumericToken)mask.StreamDictionary.Data[NameToken.BitsPerComponent.Data]).Int);
            Assert.Equal(source.Width, ((NumericToken)mask.StreamDictionary.Data[NameToken.Width.Data]).Int);
            Assert.Equal(source.Height, ((NumericToken)mask.StreamDictionary.Data[NameToken.Height.Data]).Int);
            Assert.False(mask.StreamDictionary.ContainsKey(NameToken.ColorSpace));

            var maskBytes = mask.Decode(DefaultFilterProvider.Instance).Span;
            var rowBytes = (source.Width + 7) / 8;
            Assert.Equal(rowBytes * source.Height, maskBytes.Length);

            var keyPixels = 0;
            for (var y = 0; y < source.Height; y++)
            {
                for (var x = 0; x < source.Width; x++)
                {
                    var pixel = (y * source.Width) + x;
                    var isKey = Enumerable.Range(0, spp).All(c => source.Samples[(pixel * spp) + c] == key[c]);
                    keyPixels += isKey ? 1 : 0;

                    var bit = (maskBytes[(y * rowBytes) + (x / 8)] >> (7 - (x % 8))) & 1;
                    Assert.True((isKey ? 1 : 0) == bit, $"Mask bit of pixel ({x}, {y}): expected {(isKey ? 1 : 0)}, got {bit}.");
                }
            }

            Assert.True(keyPixels > 0);

            // Reading the image back as a PNG makes only the key pixels transparent.
            Assert.True(image.TryGetPng(out var pngBytes));
            var png = Png.Open(pngBytes);
            for (var y = 0; y < source.Height; y++)
            {
                for (var x = 0; x < source.Width; x++)
                {
                    var pixel = (y * source.Width) + x;
                    var isKey = Enumerable.Range(0, spp).All(c => source.Samples[(pixel * spp) + c] == key[c]);
                    Assert.True((isKey ? 0 : 255) == png.GetPixel(x, y).A, $"Alpha of pixel ({x}, {y}): expected {(isKey ? 0 : 255)}, got {png.GetPixel(x, y).A}.");
                }
            }
        }

        [Fact]
        public void PdfA1KeyColorIsAColorKeyMask()
        {
            var source = CreateImageWithKeyColor(7, 3, TestPngEncoder.Rgb, 8, interlaced: false, out var key);

            var image = AddAndReadBack(source.Bytes, new PdfDocumentBuilder { ArchiveStandard = PdfAStandard.A1B });

            Assert.False(image.ImageDictionary.ContainsKey(NameToken.Smask));
            var mask = Assert.IsType<ArrayToken>(image.ImageDictionary.Data[NameToken.Mask.Data]);
            Assert.Equal(key.SelectMany(k => new[] { k, k }), mask.Data.Select(t => ((NumericToken)t).Int));
        }

        [Fact]
        public void KeySampleAboveTheBitDepthIsMaskedToTheBitDepth()
        {
            var samples = Enumerable.Range(0, 4 * 3).Select(i => i % 16).ToArray();
            var bytes = TestPngEncoder.Encode(4, 3, 4, TestPngEncoder.Gray, samples, interlaced: false, trns: [0, 0x13]);

            var image = AddAndReadBack(bytes, new PdfDocumentBuilder());

            var mask = Assert.IsType<ArrayToken>(image.ImageDictionary.Data[NameToken.Mask.Data]);
            Assert.Equal(new[] { 3, 3 }, mask.Data.Select(t => ((NumericToken)t).Int));
        }

        [Theory]
        [InlineData(TestPngEncoder.Gray, 8, new byte[] { 0, 1, 0, 2, 0, 3 })] // RGB length for a gray image.
        [InlineData(TestPngEncoder.Rgb, 8, new byte[] { 0, 1 })] // Gray length for an RGB image.
        [InlineData(TestPngEncoder.GrayAlpha, 8, new byte[] { 0, 1 })] // Not allowed with an alpha channel.
        [InlineData(TestPngEncoder.Rgba, 8, new byte[] { 0, 1, 0, 2, 0, 3 })]
        public void InvalidTransparencyChunkIsIgnored(byte colorType, byte bitDepth, byte[] trns)
        {
            var spp = TestPngEncoder.SamplesPerPixel(colorType);
            var samples = Enumerable.Range(0, 4 * 3 * spp).Select(i => i % (1 << bitDepth)).ToArray();
            var bytes = TestPngEncoder.Encode(4, 3, bitDepth, colorType, samples, interlaced: false, trns: trns);

            var image = AddAndReadBack(bytes, new PdfDocumentBuilder());

            Assert.False(image.ImageDictionary.ContainsKey(NameToken.Mask));
            var hasAlpha = colorType == TestPngEncoder.GrayAlpha || colorType == TestPngEncoder.Rgba;
            Assert.Equal(hasAlpha, image.ImageDictionary.ContainsKey(NameToken.Smask));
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
            using (var document = PdfDocument.Open(Build(pngBytes, builder)))
            {
                return document.GetPage(1).GetImages().Single();
            }
        }

        private static byte[] Build(byte[] pngBytes, PdfDocumentBuilder builder)
        {
            using (builder)
            {
                var page = builder.AddPage(PageSize.A4);
                page.AddPng(pngBytes, new PdfRectangle(0, 0, 100, 100));
                return builder.Build();
            }
        }

        /// <summary>
        /// A grayscale or RGB image with a tRNS key color, which is the color of the first pixel and of about a quarter of the others.
        /// </summary>
        private static TestImage CreateImageWithKeyColor(int width, int height, byte colorType, byte bitDepth, bool interlaced, out int[] key)
        {
            var source = CreateImage(width, height, colorType, bitDepth, interlaced, transparentPalette: false);
            key = source.Samples.Take(TestPngEncoder.SamplesPerPixel(colorType)).ToArray();
            return CreateImageWithKeyColor(width, height, colorType, bitDepth, interlaced, key, secondPixel: null);
        }

        /// <summary>
        /// A grayscale or RGB image with the tRNS key color <paramref name="key"/>, which is the color of the first pixel and of
        /// about a quarter of the others, and optionally the given color for the second pixel.
        /// </summary>
        private static TestImage CreateImageWithKeyColor(int width, int height, byte colorType, byte bitDepth, bool interlaced, int[] key, int[] secondPixel)
        {
            var source = CreateImage(width, height, colorType, bitDepth, interlaced, transparentPalette: false);
            var spp = TestPngEncoder.SamplesPerPixel(colorType);
            var samples = source.Samples;

            for (var pixel = 0; pixel < width * height; pixel += 4)
            {
                Array.Copy(key, 0, samples, pixel * spp, spp);
            }

            if (secondPixel != null)
            {
                Array.Copy(secondPixel, 0, samples, spp, spp);
            }

            var bytes = TestPngEncoder.Encode(width, height, bitDepth, colorType, samples, interlaced, trns: KeyChunk(key));
            return source with { Bytes = bytes };
        }

        private static byte[] KeyChunk(int[] key) => key.SelectMany(k => new[] { (byte)(k >> 8), (byte)k }).ToArray();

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
