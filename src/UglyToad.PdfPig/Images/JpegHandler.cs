namespace UglyToad.PdfPig.Images
{
    using System;
    using System.IO;

    internal static class JpegHandler
    {
        private const byte MarkerStart = 255;
        private const byte StartOfImage = 216;

        /// <summary>
        /// Length of the fixed part of a start of frame segment after the length field:
        /// precision (1), height (2), width (2) and number of components (1).
        /// </summary>
        private const int StartOfFrameHeaderLength = 6;

        /// <summary>
        /// Length of the Adobe APP14 segment after the length field:
        /// "Adobe" (5), version (2), flags0 (2), flags1 (2) and transform (1).
        /// </summary>
        private const int AdobeSegmentLength = 12;

        /// <summary>
        /// Reads the frame header and the Adobe APP14 marker (if any) of the JPEG in the stream.
        /// Reading stops at the first start of scan marker. The stream is left positioned somewhere inside the image.
        /// </summary>
        /// <exception cref="InvalidOperationException">The stream does not contain a well formed JPEG header.</exception>
        public static JpegInformation GetInformation(Stream stream)
        {
            if (stream is null)
            {
                throw new ArgumentNullException(nameof(stream));
            }

            if (!HasRecognizedHeader(stream))
            {
                throw new InvalidOperationException("The input stream did not start with the expected JPEG header [ 255 216 ]");
            }

            var shortBuffer = new byte[2];

            var hasFrame = false;
            var frameMarker = default(JpegMarker);
            var bitsPerComponent = 0;
            var height = 0;
            var width = 0;
            var numberOfComponents = 0;

            var hasAdobeMarker = false;
            byte? adobeColorTransform = null;

            // A hierarchical image starts with a DHP segment and its first frame can use SOF1 or SOF2,
            // so the marker of the first frame alone does not show that the image is hierarchical.
            var hasHierarchicalMarker = false;

            var marker = (JpegMarker)ReadSegmentMarker(stream);

            // The frame header and the APPn segments precede the first scan, nothing after it is needed.
            while (marker != JpegMarker.EndOfImage && marker != JpegMarker.StartOfScan)
            {
                if (HasNoLength(marker))
                {
                    marker = (JpegMarker)ReadSegmentMarker(stream);
                    continue;
                }

                var length = ReadShort(stream, shortBuffer);

                if (length < 2)
                {
                    throw new InvalidOperationException($"The JPEG segment with marker 0x{(byte)marker:X2} has an invalid length of {length}.");
                }

                var remaining = length - 2;

                if (marker == JpegMarker.DefineHierarchicalProgression || marker == JpegMarker.ExpandReferenceComponents)
                {
                    hasHierarchicalMarker = true;
                }

                if (IsStartOfFrame(marker) && !hasFrame)
                {
                    if (remaining < StartOfFrameHeaderLength)
                    {
                        throw new InvalidOperationException($"The JPEG start of frame segment has an invalid length of {length}.");
                    }

                    bitsPerComponent = ReadByte(stream);
                    height = ReadShort(stream, shortBuffer);
                    width = ReadShort(stream, shortBuffer);
                    numberOfComponents = ReadByte(stream);
                    remaining -= StartOfFrameHeaderLength;

                    // Each component has an identifier, sampling factors and a quantization table selector.
                    if (remaining < numberOfComponents * 3)
                    {
                        throw new InvalidOperationException(
                            $"The JPEG start of frame segment has a length of {length} which is too short for {numberOfComponents} components.");
                    }

                    frameMarker = marker;
                    hasFrame = true;
                }
                else if (marker == JpegMarker.ApplicationSpecific14 && !hasAdobeMarker && remaining >= AdobeSegmentLength)
                {
                    var adobe = new byte[AdobeSegmentLength];
                    ReadFully(stream, adobe, AdobeSegmentLength);
                    remaining -= AdobeSegmentLength;

                    if (adobe[0] == 'A' && adobe[1] == 'd' && adobe[2] == 'o' && adobe[3] == 'b' && adobe[4] == 'e')
                    {
                        hasAdobeMarker = true;
                        adobeColorTransform = adobe[11];
                    }
                }

                Skip(stream, remaining);

                marker = (JpegMarker)ReadSegmentMarker(stream);
            }

            if (!hasFrame)
            {
                throw new InvalidOperationException("File was a valid JPEG but the width and height could not be determined.");
            }

            return new JpegInformation(width, height, bitsPerComponent, numberOfComponents, frameMarker, hasAdobeMarker, adobeColorTransform, hasHierarchicalMarker);
        }

        /// <summary>
        /// Whether the marker is one of the start of frame markers SOF0 to SOF15.
        /// 0xC4 (DHT), 0xC8 (JPG) and 0xCC (DAC) are in the same range but are not start of frame markers.
        /// </summary>
        private static bool IsStartOfFrame(JpegMarker marker)
        {
            var value = (byte)marker;

            return value >= 0xC0 && value <= 0xCF
                   && marker != JpegMarker.DefineHuffmanTable
                   && marker != JpegMarker.JpegExtension
                   && marker != JpegMarker.DefineArithmeticCodingConditioning;
        }

        private static bool HasNoLength(JpegMarker marker)
        {
            return marker == JpegMarker.StartOfImage
                   || marker == JpegMarker.Temporary
                   || (marker >= JpegMarker.Restart0 && marker <= JpegMarker.Restart7);
        }

        private static bool HasRecognizedHeader(Stream stream)
        {
            return stream.ReadByte() == MarkerStart
                   && stream.ReadByte() == StartOfImage;
        }

        /// <summary>
        /// Reads the next marker, skipping any fill bytes (0xFF) and any bytes before the marker.
        /// </summary>
        private static byte ReadSegmentMarker(Stream stream)
        {
            var previousWasMarkerStart = false;
            int currentValue;
            while ((currentValue = stream.ReadByte()) != -1)
            {
                var b = (byte)currentValue;

                // 0xFF 0x00 is a stuffed data byte, not a marker.
                if (previousWasMarkerStart && b != MarkerStart && b != 0)
                {
                    return b;
                }

                previousWasMarkerStart = b == MarkerStart;
            }

            throw new InvalidOperationException("The JPEG stream ended unexpectedly while looking for the next marker.");
        }

        private static void Skip(Stream stream, int count)
        {
            if (count <= 0)
            {
                return;
            }

            if (stream.CanSeek)
            {
                if (stream.Length - stream.Position < count)
                {
                    throw new InvalidOperationException("The JPEG stream ended in the middle of a marker segment.");
                }

                stream.Seek(count, SeekOrigin.Current);
                return;
            }

            var buffer = new byte[Math.Min(count, 4096)];
            while (count > 0)
            {
                var read = stream.Read(buffer, 0, Math.Min(count, buffer.Length));

                if (read <= 0)
                {
                    throw new InvalidOperationException("The JPEG stream ended in the middle of a marker segment.");
                }

                count -= read;
            }
        }

        private static void ReadFully(Stream stream, byte[] buffer, int count)
        {
            var offset = 0;
            while (offset < count)
            {
                var read = stream.Read(buffer, offset, count - offset);

                if (read <= 0)
                {
                    throw new InvalidOperationException("The JPEG stream ended in the middle of a marker segment.");
                }

                offset += read;
            }
        }

        private static byte ReadByte(Stream stream)
        {
            var value = stream.ReadByte();

            if (value == -1)
            {
                throw new InvalidOperationException("The JPEG stream ended in the middle of a marker segment.");
            }

            return (byte)value;
        }

        private static ushort ReadShort(Stream stream, byte[] buffer)
        {
            ReadFully(stream, buffer, 2);

            return (ushort)((buffer[0] << 8) + buffer[1]);
        }
    }
}
