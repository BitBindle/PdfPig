namespace UglyToad.PdfPig.Writer
{
    using System;
    using System.Text;
    using Images.Png;
    using Tokens;

    /// <summary>
    /// The compressed image streams and image dictionary values for a PNG image added to a PDF.
    /// </summary>
    internal sealed class PngImageData
    {
        /// <summary>
        /// The Flate compressed color samples.
        /// </summary>
        public Memory<byte> Color { get; }

        /// <summary>
        /// The color space of <see cref="Color"/>: DeviceGray, DeviceRGB or Indexed over DeviceRGB.
        /// </summary>
        public IToken ColorSpace { get; }

        /// <summary>
        /// The bits per component of <see cref="Color"/>.
        /// </summary>
        public int BitsPerComponent { get; }

        /// <summary>
        /// The Flate compressed alpha samples for a soft mask, or <see langword="null"/> when the image is opaque or alpha is not written.
        /// </summary>
        public Memory<byte>? SoftMask { get; }

        /// <summary>
        /// The bits per component of <see cref="SoftMask"/>.
        /// </summary>
        public int SoftMaskBitsPerComponent { get; }

        /// <summary>
        /// The color key mask for the key color of a tRNS chunk, the value of <c>/Mask</c>: a minimum and a maximum for each
        /// color component, both the key sample, or <see langword="null"/>.
        /// </summary>
        public ArrayToken? ColorKeyMask { get; }

        /// <summary>
        /// The Flate compressed samples of an explicit mask (<c>/ImageMask true</c>, 1 bit per pixel) for the key color of a
        /// tRNS chunk, or <see langword="null"/>. A 1 marks a pixel of the key color, which is masked out. Written instead
        /// of <see cref="ColorKeyMask"/> for 16-bit samples: reduced to 8 bits, the key color could also match colors which
        /// were not the key color, and kept at 16 bits, some readers (Poppler) compare the key with 8-bit samples.
        /// </summary>
        public Memory<byte>? ExplicitMask { get; }

        private PngImageData(Memory<byte> color, IToken colorSpace, int bitsPerComponent, Memory<byte>? softMask, int softMaskBitsPerComponent,
            ArrayToken? colorKeyMask, Memory<byte>? explicitMask)
        {
            Color = color;
            ColorSpace = colorSpace;
            BitsPerComponent = bitsPerComponent;
            SoftMask = softMask;
            SoftMaskBitsPerComponent = softMaskBitsPerComponent;
            ColorKeyMask = colorKeyMask;
            ExplicitMask = explicitMask;
        }

        /// <summary>
        /// Creates the image streams in a single pass over the decoded rows, compressing each row as it is produced.
        /// </summary>
        /// <param name="png">The decoded PNG image.</param>
        /// <param name="includeAlpha">Whether to create a soft mask for an alpha channel or the alpha values of a palette.</param>
        /// <param name="allowSixteenBits">Whether 16 bits per component may be written (PDF 1.5 and later), otherwise 16-bit samples are reduced to 8 bits.</param>
        /// <remarks>
        /// The key color of a tRNS chunk for a grayscale or RGB image is written as a color key mask or an explicit mask
        /// whatever <paramref name="includeAlpha"/> is: both are masking, not transparency, and need no soft mask (PDF 1.3, PDF/A-1).
        /// </remarks>
        public static PngImageData Create(Png png, bool includeAlpha, bool allowSixteenBits)
        {
            var header = png.Header;
            var raw = png.Data;
            var data = raw.Bytes;
            var rowStride = raw.RowStride;
            var palette = raw.Palette;
            var width = header.Width;
            var bitDepth = header.BitDepth;

            var outputBitDepth = bitDepth == 16 && !allowSixteenBits ? 8 : bitDepth;

            IToken colorSpace;
            int colorSamples;
            if (palette != null)
            {
                colorSpace = CreateIndexedColorSpace(palette);
                colorSamples = 1;
            }
            else if ((header.ColorType & ColorType.ColorUsed) != 0)
            {
                colorSpace = NameToken.Devicergb;
                colorSamples = 3;
            }
            else
            {
                colorSpace = NameToken.Devicegray;
                colorSamples = 1;
            }

            var hasAlphaSamples = (header.ColorType & ColorType.AlphaChannelUsed) != 0;
            var usePaletteAlpha = includeAlpha && palette?.HasAlphaValues == true;
            var writeAlpha = includeAlpha && (hasAlphaSamples || usePaletteAlpha);

            // The opener keeps a key color only for grayscale and RGB images, so never with alpha samples or a palette.
            var transparentColor = palette == null && !hasAlphaSamples ? raw.TransparentColor : null;

            // At 1 to 8 bits, the bit depth is kept, so the pixels whose samples equal the key are exactly the pixels which
            // match a color key mask.
            ArrayToken? colorKeyMask = null;
            if (transparentColor != null && bitDepth <= 8)
            {
                var range = new IToken[transparentColor.Length * 2];
                for (var i = 0; i < transparentColor.Length; i++)
                {
                    range[i * 2] = range[(i * 2) + 1] = new NumericToken(transparentColor[i]);
                }

                colorKeyMask = new ArrayToken(range);
            }

            // At 16 bits, compare the 16-bit samples and mark the key pixels in a 1-bit explicit mask. Reduced to 8 bits, a
            // color key would match every color which rounds to the same 8 bits as the key. Kept at 16 bits, Poppler compares
            // a color key with the high byte of each sample only, and so masks no pixel.
            var keyMaskRow = transparentColor != null && colorKeyMask == null ? new byte[(width + 7) / 8] : null;

            // Without alpha samples to remove and without a change of bit depth, the decoded rows already have
            // the layout of a PDF image: packed samples, each row starting on a byte boundary.
            var copyRows = !hasAlphaSamples && outputBitDepth == bitDepth;

            var inputSampleBytes = bitDepth / 8;
            var outputSampleBytes = outputBitDepth / 8;

            var colorRow = copyRows ? null : new byte[width * colorSamples * outputSampleBytes];
            var alphaRow = writeAlpha ? new byte[usePaletteAlpha ? width : width * outputSampleBytes] : null;

            // The data compressed again is usually about as large as the compressed data of the PNG, a little larger
            // since it is compressed faster. Too small a capacity would double the buffer.
            var expectedCompressedLength = (int)Math.Min((png.CompressedDataLength * 9 / 8) + 1024, int.MaxValue / 2);

            using (var colorWriter = new ZlibStreamWriter(expectedCompressedLength))
            using (var alphaWriter = writeAlpha ? new ZlibStreamWriter() : null)
            using (var keyMaskWriter = keyMaskRow != null ? new ZlibStreamWriter() : null)
            {
                for (var y = 0; y < header.Height; y++)
                {
                    var rowStart = (y * rowStride) + 1;

                    if (palette != null)
                    {
                        // An index past the last entry has no color, refuse it as Png.GetPixel does.
                        for (var x = 0; x < width; x++)
                        {
                            var index = raw.GetPackedSample(rowStart, x);
                            if (index >= palette.Count)
                            {
                                throw new InvalidOperationException($"The PNG image uses palette index {index} but the palette has only {palette.Count} entries.");
                            }
                        }
                    }

                    if (copyRows)
                    {
                        colorWriter.Write(data, rowStart, rowStride - 1);
                    }
                    else
                    {
                        // The bit depth is 8 or 16 here.
                        var input = rowStart;
                        var colorIndex = 0;
                        var alphaIndex = 0;
                        for (var x = 0; x < width; x++)
                        {
                            for (var s = 0; s < colorSamples; s++)
                            {
                                CopySample(data, ref input, colorRow!, ref colorIndex, inputSampleBytes, outputSampleBytes);
                            }

                            if (hasAlphaSamples)
                            {
                                if (alphaRow != null)
                                {
                                    CopySample(data, ref input, alphaRow, ref alphaIndex, inputSampleBytes, outputSampleBytes);
                                }
                                else
                                {
                                    input += inputSampleBytes;
                                }
                            }
                        }

                        colorWriter.Write(colorRow!, 0, colorRow!.Length);
                    }

                    if (usePaletteAlpha)
                    {
                        for (var x = 0; x < width; x++)
                        {
                            alphaRow![x] = palette!.GetAlpha(raw.GetPackedSample(rowStart, x));
                        }
                    }

                    alphaWriter?.Write(alphaRow!, 0, alphaRow!.Length);

                    if (keyMaskRow != null)
                    {
                        // A key color exists only without alpha samples, so the pixels follow each other without a gap.
                        Array.Clear(keyMaskRow, 0, keyMaskRow.Length);
                        var input = rowStart;
                        for (var x = 0; x < width; x++)
                        {
                            if (IsKeyColor(data, input, transparentColor!))
                            {
                                keyMaskRow[x >> 3] |= (byte)(0x80 >> (x & 7));
                            }

                            input += colorSamples * 2;
                        }

                        keyMaskWriter!.Write(keyMaskRow, 0, keyMaskRow.Length);
                    }
                }

                return new PngImageData(
                    colorWriter.Finish(),
                    colorSpace,
                    outputBitDepth,
                    alphaWriter?.Finish(),
                    usePaletteAlpha ? 8 : outputBitDepth,
                    colorKeyMask,
                    keyMaskWriter?.Finish());
            }
        }

        /// <summary>
        /// Whether the 16-bit color samples of the pixel starting at <paramref name="index"/> equal the key color.
        /// </summary>
        private static bool IsKeyColor(byte[] data, int index, ushort[] key)
        {
            for (var s = 0; s < key.Length; s++)
            {
                if (((data[index] << 8) | data[index + 1]) != key[s])
                {
                    return false;
                }

                index += 2;
            }

            return true;
        }

        private static void CopySample(byte[] input, ref int inputIndex, byte[] output, ref int outputIndex, int inputSampleBytes, int outputSampleBytes)
        {
            if (inputSampleBytes == outputSampleBytes)
            {
                output[outputIndex++] = input[inputIndex++];
                if (inputSampleBytes == 2)
                {
                    output[outputIndex++] = input[inputIndex++];
                }

                return;
            }

            // 16 bits to 8 bits, rounded.
            var value = (input[inputIndex] << 8) | input[inputIndex + 1];
            inputIndex += 2;
            output[outputIndex++] = (byte)(((value * 255) + 32767) / 65535);
        }

        private static ArrayToken CreateIndexedColorSpace(Palette palette)
        {
            var rgb = palette.GetRgbValues();
            var hex = new StringBuilder(rgb.Length * 2);
            foreach (var b in rgb)
            {
                hex.Append(b.ToString("X2"));
            }

            return new ArrayToken(new IToken[]
            {
                NameToken.Indexed,
                NameToken.Devicergb,
                new NumericToken(palette.Count - 1),
                new HexToken(hex.ToString().AsSpan())
            });
        }
    }
}
