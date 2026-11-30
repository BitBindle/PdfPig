namespace UglyToad.PdfPig.Tests.Images
{
    using UglyToad.PdfPig.Images.Png;

    public class PngDecoderTests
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

        public static IEnumerable<object[]> EightAndSixteenBitColorTypes()
        {
            foreach (var colorType in new[] { TestPngEncoder.Gray, TestPngEncoder.Rgb, TestPngEncoder.GrayAlpha, TestPngEncoder.Rgba })
            {
                foreach (var bitDepth in new byte[] { 8, 16 })
                {
                    yield return [colorType, bitDepth];
                }
            }
        }

        private static readonly (int width, int height)[] Sizes =
        [
            (1, 1),
            (10, 3),
            (13, 11),
            (3, 17),
            (17, 3),
            (8, 8),
            (33, 9)
        ];

        [Theory]
        [InlineData(1, 8)]
        [InlineData(1, 10)]
        [InlineData(1, 13)]
        [InlineData(2, 8)]
        [InlineData(2, 10)]
        [InlineData(2, 13)]
        [InlineData(4, 8)]
        [InlineData(4, 10)]
        [InlineData(4, 13)]
        [InlineData(8, 10)]
        [InlineData(16, 10)]
        public void GrayscaleSamplesAreScaledToEightBits(byte bitDepth, int width)
        {
            const int height = 5;
            var samples = CreateSamples(width, height, 1, bitDepth, seed: width * bitDepth);

            var png = Png.Open(TestPngEncoder.Encode(width, height, bitDepth, TestPngEncoder.Gray, samples, interlaced: false));

            AssertPixelsMatchSource(png, TestPngEncoder.Gray, bitDepth, samples, palette: null, trns: null);
        }

        [Fact]
        public void LargeOneBitGrayscaleDoesNotReadPastTheData()
        {
            const int width = 1001;
            const int height = 300;
            var samples = CreateSamples(width, height, 1, 1, seed: 1);

            var png = Png.Open(TestPngEncoder.Encode(width, height, 1, TestPngEncoder.Gray, samples, interlaced: false));

            AssertPixelsMatchSource(png, TestPngEncoder.Gray, 1, samples, palette: null, trns: null);
        }

        [Theory]
        [InlineData(1, 10)]
        [InlineData(1, 3)]
        [InlineData(1, 16)]
        [InlineData(2, 10)]
        [InlineData(2, 3)]
        [InlineData(2, 16)]
        [InlineData(4, 10)]
        [InlineData(4, 3)]
        [InlineData(4, 16)]
        [InlineData(8, 10)]
        public void PaletteRowsStartAtTheRightByte(byte bitDepth, int width)
        {
            const int height = 4;
            var samples = CreateSamples(width, height, 1, bitDepth, seed: width + bitDepth);
            var palette = CreatePalette(1 << bitDepth);

            var png = Png.Open(TestPngEncoder.Encode(width, height, bitDepth, TestPngEncoder.Palette, samples, interlaced: false, plte: palette));

            AssertPixelsMatchSource(png, TestPngEncoder.Palette, bitDepth, samples, palette, trns: null);
        }

        [Fact]
        public void PaletteWithTransparencyGivesAlpha()
        {
            const int width = 10;
            const int height = 3;
            var samples = CreateSamples(width, height, 1, 2, seed: 3);
            var palette = CreatePalette(4);
            var trns = new byte[] { 0, 128 };

            var png = Png.Open(TestPngEncoder.Encode(width, height, 2, TestPngEncoder.Palette, samples, interlaced: true, plte: palette, trns: trns));

            Assert.True(png.HasAlphaChannel);
            AssertPixelsMatchSource(png, TestPngEncoder.Palette, 2, samples, palette, trns);
        }

        [Theory]
        [MemberData(nameof(AllColorTypesAndBitDepths))]
        public void InterlacedImageGivesTheSamePixelsAsNonInterlaced(byte colorType, byte bitDepth)
        {
            foreach (var (width, height) in Sizes)
            {
                var spp = TestPngEncoder.SamplesPerPixel(colorType);
                var samples = CreateSamples(width, height, spp, bitDepth, seed: width * 31 + height);
                var palette = colorType == TestPngEncoder.Palette ? CreatePalette(1 << bitDepth) : null;

                var plain = Png.Open(TestPngEncoder.Encode(width, height, bitDepth, colorType, samples, interlaced: false, plte: palette));
                var interlaced = Png.Open(TestPngEncoder.Encode(width, height, bitDepth, colorType, samples, interlaced: true, plte: palette));

                for (var y = 0; y < height; y++)
                {
                    for (var x = 0; x < width; x++)
                    {
                        var expected = plain.GetPixel(x, y);
                        var actual = interlaced.GetPixel(x, y);
                        Assert.True(expected == actual, $"{width}x{height} pixel ({x}, {y}): expected {expected}, got {actual}.");
                    }
                }

                if (colorType == TestPngEncoder.Gray || colorType == TestPngEncoder.Palette)
                {
                    AssertPixelsMatchSource(interlaced, colorType, bitDepth, samples, palette, trns: null);
                }
            }
        }

        [Theory]
        [MemberData(nameof(EightAndSixteenBitColorTypes))]
        public void EightAndSixteenBitImagesMatchTheSource(byte colorType, byte bitDepth)
        {
            const int width = 13;
            const int height = 11;
            var spp = TestPngEncoder.SamplesPerPixel(colorType);
            var samples = CreateSamples(width, height, spp, bitDepth, seed: colorType * 100 + bitDepth);

            foreach (var interlaced in new[] { false, true })
            {
                var png = Png.Open(TestPngEncoder.Encode(width, height, bitDepth, colorType, samples, interlaced));

                for (var y = 0; y < height; y++)
                {
                    for (var x = 0; x < width; x++)
                    {
                        var pixel = png.GetPixel(x, y);
                        var start = (y * width + x) * spp;

                        // Only compare the high byte, the library rounds some 16-bit samples and truncates others.
                        int High(int s) => bitDepth == 16 ? samples[start + s] >> 8 : samples[start + s];

                        var (r, g, b, a) = colorType switch
                        {
                            TestPngEncoder.Gray => (High(0), High(0), High(0), 255),
                            TestPngEncoder.GrayAlpha => (High(0), High(0), High(0), High(1)),
                            TestPngEncoder.Rgb => (High(0), High(1), High(2), 255),
                            _ => (High(0), High(1), High(2), High(3)),
                        };

                        var tolerance = bitDepth == 16 ? 1 : 0;
                        Assert.InRange(pixel.R, r - tolerance, r + tolerance);
                        Assert.InRange(pixel.G, g - tolerance, g + tolerance);
                        Assert.InRange(pixel.B, b - tolerance, b + tolerance);
                        Assert.InRange(pixel.A, a - tolerance, a + tolerance);
                    }
                }
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TruncatedImageDataThrowsAClearException(bool interlaced)
        {
            const int width = 10;
            const int height = 10;
            var samples = CreateSamples(width, height, 1, 8, seed: 5);
            var full = TestPngEncoder.Encode(width, height, 8, TestPngEncoder.Gray, samples, interlaced);

            // Re-encode with only the first rows of data.
            var shortSamples = samples.Take(width * 3).ToArray();
            var truncated = TestPngEncoder.Encode(width, 3, 8, TestPngEncoder.Gray, shortSamples, interlaced);

            // Give the short image the IHDR (data and CRC, after the 8 byte signature and 8 byte chunk header)
            // of the full image, so it claims 10 rows but only has the data for 3.
            Array.Copy(full, 16, truncated, 16, 13 + 4);

            var exception = Assert.Throws<InvalidOperationException>(() => Png.Open(truncated));
            Assert.Contains("too short", exception.Message);
        }

#if NET
        [Fact]
        public void HugeSizeWithLittleDataThrowsBeforeAllocating()
        {
            var bytes = TestPngEncoder.Encode(4, 4, 8, TestPngEncoder.Gray, new int[16], interlaced: false);

            // Claim 30000 x 30000 pixels: replace the width and height in the IHDR and fix its CRC.
            WriteInt(bytes, 16, 30000);
            WriteInt(bytes, 20, 30000);
            WriteInt(bytes, 29, (int)TestCrc(bytes, 12, 17));

            var before = GC.GetAllocatedBytesForCurrentThread();
            var exception = Assert.Throws<InvalidOperationException>(() => Png.Open(bytes));
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.Contains("too short", exception.Message);
            Assert.True(allocated < 1_000_000, $"Opening the PNG allocated {allocated} bytes.");
        }

        private static void WriteInt(byte[] buffer, int offset, int value)
        {
            buffer[offset] = (byte)(value >> 24);
            buffer[offset + 1] = (byte)(value >> 16);
            buffer[offset + 2] = (byte)(value >> 8);
            buffer[offset + 3] = (byte)value;
        }

        private static uint TestCrc(byte[] data, int offset, int length)
        {
            var crc = 0xFFFFFFFFu;
            for (var i = offset; i < offset + length; i++)
            {
                crc ^= data[i];
                for (var k = 0; k < 8; k++)
                {
                    crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
                }
            }

            return crc ^ 0xFFFFFFFFu;
        }
#endif

        [Fact]
        public void PaletteImageWithoutPaletteThrows()
        {
            var samples = CreateSamples(4, 4, 1, 8, seed: 9);
            var bytes = TestPngEncoder.Encode(4, 4, 8, TestPngEncoder.Palette, samples, interlaced: false);

            var exception = Assert.Throws<InvalidOperationException>(() => Png.Open(bytes));
            Assert.Contains("PLTE", exception.Message);
        }

        [Fact]
        public void PaletteIndexOutsideThePaletteThrowsAClearException()
        {
            var samples = new[] { 0, 1, 1, 0 };
            var bytes = TestPngEncoder.Encode(2, 2, 1, TestPngEncoder.Palette, samples, interlaced: false, plte: [10, 20, 30]);

            var png = Png.Open(bytes);

            Assert.Equal(new Pixel(10, 20, 30, 255, false), png.GetPixel(0, 0));
            var exception = Assert.Throws<InvalidOperationException>(() => png.GetPixel(1, 0));
            Assert.Contains("palette index 1", exception.Message);
        }

        [Fact]
        public void TransparencyLongerThanThePaletteIsIgnoredAfterTheLastEntry()
        {
            var samples = new[] { 0, 1, 1, 0 };
            var bytes = TestPngEncoder.Encode(2, 2, 1, TestPngEncoder.Palette, samples, interlaced: false, plte: [10, 20, 30, 40, 50, 60], trns: [7, 8, 9]);

            var png = Png.Open(bytes);

            Assert.Equal(new Pixel(10, 20, 30, 7, false), png.GetPixel(0, 0));
            Assert.Equal(new Pixel(40, 50, 60, 8, false), png.GetPixel(1, 0));
        }

        [Theory]
        [InlineData(TestPngEncoder.Gray, 2)]
        [InlineData(TestPngEncoder.Gray, 8)]
        [InlineData(TestPngEncoder.Gray, 16)]
        [InlineData(TestPngEncoder.Rgb, 8)]
        [InlineData(TestPngEncoder.Rgb, 16)]
        public void KeyColorOfTransparencyChunkIsFullyTransparent(byte colorType, byte bitDepth)
        {
            var spp = TestPngEncoder.SamplesPerPixel(colorType);
            var max = (1 << bitDepth) - 1;

            // The second pixel differs from the key only in its last sample.
            var key = new[] { 1, max, 0 }.Take(spp).ToArray();
            var other = key.ToArray();
            other[spp - 1] = 2;
            var samples = key.Concat(other).Concat(key).Concat(other).ToArray();

            var trns = key.SelectMany(k => new[] { (byte)(k >> 8), (byte)k }).ToArray();
            var png = Png.Open(TestPngEncoder.Encode(2, 2, bitDepth, colorType, samples, interlaced: false, trns: trns));

            Assert.True(png.HasAlphaChannel);
            Assert.Equal(key.Select(k => (ushort)k), png.Data.TransparentColor);
            Assert.Equal(0, png.GetPixel(0, 0).A);
            Assert.Equal(255, png.GetPixel(1, 0).A);
            Assert.Equal(0, png.GetPixel(0, 1).A);
            Assert.Equal(255, png.GetPixel(1, 1).A);
        }

        [Theory]
        [InlineData(TestPngEncoder.Gray, 1, new byte[] { 0, 2 }, 0)] // As libpng does, only the low bit is used.
        [InlineData(TestPngEncoder.Gray, 4, new byte[] { 0, 0x13 }, 3)]
        [InlineData(TestPngEncoder.Gray, 8, new byte[] { 1, 5 }, 5)]
        public void KeySampleAboveTheBitDepthIsMaskedToTheBitDepth(byte colorType, byte bitDepth, byte[] trns, int key)
        {
            var samples = new[] { key, key == 0 ? 1 : 0 };
            var png = Png.Open(TestPngEncoder.Encode(2, 1, bitDepth, colorType, samples, interlaced: false, trns: trns));

            Assert.Equal(new[] { (ushort)key }, png.Data.TransparentColor);
            Assert.Equal(0, png.GetPixel(0, 0).A);
            Assert.Equal(255, png.GetPixel(1, 0).A);
        }

        [Fact]
        public void SecondTransparencyChunkIsIgnored()
        {
            var bytes = TestPngEncoder.Encode(2, 1, 8, TestPngEncoder.Gray, [5, 6], interlaced: false, trns: [0, 5]);
            bytes = TestPngEncoder.InsertChunk(bytes, "IDAT", "tRNS", [0, 6]);

            var png = Png.Open(bytes);

            Assert.Equal(new ushort[] { 5 }, png.Data.TransparentColor);
            Assert.Equal(0, png.GetPixel(0, 0).A);
            Assert.Equal(255, png.GetPixel(1, 0).A);
        }

        [Fact]
        public void TransparencyChunkAfterAnInvalidOneIsUsed()
        {
            // The first chunk has the length of an RGB key, so it is ignored and does not count as a tRNS chunk.
            var bytes = TestPngEncoder.Encode(2, 1, 8, TestPngEncoder.Gray, [5, 6], interlaced: false, trns: [0, 5, 0, 5, 0, 5]);
            bytes = TestPngEncoder.InsertChunk(bytes, "IDAT", "tRNS", [0, 6]);

            var png = Png.Open(bytes);

            Assert.Equal(new ushort[] { 6 }, png.Data.TransparentColor);
            Assert.Equal(255, png.GetPixel(0, 0).A);
            Assert.Equal(0, png.GetPixel(1, 0).A);
        }

        [Fact]
        public void SecondPaletteTransparencyChunkIsIgnored()
        {
            var bytes = TestPngEncoder.Encode(2, 1, 8, TestPngEncoder.Palette, [0, 1], interlaced: false,
                plte: [10, 10, 10, 20, 20, 20], trns: [0]);
            bytes = TestPngEncoder.InsertChunk(bytes, "IDAT", "tRNS", [255, 0]);

            var png = Png.Open(bytes);

            Assert.Equal(0, png.GetPixel(0, 0).A);
            Assert.Equal(255, png.GetPixel(1, 0).A);
        }

        [Theory]
        [InlineData(TestPngEncoder.Gray, new byte[] { 0, 5 })]
        [InlineData(TestPngEncoder.Palette, new byte[] { 0 })]
        public void TransparencyChunkAfterTheImageDataIsIgnored(byte colorType, byte[] trns)
        {
            var plte = colorType == TestPngEncoder.Palette ? new byte[] { 10, 10, 10, 20, 20, 20 } : null;
            var samples = colorType == TestPngEncoder.Palette ? new[] { 0, 1 } : new[] { 5, 6 };
            var bytes = TestPngEncoder.Encode(2, 1, 8, colorType, samples, interlaced: false, plte: plte);
            bytes = TestPngEncoder.InsertChunk(bytes, "IEND", "tRNS", trns);

            var png = Png.Open(bytes);

            Assert.False(png.HasAlphaChannel);
            Assert.Null(png.Data.TransparentColor);
            Assert.Equal(255, png.GetPixel(0, 0).A);
        }

        private static void AssertPixelsMatchSource(Png png, byte colorType, byte bitDepth, int[] samples, byte[] palette, byte[] trns)
        {
            for (var y = 0; y < png.Height; y++)
            {
                for (var x = 0; x < png.Width; x++)
                {
                    var sample = samples[y * png.Width + x];
                    Pixel expected;
                    if (colorType == TestPngEncoder.Palette)
                    {
                        var alpha = trns != null && sample < trns.Length ? trns[sample] : (byte)255;
                        expected = new Pixel(palette[sample * 3], palette[sample * 3 + 1], palette[sample * 3 + 2], alpha, false);
                    }
                    else
                    {
                        var gray = bitDepth == 16
                            ? (byte)Math.Round(255 * sample / 65535.0)
                            : (byte)(sample * 255 / ((1 << bitDepth) - 1));
                        expected = new Pixel(gray, gray, gray, 255, true);
                    }

                    var actual = png.GetPixel(x, y);
                    Assert.True(expected == actual, $"Pixel ({x}, {y}) of {png.Width}x{png.Height}: expected {expected}, got {actual}.");
                }
            }
        }

        private static int[] CreateSamples(int width, int height, int samplesPerPixel, int bitDepth, int seed)
        {
            var random = new Random(seed);
            var max = (1 << bitDepth) - 1;
            var samples = new int[width * height * samplesPerPixel];
            for (var i = 0; i < samples.Length; i++)
            {
                samples[i] = random.Next(max + 1);
            }

            // Make sure the extremes are present.
            samples[0] = 0;
            samples[samples.Length - 1] = max;
            return samples;
        }

        private static byte[] CreatePalette(int entries)
        {
            var palette = new byte[entries * 3];
            for (var i = 0; i < entries; i++)
            {
                palette[i * 3] = (byte)(i * 37 + 11);
                palette[i * 3 + 1] = (byte)(255 - i * 53);
                palette[i * 3 + 2] = (byte)(i * 91 + 7);
            }

            return palette;
        }
    }
}
