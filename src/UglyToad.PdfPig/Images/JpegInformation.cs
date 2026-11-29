namespace UglyToad.PdfPig.Images
{
    /// <summary>
    /// Information read from a JPEG image.
    /// </summary>
    internal class JpegInformation
    {
        /// <summary>
        /// Width of the image in pixels.
        /// </summary>
        public int Width { get; }

        /// <summary>
        /// Height of the image in pixels.
        /// A value of 0 means the height is defined later by a DNL marker.
        /// </summary>
        public int Height { get; }

        /// <summary>
        /// Bits per component (the sample precision of the frame).
        /// </summary>
        public int BitsPerComponent { get; }

        /// <summary>
        /// Number of components in the frame, usually 1 grayscale, 3 RGB (YCbCr), 4 CMYK (or YCCK).
        /// </summary>
        public int NumberOfComponents { get; }

        /// <summary>
        /// The start of frame marker (SOF0 to SOF15) of the first frame in the image.
        /// </summary>
        public JpegMarker StartOfFrameMarker { get; }

        /// <summary>
        /// Whether the image contains an Adobe APP14 marker segment.
        /// </summary>
        public bool HasAdobeMarker { get; }

        /// <summary>
        /// The color transform flag of the Adobe APP14 marker segment (0 none, 1 YCbCr, 2 YCCK),
        /// <see langword="null"/> if <see cref="HasAdobeMarker"/> is <see langword="false"/>.
        /// </summary>
        public byte? AdobeColorTransform { get; }

        /// <summary>
        /// Whether a DHP or EXP marker segment, which only hierarchical images contain, precedes the first frame.
        /// </summary>
        public bool HasHierarchicalMarker { get; }

        /// <summary>
        /// The number n of the SOFn marker of the frame.
        /// </summary>
        public int StartOfFrameNumber => (byte)StartOfFrameMarker - 0xC0;

        /// <summary>
        /// Whether the frame uses lossless coding (SOF3, SOF7, SOF11, SOF15) rather than the DCT.
        /// </summary>
        public bool IsLossless => StartOfFrameNumber % 4 == 3;

        /// <summary>
        /// Whether the image is hierarchical: it has a DHP or EXP marker segment, or its frame is a differential frame
        /// (SOF5 to SOF7, SOF13 to SOF15).
        /// </summary>
        public bool IsHierarchical => HasHierarchicalMarker || StartOfFrameNumber % 8 >= 5;

        /// <summary>
        /// Whether the frame uses arithmetic rather than Huffman entropy coding (SOF9 to SOF15).
        /// </summary>
        public bool IsArithmeticCoded => StartOfFrameNumber >= 8;

        /// <summary>
        /// Whether the frame is progressive (SOF2, SOF6, SOF10, SOF14).
        /// </summary>
        public bool IsProgressive => StartOfFrameNumber % 4 == 2;

        /// <summary>
        /// Create a new <see cref="JpegInformation"/>.
        /// </summary>
        public JpegInformation(
            int width,
            int height,
            int bitsPerComponent,
            int numberOfComponents,
            JpegMarker startOfFrameMarker = JpegMarker.StartOfBaselineDctFrame,
            bool hasAdobeMarker = false,
            byte? adobeColorTransform = null,
            bool hasHierarchicalMarker = false)
        {
            Width = width;
            Height = height;
            BitsPerComponent = bitsPerComponent;
            NumberOfComponents = numberOfComponents;
            StartOfFrameMarker = startOfFrameMarker;
            HasAdobeMarker = hasAdobeMarker;
            AdobeColorTransform = adobeColorTransform;
            HasHierarchicalMarker = hasHierarchicalMarker;
        }
    }
}
