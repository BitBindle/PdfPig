namespace UglyToad.PdfPig.Tests.Images
{
    using System.Collections.Generic;
    using System.IO;

    /// <summary>
    /// Builds minimal JPEG byte sequences (markers and headers only, no decodable image data)
    /// for header-level tests.
    /// </summary>
    internal static class JpegHeaderBuilder
    {
        public static byte[] Build(
            byte startOfFrameMarker = 0xC0,
            byte precision = 8,
            ushort width = 4,
            ushort height = 3,
            byte components = 3,
            byte? adobeTransform = null,
            bool adobeAfterFrame = false,
            IEnumerable<byte[]>? segmentsBeforeFrame = null)
        {
            var bytes = new List<byte> { 0xFF, 0xD8 };

            // JFIF APP0 like most encoders write.
            bytes.AddRange(new byte[] { 0xFF, 0xE0, 0x00, 0x10, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0x00, 0x01, 0x01, 0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 0x00 });

            if (adobeTransform.HasValue && !adobeAfterFrame)
            {
                bytes.AddRange(Adobe(adobeTransform.Value));
            }

            if (segmentsBeforeFrame != null)
            {
                foreach (var segment in segmentsBeforeFrame)
                {
                    bytes.AddRange(segment);
                }
            }

            // Start of frame.
            var frameLength = 8 + (3 * components);
            bytes.AddRange(new byte[]
            {
                0xFF, startOfFrameMarker, (byte)(frameLength >> 8), (byte)frameLength,
                precision, (byte)(height >> 8), (byte)height, (byte)(width >> 8), (byte)width, components
            });

            for (var i = 0; i < components; i++)
            {
                bytes.AddRange(new byte[] { (byte)(i + 1), 0x11, 0x00 });
            }

            if (adobeTransform.HasValue && adobeAfterFrame)
            {
                bytes.AddRange(Adobe(adobeTransform.Value));
            }

            // Start of scan with a little "entropy coded" data, including a stuffed 0xFF 0x00 and a restart marker.
            var scanLength = 6 + (2 * components);
            bytes.AddRange(new byte[] { 0xFF, 0xDA, (byte)(scanLength >> 8), (byte)scanLength, components });
            for (var i = 0; i < components; i++)
            {
                bytes.AddRange(new byte[] { (byte)(i + 1), 0x00 });
            }

            bytes.AddRange(new byte[] { 0x00, 0x3F, 0x00 });
            bytes.AddRange(new byte[] { 0x12, 0xFF, 0x00, 0x34, 0xFF, 0xD0, 0x56 });

            bytes.AddRange(new byte[] { 0xFF, 0xD9 });

            return bytes.ToArray();
        }

        public static byte[] Adobe(byte transform)
        {
            return new byte[]
            {
                0xFF, 0xEE, 0x00, 0x0E,
                (byte)'A', (byte)'d', (byte)'o', (byte)'b', (byte)'e',
                0x00, 0x64, // version 100
                0x00, 0x00, // flags0
                0x00, 0x00, // flags1
                transform
            };
        }
    }

    /// <summary>
    /// A read-only stream which does not support seeking.
    /// </summary>
    internal sealed class NonSeekableStream : Stream
    {
        private readonly Stream inner;

        public NonSeekableStream(byte[] bytes)
        {
            inner = new MemoryStream(bytes);
        }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, Math.Min(count, 1));

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
