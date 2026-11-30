namespace UglyToad.PdfPig.Images.Png
{
    using System;
    using System.Buffers.Binary;
    using System.IO;
    using System.IO.Compression;
    using System.Text;

    internal static class PngOpener
    {
        /// <summary>
        /// Deflate cannot expand data by more than about 1032 to 1 (a 258 byte match coded in 2 bits).
        /// </summary>
        private const int MaximumDeflateRatio = 1032;

        /// <summary>
        /// The most bytes of chunk data read at once from a stream which cannot seek. The buffer of a chunk grows only with
        /// the data the stream really gives, so a short stream cannot make the opener allocate the length a header states.
        /// </summary>
        private const int MaximumReadSize = 64 * 1024;

        public static Png Open(Stream stream, IChunkVisitor? chunkVisitor = null) => Open(stream, new PngOpenerSettings
        {
            ChunkVisitor = chunkVisitor
        });

        public static Png Open(Stream stream, PngOpenerSettings settings)
        {
            if (stream is null)
            {
                throw new ArgumentNullException(nameof(stream));
            }

            if (!stream.CanRead)
            {
                throw new ArgumentException($"The provided stream of type {stream.GetType().FullName} was not readable.");
            }

            var validHeader = HasValidHeader(stream);

            if (!validHeader.IsValid)
            {
                throw new ArgumentException($"The provided stream did not start with the PNG header. Got {validHeader}.");
            }

            var crc = new byte[4];
            var imageHeader = ReadImageHeader(stream, crc);

            var hasEncounteredImageEnd = false;
            var hasEncounteredImageData = false;
            var hasTransparency = false;

            Palette? palette = null;
            ushort[]? transparentColor = null;

            var (bytesPerPixel, samplesPerPixel) = Decoder.GetBytesAndSamplesPerPixel(imageHeader);

            var expectedLength = Decoder.GetDecompressedLength(imageHeader, samplesPerPixel);
            if (expectedLength > int.MaxValue)
            {
                throw new InvalidOperationException($"The PNG image is too large: {imageHeader}");
            }

            byte[] bytesOut;
            long compressedLength;

            // The image data cannot be longer than the rest of the stream, which avoids growing the buffer by doubling.
            var capacity = stream.CanSeek ? (int)Math.Min(Math.Max(stream.Length - stream.Position, 0), int.MaxValue / 2) : 0;

            using (var memoryStream = new MemoryStream(capacity))
            {
                while (TryReadChunkHeader(stream, out var header))
                {
                    if (hasEncounteredImageEnd)
                    {
                        if (settings?.DisallowTrailingData == true)
                        {
                            throw new InvalidOperationException($"Found another chunk {header} after already reading the IEND chunk.");
                        }

                        break;
                    }

                    if (header.Length < 0)
                    {
                        throw new InvalidOperationException($"The {header} chunk has a negative length.");
                    }

                    // Refuse a chunk which does not fit in the rest of the stream before allocating for it. A stream which
                    // cannot seek is read in pieces of bounded size instead.
                    if (stream.CanSeek)
                    {
                        var remaining = stream.Length - stream.Position;
                        if (header.Length + 4L > remaining)
                        {
                            throw new InvalidOperationException(
                                $"The {header.Name} chunk at {header.Position} needs {header.Length + 4L} bytes for its data and CRC, but the stream has only {Math.Max(remaining, 0)} bytes left.");
                        }
                    }

                    if (header.Name == "IDAT")
                    {
                        hasEncounteredImageData = true;
                    }

                    if (header.Name == "IDAT" && settings?.ChunkVisitor is null)
                    {
                        // Read the image data straight into the buffer, without a separate array for each chunk.
                        ReadImageDataChunk(stream, memoryStream, header, crc);
                        continue;
                    }

                    var bytes = ReadChunkData(stream, header);

                    if (header.IsCritical)
                    {
                        switch (header.Name)
                        {
                            case "PLTE":
                                if (header.Length % 3 != 0 || header.Length == 0 || header.Length > 256 * 3)
                                {
                                    throw new InvalidOperationException($"Palette data must be a multiple of 3 for 1 to 256 entries, got {header.Length}.");
                                }

                                // Ignore palette data unless the header.ColorType indicates that the image is paletted.
                                if (imageHeader.ColorType.HasFlag(ColorType.PaletteUsed))
                                {
                                    palette = new Palette(bytes);
                                }

                                break;
                            case "IDAT":
                                memoryStream.Write(bytes, 0, bytes.Length);
                                break;
                            case "IEND":
                                hasEncounteredImageEnd = true;
                                break;
                            default:
                                throw new NotSupportedException($"Encountered critical header {header} which was not recognised.");
                        }
                    }
                    else
                    {
                        switch (header.Name)
                        {
                            case "tRNS":
                                // As libpng does, ignore a tRNS chunk after the image data or after a tRNS chunk that was used.
                                if (hasEncounteredImageData || hasTransparency)
                                {
                                    break;
                                }

                                // Add transparency to palette, if the PLTE chunk has been read.
                                if (palette != null)
                                {
                                    palette.SetAlphaValues(bytes);
                                    hasTransparency = true;
                                }
                                else
                                {
                                    transparentColor = ReadTransparentColor(imageHeader, bytes);
                                    hasTransparency = transparentColor != null;
                                }
                                break;
                        }
                    }

                    ReadAndCheckCrc(stream, header, bytes, crc);

                    settings?.ChunkVisitor?.Visit(stream, imageHeader, header, bytes, crc);
                }

                if (imageHeader.ColorType.HasFlag(ColorType.PaletteUsed) && palette is null)
                {
                    throw new InvalidOperationException($"The PNG image uses a palette but has no PLTE chunk: {imageHeader}");
                }

                memoryStream.Flush();

                // Without the zlib header (2 bytes) and checksum (4 bytes).
                compressedLength = Math.Max(memoryStream.Length - 6, 0);

                // Refuse a header which claims more data than the compressed data can hold before allocating for it,
                // so a small file cannot claim a huge image.
                if (expectedLength > (compressedLength * MaximumDeflateRatio) + 1024)
                {
                    throw new InvalidOperationException(
                        $"The PNG image data was too short, {compressedLength} compressed bytes cannot hold the {expectedLength} bytes the header requires: {imageHeader}");
                }

                memoryStream.Seek(2, SeekOrigin.Begin);

                // Decompress straight into an array of the size the header gives, so the image is held only once.
                bytesOut = new byte[expectedLength];

                using (var deflateStream = new DeflateStream(memoryStream, CompressionMode.Decompress))
                {
                    var total = 0;
                    int read;
                    while (total < bytesOut.Length && (read = deflateStream.Read(bytesOut, total, bytesOut.Length - total)) > 0)
                    {
                        total += read;
                    }

                    if (total < bytesOut.Length)
                    {
                        throw new InvalidOperationException(
                            $"The PNG image data was too short, expected {bytesOut.Length} bytes but got {total}: {imageHeader}");
                    }
                }
            }

            bytesOut = Decoder.Decode(bytesOut, imageHeader, bytesPerPixel, samplesPerPixel);

            var data = new RawPngData(bytesOut, bytesPerPixel, samplesPerPixel, palette, imageHeader, transparentColor);
            var hasTransparencyChunk = (palette?.HasAlphaValues ?? false) || transparentColor != null;

            return new Png(imageHeader, data, hasTransparencyChunk)
            {
                CompressedDataLength = compressedLength
            };
        }

        /// <summary>
        /// Reads the key color of a tRNS chunk for a grayscale (one 2-byte sample) or RGB image (three 2-byte samples).
        /// As libpng does, ignores a chunk with the wrong length or for a color type with an alpha channel, and masks a sample
        /// above the maximum for the bit depth to the bits of that depth.
        /// </summary>
        private static ushort[]? ReadTransparentColor(ImageHeader imageHeader, byte[] bytes)
        {
            int samples;
            switch (imageHeader.ColorType)
            {
                case ColorType.None:
                    samples = 1;
                    break;
                case ColorType.ColorUsed:
                    samples = 3;
                    break;
                default:
                    return null;
            }

            if (bytes.Length != samples * 2)
            {
                return null;
            }

            var maximum = (1 << imageHeader.BitDepth) - 1;
            var result = new ushort[samples];
            for (var i = 0; i < samples; i++)
            {
                var value = BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(i * 2, 2));
                result[i] = (ushort)(value & maximum);
            }

            return result;
        }

        private static void ReadImageDataChunk(Stream stream, MemoryStream memoryStream, ChunkHeader header, byte[] crc)
        {
            var start = (int)memoryStream.Length;
            if ((long)start + header.Length > int.MaxValue)
            {
                throw new InvalidOperationException($"The PNG image data is too large: {header}.");
            }

            // The caller checked the length against a stream which can seek, so the buffer can take it at once. Otherwise
            // grow the buffer with each piece read, MemoryStream at least doubles its capacity when it grows.
            var pieceSize = stream.CanSeek ? header.Length : MaximumReadSize;
            var end = start + header.Length;
            var position = start;
            while (position < end)
            {
                var count = Math.Min(pieceSize, end - position);
                memoryStream.SetLength(position + count);

                var read = ReadFully(stream, memoryStream.GetBuffer(), position, count);
                position += read;
                if (read != count)
                {
                    throw new InvalidOperationException($"Did not read {header.Length} bytes for the {header.Name} chunk, only found: {position - start}.");
                }
            }

            ReadAndCheckCrc(stream, header, memoryStream.GetBuffer().AsSpan(start, header.Length), crc);

            memoryStream.Position = memoryStream.Length;
        }

        /// <summary>
        /// Reads the data of a chunk into an array of its length. From a stream which can seek, the caller checked the
        /// length against the rest of the stream. From a stream which cannot, the array grows with the data read.
        /// </summary>
        private static byte[] ReadChunkData(Stream stream, ChunkHeader header)
        {
            var length = header.Length;
            var buffer = new byte[stream.CanSeek ? length : Math.Min(length, MaximumReadSize)];
            var total = 0;
            while (total < length)
            {
                if (total == buffer.Length)
                {
                    Array.Resize(ref buffer, (int)Math.Min(buffer.Length * 2L, length));
                }

                var read = ReadFully(stream, buffer, total, buffer.Length - total);
                total += read;
                if (total < buffer.Length)
                {
                    throw new InvalidOperationException($"Did not read {length} bytes for the {header.Name} chunk, only found: {total}.");
                }
            }

            return buffer;
        }

        private static void ReadAndCheckCrc(Stream stream, ChunkHeader header, ReadOnlySpan<byte> data, byte[] crc)
        {
            var read = ReadFully(stream, crc, 0, crc.Length);
            if (read != 4)
            {
                throw new InvalidOperationException($"Did not read 4 bytes for the CRC of the {header.Name} chunk, only found: {read}.");
            }

            var result = (int)Crc32.Calculate(Encoding.ASCII.GetBytes(header.Name), data);
            var crcActual = (crc[0] << 24) + (crc[1] << 16) + (crc[2] << 8) + crc[3];

            if (result != crcActual)
            {
                throw new InvalidOperationException($"CRC calculated {result} did not match file {crcActual} for chunk: {header.Name}.");
            }
        }

        private static int ReadFully(Stream stream, byte[] buffer, int offset, int count)
        {
            var total = 0;
            int read;
            while (total < count && (read = stream.Read(buffer, offset + total, count - total)) > 0)
            {
                total += read;
            }

            return total;
        }

        private static HeaderValidationResult HasValidHeader(Stream stream)
        {
            return new HeaderValidationResult(stream.ReadByte(), stream.ReadByte(), stream.ReadByte(), stream.ReadByte(),
                stream.ReadByte(), stream.ReadByte(), stream.ReadByte(), stream.ReadByte());
        }

        private static bool TryReadChunkHeader(Stream stream, out ChunkHeader chunkHeader)
        {
            chunkHeader = default;

            // A stream which cannot seek has no position, the header then shows none.
            var position = stream.CanSeek ? stream.Position : -1;
            if (!StreamHelper.TryReadHeaderBytes(stream, out var headerBytes))
            {
                return false;
            }

            var length = BinaryPrimitives.ReadInt32BigEndian(headerBytes.AsSpan(0, 4));

            var name = Encoding.ASCII.GetString(headerBytes, 4, 4);

            chunkHeader = new ChunkHeader(position, length, name);

            return true;
        }

        private static ImageHeader ReadImageHeader(Stream stream, byte[] crc)
        {
            if (!TryReadChunkHeader(stream, out var header))
            {
                throw new ArgumentException("The provided stream did not contain a single chunk.");
            }

            if (header.Name != "IHDR")
            {
                throw new ArgumentException($"The first chunk was not the IHDR chunk: {header}.");
            }

            if (header.Length != 13)
            {
                throw new ArgumentException($"The first chunk did not have a length of 13 bytes: {header}.");
            }

            var ihdrBytes = new byte[13];
            var read = ReadFully(stream, ihdrBytes, 0, ihdrBytes.Length);

            if (read != 13)
            {
                throw new InvalidOperationException($"Did not read 13 bytes for the IHDR, only found: {read}.");
            }

            read = ReadFully(stream, crc, 0, crc.Length);
            if (read != 4)
            {
                throw new InvalidOperationException($"Did not read 4 bytes for the CRC, only found: {read}.");
            }

            var width = BinaryPrimitives.ReadInt32BigEndian(ihdrBytes.AsSpan(0, 4));
            var height = BinaryPrimitives.ReadInt32BigEndian(ihdrBytes.AsSpan(4, 4));
            var bitDepth = ihdrBytes[8];
            var colorType = ihdrBytes[9];
            var compressionMethod = ihdrBytes[10];
            var filterMethod = ihdrBytes[11];
            var interlaceMethod = ihdrBytes[12];

            return new ImageHeader(width, height, bitDepth, (ColorType)colorType, (CompressionMethod)compressionMethod, (FilterMethod)filterMethod,
                (InterlaceMethod)interlaceMethod);
        }
    }
}