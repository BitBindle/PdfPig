namespace UglyToad.PdfPig.Images.Png
{
    using System;

    internal static class Decoder
    {
        public static (byte bytesPerPixel, byte samplesPerPixel) GetBytesAndSamplesPerPixel(ImageHeader header)
        {
            var bitDepthCorrected = (header.BitDepth + 7) / 8;

            var samplesPerPixel = SamplesPerPixel(header);

            return ((byte)(samplesPerPixel * bitDepthCorrected), samplesPerPixel);
        }

        /// <summary>
        /// The number of bytes in one scanline of <paramref name="width"/> pixels, without the leading filter type byte.
        /// Samples with a bit depth below 8 are packed, rows always start on a byte boundary.
        /// </summary>
        public static int BytesPerScanline(ImageHeader header, int width, byte samplesPerPixel)
        {
            var bitsPerPixel = (long)header.BitDepth * samplesPerPixel;
            var bytes = (width * bitsPerPixel + 7) / 8;

            if (bytes > int.MaxValue - 1)
            {
                throw new InvalidOperationException($"The PNG image is too large: {header}");
            }

            return (int)bytes;
        }

        /// <summary>
        /// The number of bytes of the decompressed (still filtered) image data, with the filter type byte of each row.
        /// </summary>
        public static long GetDecompressedLength(ImageHeader header, byte samplesPerPixel)
        {
            if (header.InterlaceMethod == InterlaceMethod.Adam7)
            {
                return GetInterlacedLength(header, samplesPerPixel);
            }

            return (long)header.Height * (BytesPerScanline(header, header.Width, samplesPerPixel) + 1);
        }

        /// <summary>
        /// Reverses the filtering (and, for Adam7, the interlacing) of the decompressed image data.
        /// <para>
        /// The result always has the layout of a non-interlaced PNG image: <see cref="ImageHeader.Height"/> rows,
        /// each made of a filter type byte (always 0) followed by <see cref="BytesPerScanline"/> bytes of packed samples.
        /// </para>
        /// </summary>
        public static byte[] Decode(byte[] decompressedData, ImageHeader header, byte bytesPerPixel, byte samplesPerPixel)
        {
            // The filters operate on whole bytes, for bit depths below 8 the distance to the "left" byte is 1.
            var filterBytesPerPixel = Math.Max(1, (int)bytesPerPixel);

            var bytesPerScanline = BytesPerScanline(header, header.Width, samplesPerPixel);
            var outputLength = (long)header.Height * (bytesPerScanline + 1);

            if (outputLength > int.MaxValue)
            {
                throw new InvalidOperationException($"The PNG image is too large: {header}");
            }

            switch (header.InterlaceMethod)
            {
                case InterlaceMethod.None:
                    {
                        if (decompressedData.Length < outputLength)
                        {
                            throw new InvalidOperationException(
                                $"The PNG image data was too short, expected {outputLength} bytes but got {decompressedData.Length}: {header}");
                        }

                        var previousRowStart = -1;
                        var rowStart = 1;
                        for (var rowIndex = 0; rowIndex < header.Height; rowIndex++)
                        {
                            var filterType = (FilterType)decompressedData[rowStart - 1];

                            ReverseFilter(decompressedData, filterType, previousRowStart, rowStart, bytesPerScanline, filterBytesPerPixel);

                            // The row is now unfiltered.
                            decompressedData[rowStart - 1] = 0;

                            previousRowStart = rowStart;
                            rowStart += bytesPerScanline + 1;
                        }

                        return decompressedData;
                    }
                case InterlaceMethod.Adam7:
                    {
                        var interlacedLength = GetInterlacedLength(header, samplesPerPixel);
                        if (decompressedData.Length < interlacedLength)
                        {
                            throw new InvalidOperationException(
                                $"The PNG image data was too short, expected {interlacedLength} bytes but got {decompressedData.Length}: {header}");
                        }

                        var bitsPerPixel = header.BitDepth * samplesPerPixel;
                        var outputStride = bytesPerScanline + 1;
                        var newBytes = new byte[outputLength];

                        var i = 0;
                        // 7 passes
                        for (var pass = 0; pass < 7; pass++)
                        {
                            var numberOfScanlines = Adam7.GetNumberOfScanlinesInPass(header, pass);
                            var numberOfPixelsPerScanline = Adam7.GetPixelsPerScanlineInPass(header, pass);

                            if (numberOfScanlines <= 0 || numberOfPixelsPerScanline <= 0)
                            {
                                continue;
                            }

                            var passBytesPerScanline = BytesPerScanline(header, numberOfPixelsPerScanline, samplesPerPixel);

                            // Each pass is a separate reduced image, its first row has no previous row.
                            var previousRowStart = -1;

                            for (var scanlineIndex = 0; scanlineIndex < numberOfScanlines; scanlineIndex++)
                            {
                                var filterType = (FilterType)decompressedData[i++];
                                var rowStart = i;

                                ReverseFilter(decompressedData, filterType, previousRowStart, rowStart, passBytesPerScanline, filterBytesPerPixel);

                                for (var j = 0; j < numberOfPixelsPerScanline; j++)
                                {
                                    var pixelIndex = Adam7.GetPixelIndexForScanlineInPass(header, pass, scanlineIndex, j);
                                    var outputRowStart = outputStride * pixelIndex.y + 1;

                                    if (bitsPerPixel >= 8)
                                    {
                                        Array.Copy(decompressedData, rowStart + j * bytesPerPixel, newBytes, outputRowStart + pixelIndex.x * bytesPerPixel, bytesPerPixel);
                                    }
                                    else
                                    {
                                        // Samples below 8 bits are packed, most significant bits first.
                                        var sourceBit = j * bitsPerPixel;
                                        var sourceByte = decompressedData[rowStart + (sourceBit >> 3)];
                                        var mask = (1 << bitsPerPixel) - 1;
                                        var sample = (sourceByte >> (8 - bitsPerPixel - (sourceBit & 7))) & mask;

                                        var targetBit = pixelIndex.x * bitsPerPixel;
                                        newBytes[outputRowStart + (targetBit >> 3)] |= (byte)(sample << (8 - bitsPerPixel - (targetBit & 7)));
                                    }
                                }

                                previousRowStart = rowStart;
                                i += passBytesPerScanline;
                            }
                        }

                        return newBytes;
                    }
                default:
                    throw new ArgumentOutOfRangeException($"Invalid interlace method: {header.InterlaceMethod}.");
            }
        }

        /// <summary>
        /// The number of bytes of the filtered data of all Adam7 passes, with the filter type byte of each row.
        /// </summary>
        private static long GetInterlacedLength(ImageHeader header, byte samplesPerPixel)
        {
            var length = 0L;
            for (var pass = 0; pass < 7; pass++)
            {
                var numberOfScanlines = Adam7.GetNumberOfScanlinesInPass(header, pass);
                var numberOfPixelsPerScanline = Adam7.GetPixelsPerScanlineInPass(header, pass);

                if (numberOfScanlines <= 0 || numberOfPixelsPerScanline <= 0)
                {
                    continue;
                }

                length += (long)numberOfScanlines * (BytesPerScanline(header, numberOfPixelsPerScanline, samplesPerPixel) + 1);
            }

            return length;
        }

        private static byte SamplesPerPixel(ImageHeader header)
        {
            switch (header.ColorType)
            {
                case ColorType.None:
                    return 1;
                case ColorType.PaletteUsed:
                case ColorType.PaletteUsed | ColorType.ColorUsed:
                    return 1;
                case ColorType.ColorUsed:
                    return 3;
                case ColorType.AlphaChannelUsed:
                    return 2;
                case ColorType.ColorUsed | ColorType.AlphaChannelUsed:
                    return 4;
                default:
                    return 0;
            }
        }

        /// <summary>
        /// Reverses the filter of one row in place.
        /// </summary>
        /// <param name="data">The image data.</param>
        /// <param name="type">The filter type of the row.</param>
        /// <param name="previousRowStart">The index of the first byte of the unfiltered previous row (after its filter type byte), or -1 for the first row.</param>
        /// <param name="rowStart">The index of the first byte of the row (after its filter type byte).</param>
        /// <param name="length">The number of bytes in the row (without the filter type byte).</param>
        /// <param name="bytesPerPixel">The distance in bytes to the corresponding byte of the pixel on the left, at least 1.</param>
        private static void ReverseFilter(byte[] data, FilterType type, int previousRowStart, int rowStart, int length, int bytesPerPixel)
        {
            var hasPrevious = previousRowStart >= 0;

            switch (type)
            {
                case FilterType.None:
                    return;
                case FilterType.Sub:
                    for (var x = bytesPerPixel; x < length; x++)
                    {
                        data[rowStart + x] += data[rowStart + x - bytesPerPixel];
                    }

                    return;
                case FilterType.Up:
                    if (!hasPrevious)
                    {
                        return;
                    }

                    for (var x = 0; x < length; x++)
                    {
                        data[rowStart + x] += data[previousRowStart + x];
                    }

                    return;
                case FilterType.Average:
                    for (var x = 0; x < length; x++)
                    {
                        var left = x >= bytesPerPixel ? data[rowStart + x - bytesPerPixel] : 0;
                        var above = hasPrevious ? data[previousRowStart + x] : 0;
                        data[rowStart + x] += (byte)((left + above) / 2);
                    }

                    return;
                case FilterType.Paeth:
                    for (var x = 0; x < length; x++)
                    {
                        var hasLeft = x >= bytesPerPixel;
                        var left = hasLeft ? data[rowStart + x - bytesPerPixel] : (byte)0;
                        var above = hasPrevious ? data[previousRowStart + x] : (byte)0;
                        var aboveLeft = hasPrevious && hasLeft ? data[previousRowStart + x - bytesPerPixel] : (byte)0;
                        data[rowStart + x] += GetPaethValue(left, above, aboveLeft);
                    }

                    return;
                default:
                    throw new InvalidOperationException($"Invalid PNG filter type: {(int)type}.");
            }
        }

        /// <summary>
        /// Computes a simple linear function of the three neighboring pixels (left, above, upper left),
        /// then chooses as predictor the neighboring pixel closest to the computed value.
        /// </summary>
        private static byte GetPaethValue(byte a, byte b, byte c)
        {
            var p = a + b - c;
            var pa = Math.Abs(p - a);
            var pb = Math.Abs(p - b);
            var pc = Math.Abs(p - c);

            if (pa <= pb && pa <= pc)
            {
                return a;
            }

            return pb <= pc ? b : c;
        }
    }
}
