namespace UglyToad.PdfPig.Tests.Images
{
    using UglyToad.PdfPig.Content;
    using UglyToad.PdfPig.Core;
    using UglyToad.PdfPig.Images.Png;
    using UglyToad.PdfPig.Writer;

    /// <summary>
    /// A chunk header can state a length up to 2^31 - 1 bytes. A short PNG must not make the opener allocate that length.
    /// </summary>
    public class PngChunkLengthTests
    {
        private const int HugeLength = 0x7FFFFF00;

        public static IEnumerable<object[]> ChunksAndStreams()
        {
            foreach (var chunk in new[] { "IDAT", "tRNS" })
            {
                foreach (var seekable in new[] { true, false })
                {
                    foreach (var withChunkVisitor in new[] { false, true })
                    {
                        yield return [chunk, seekable, withChunkVisitor];
                    }
                }
            }
        }

        [Theory]
        [MemberData(nameof(ChunksAndStreams))]
        public void ChunkLengthPastTheEndOfTheStreamIsRefused(string chunk, bool seekable, bool withChunkVisitor)
        {
            var bytes = WithChunkLength(CreatePng(), chunk, HugeLength);
            Assert.True(bytes.Length < 100);

            using var stream = seekable ? new MemoryStream(bytes) : (Stream)new NonSeekableStream(bytes);
            var settings = new PngOpenerSettings { ChunkVisitor = withChunkVisitor ? new NoChunkVisitor() : null };

            // The message shows which check refused the chunk: a seekable stream before reading, otherwise the short read.
            var exception = Assert.Throws<InvalidOperationException>(() => PngOpener.Open(stream, settings));
            Assert.Contains(seekable ? $"The {chunk} chunk at " : $"bytes for the {chunk} chunk, only found", exception.Message);
            Assert.Contains(seekable ? "but the stream has only" : "only found", exception.Message);
        }

        [Theory]
        [InlineData("IDAT", true)]
        [InlineData("IDAT", false)]
        [InlineData("tRNS", true)]
        [InlineData("tRNS", false)]
        public void AddPngRefusesAChunkLengthPastTheEndOfTheStream(string chunk, bool seekable)
        {
            var bytes = WithChunkLength(CreatePng(), chunk, HugeLength);

            using var builder = new PdfDocumentBuilder();
            var page = builder.AddPage(PageSize.A4);
            using var stream = seekable ? new MemoryStream(bytes) : (Stream)new NonSeekableStream(bytes);

            var exception = Assert.Throws<InvalidOperationException>(() => page.AddPng(stream, new PdfRectangle(0, 0, 10, 10)));
            Assert.Contains(seekable ? "but the stream has only" : $"bytes for the {chunk} chunk, only found", exception.Message);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ChunkLengthOneBytePastTheEndIsRefused(bool seekable)
        {
            // The file ends after the CRC of the IDAT chunk, and the IDAT chunk claims one byte more than it has:
            // its data would fit, but then only 3 bytes remain for its CRC.
            var png = CreatePng();
            var (offset, length) = FindChunk(png, "IDAT");
            var bytes = WithChunkLength(png, "IDAT", length + 1).Take(offset + 12 + length).ToArray();

            using var stream = seekable ? new MemoryStream(bytes) : (Stream)new NonSeekableStream(bytes);

            // A seekable stream is refused before reading, because the CRC does not fit. A stream which cannot seek gives the
            // data, then too few bytes for the CRC.
            var exception = Assert.Throws<InvalidOperationException>(() => PngOpener.Open(stream, new PngOpenerSettings()));
            Assert.Contains(seekable ? "The IDAT chunk at " : "Did not read 4 bytes for the CRC of the IDAT chunk", exception.Message);
        }

        [Fact]
        public void NonSeekableStreamOpens()
        {
            var samples = Enumerable.Range(0, 7 * 5 * 3).Select(i => (i * 37) % 256).ToArray();
            var bytes = TestPngEncoder.Encode(7, 5, 8, TestPngEncoder.Rgb, samples, interlaced: true, trns: [0, 1, 0, 2, 0, 3]);

            var expected = Png.Open(bytes);
            var actual = PngOpener.Open(new NonSeekableStream(bytes), new PngOpenerSettings());

            Assert.Equal(expected.Header, actual.Header);
            Assert.Equal(expected.Data.Bytes, actual.Data.Bytes);
            Assert.Equal(expected.Data.TransparentColor, actual.Data.TransparentColor);
        }

        [Fact]
        public void AddPngReadsANonSeekableStream()
        {
            var samples = Enumerable.Range(0, 6 * 4).Select(i => (i * 11) % 256).ToArray();
            var bytes = TestPngEncoder.Encode(6, 4, 8, TestPngEncoder.Gray, samples, interlaced: false);

            byte[] pdf;
            using (var builder = new PdfDocumentBuilder())
            {
                var page = builder.AddPage(PageSize.A4);
                page.AddPng(new NonSeekableStream(bytes), new PdfRectangle(0, 0, 60, 40));
                pdf = builder.Build();
            }

            using var document = PdfDocument.Open(pdf);
            var image = document.GetPage(1).GetImages().Single();
            Assert.Equal(6, image.WidthInSamples);
            Assert.True(image.TryGetBytesAsMemory(out var memory));
            Assert.Equal(samples.Select(s => (byte)s), memory.ToArray());
        }

#if NET
        [Theory]
        [MemberData(nameof(ChunksAndStreams))]
        public void ChunkLengthPastTheEndOfTheStreamAllocatesLittle(string chunk, bool seekable, bool withChunkVisitor)
        {
            var bytes = WithChunkLength(CreatePng(), chunk, HugeLength);
            var settings = new PngOpenerSettings { ChunkVisitor = withChunkVisitor ? new NoChunkVisitor() : null };

            // Warm up, so the measurement does not include one-time allocations.
            PngOpener.Open(new MemoryStream(CreatePng()), settings);

            var before = GC.GetAllocatedBytesForCurrentThread();
            using (var stream = seekable ? new MemoryStream(bytes) : (Stream)new NonSeekableStream(bytes))
            {
                Assert.Throws<InvalidOperationException>(() => PngOpener.Open(stream, settings));
            }

            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            // The stream is less than 100 bytes. Allow for the exception, the buffers of a bounded read and the deflate state.
            Assert.True(allocated < 1024 * 1024, $"Opening a {bytes.Length} byte PNG allocated {allocated} bytes.");
        }
#endif

        /// <summary>
        /// A 1 by 1 grayscale PNG with a tRNS (ancillary) chunk before the IDAT chunk.
        /// </summary>
        private static byte[] CreatePng() => TestPngEncoder.Encode(1, 1, 8, TestPngEncoder.Gray, [7], interlaced: false, trns: [0, 9]);

        private static (int offset, int length) FindChunk(byte[] png, string name)
        {
            var offset = 8;
            while (offset + 8 <= png.Length)
            {
                var length = (png[offset] << 24) | (png[offset + 1] << 16) | (png[offset + 2] << 8) | png[offset + 3];
                var chunkName = System.Text.Encoding.ASCII.GetString(png, offset + 4, 4);
                if (chunkName == name)
                {
                    return (offset, length);
                }

                offset += 12 + length;
            }

            throw new InvalidOperationException($"No {name} chunk.");
        }

        private static byte[] WithChunkLength(byte[] png, string name, int length)
        {
            var (offset, _) = FindChunk(png, name);
            var result = png.ToArray();
            result[offset] = (byte)(length >> 24);
            result[offset + 1] = (byte)(length >> 16);
            result[offset + 2] = (byte)(length >> 8);
            result[offset + 3] = (byte)length;
            return result;
        }

        private sealed class NoChunkVisitor : IChunkVisitor
        {
            public void Visit(Stream stream, ImageHeader header, ChunkHeader chunkHeader, byte[] data, byte[] crc)
            {
            }
        }
    }
}
