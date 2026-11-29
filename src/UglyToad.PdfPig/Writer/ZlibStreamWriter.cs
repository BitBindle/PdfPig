namespace UglyToad.PdfPig.Writer
{
    using System;
    using System.IO;
    using System.IO.Compression;
    using Filters;

    /// <summary>
    /// Compresses data written piece by piece into a Flate (zlib) stream, so the uncompressed data never has to be
    /// held in memory at once.
    /// </summary>
    internal sealed class ZlibStreamWriter : IDisposable
    {
        // zlib header: deflate with a 32 KB window, check bits for no preset dictionary.
        private const byte Deflate32KbWindow = 120;
        private const byte ChecksumBits = 1;

        private readonly MemoryStream output;
        private readonly DeflateStream deflate;
        private readonly Adler32ChecksumStream adler;
        private bool finished;

        /// <param name="initialCapacity">The expected size of the compressed data, to avoid growing the buffer.</param>
        public ZlibStreamWriter(int initialCapacity = 0)
        {
            output = new MemoryStream(Math.Max(initialCapacity, 0) + 6);
            output.WriteByte(Deflate32KbWindow);
            output.WriteByte(ChecksumBits);

            deflate = new DeflateStream(output, CompressionLevel.Fastest, true);
            adler = new Adler32ChecksumStream(deflate);
        }

        public void Write(byte[] buffer, int offset, int count)
        {
            if (finished)
            {
                throw new InvalidOperationException("The stream was already finished.");
            }

            adler.Write(buffer, offset, count);
        }

        /// <summary>
        /// Completes the stream and returns the compressed bytes, without copying them out of the buffer.
        /// </summary>
        public Memory<byte> Finish()
        {
            if (!finished)
            {
                finished = true;

                // Closes the deflate stream, which leaves the output open.
                adler.Close();

                var checksum = adler.Checksum;
                output.WriteByte((byte)(checksum >> 24));
                output.WriteByte((byte)(checksum >> 16));
                output.WriteByte((byte)(checksum >> 8));
                output.WriteByte((byte)checksum);
            }

            return output.GetBuffer().AsMemory(0, (int)output.Length);
        }

        public void Dispose()
        {
            adler.Dispose();
            deflate.Dispose();
            output.Dispose();
        }
    }
}
