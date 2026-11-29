namespace UglyToad.PdfPig.Images.Png
{
    using System;

    internal sealed class Palette
    {
        public bool HasAlphaValues { get; private set; }

        public byte[] Data { get; }

        /// <summary>
        /// Creates a palette object. Input palette data length from PLTE chunk must be a multiple of 3.
        /// </summary>
        public Palette(ReadOnlySpan<byte> data)
        {
            Data = new byte[data.Length * 4 / 3];
            var dataIndex = 0;
            for (var i = 0; i < data.Length; i += 3)
            {
                Data[dataIndex++] = data[i];
                Data[dataIndex++] = data[i + 1];
                Data[dataIndex++] = data[i + 2];
                Data[dataIndex++] = 255;
            }
        }

        /// <summary>
        /// Adds transparency values from tRNS chunk.
        /// </summary>
        public void SetAlphaValues(ReadOnlySpan<byte> bytes)
        {
            HasAlphaValues = true;

            // A tRNS chunk must not have more entries than the palette, ignore the extra values.
            for (var i = 0; i < bytes.Length && i * 4 < Data.Length; i++)
            {
                Data[i * 4 + 3] = bytes[i];
            }
        }

        /// <summary>
        /// The number of entries in the palette.
        /// </summary>
        public int Count => Data.Length / 4;

        /// <summary>
        /// The alpha value of the entry, 255 for an entry without a tRNS value.
        /// </summary>
        public byte GetAlpha(int index) => index < Count ? Data[index * 4 + 3] : (byte)255;

        /// <summary>
        /// The red, green and blue values of each entry.
        /// </summary>
        public byte[] GetRgbValues()
        {
            var result = new byte[Count * 3];
            for (var i = 0; i < Count; i++)
            {
                result[i * 3] = Data[i * 4];
                result[i * 3 + 1] = Data[i * 4 + 1];
                result[i * 3 + 2] = Data[i * 4 + 2];
            }

            return result;
        }

        public Pixel GetPixel(int index)
        {
            var start = index * 4;
            if (start >= Data.Length)
            {
                throw new InvalidOperationException($"The PNG image uses palette index {index} but the palette has only {Data.Length / 4} entries.");
            }

            return new Pixel(Data[start], Data[start + 1], Data[start + 2], Data[start + 3], false);
        }
    }
}