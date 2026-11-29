namespace UglyToad.PdfPig.Images
{
    internal enum JpegMarker : byte
    {
        /// <summary>
        /// For temporary private use in arithmetic coding (TEM), has no length.
        /// </summary>
        Temporary = 0x01,
        /// <summary>
        /// Indicates that this is a baseline DCT-based JPEG, and specifies the width, height, number of components, and component subsampling.
        /// </summary>
        StartOfBaselineDctFrame = 0xC0,
        /// <summary>
        /// Start of frame for an extended sequential DCT-based JPEG using Huffman coding (SOF1).
        /// </summary>
        StartOfExtendedSequentialDctFrame = 0xC1,
        /// <summary>
        /// Indicates that this is a progressive DCT-based JPEG, and specifies the width, height, number of components, and component subsampling.
        /// </summary>
        StartOfProgressiveDctFrame = 0xC2,
        /// <summary>
        /// Start of frame for a lossless (sequential) JPEG using Huffman coding (SOF3).
        /// </summary>
        StartOfLosslessFrame = 0xC3,
        /// <summary>
        /// Specifies one or more Huffman tables.
        /// </summary>
        DefineHuffmanTable = 0xC4,
        /// <summary>
        /// Start of frame for a differential sequential DCT-based JPEG using Huffman coding (SOF5, hierarchical).
        /// </summary>
        StartOfDifferentialSequentialDctFrame = 0xC5,
        /// <summary>
        /// Start of frame for a differential progressive DCT-based JPEG using Huffman coding (SOF6, hierarchical).
        /// </summary>
        StartOfDifferentialProgressiveDctFrame = 0xC6,
        /// <summary>
        /// Start of frame for a differential lossless JPEG using Huffman coding (SOF7, hierarchical).
        /// </summary>
        StartOfDifferentialLosslessFrame = 0xC7,
        /// <summary>
        /// Reserved for JPEG extensions (JPG), not a start of frame marker.
        /// </summary>
        JpegExtension = 0xC8,
        /// <summary>
        /// Start of frame for an extended sequential DCT-based JPEG using arithmetic coding (SOF9).
        /// </summary>
        StartOfExtendedSequentialArithmeticFrame = 0xC9,
        /// <summary>
        /// Start of frame for a progressive DCT-based JPEG using arithmetic coding (SOF10).
        /// </summary>
        StartOfProgressiveArithmeticFrame = 0xCA,
        /// <summary>
        /// Start of frame for a lossless (sequential) JPEG using arithmetic coding (SOF11).
        /// </summary>
        StartOfLosslessArithmeticFrame = 0xCB,
        /// <summary>
        /// Defines arithmetic coding conditioning (DAC), not a start of frame marker.
        /// </summary>
        DefineArithmeticCodingConditioning = 0xCC,
        /// <summary>
        /// Start of frame for a differential sequential DCT-based JPEG using arithmetic coding (SOF13, hierarchical).
        /// </summary>
        StartOfDifferentialSequentialArithmeticFrame = 0xCD,
        /// <summary>
        /// Start of frame for a differential progressive DCT-based JPEG using arithmetic coding (SOF14, hierarchical).
        /// </summary>
        StartOfDifferentialProgressiveArithmeticFrame = 0xCE,
        /// <summary>
        /// Start of frame for a differential lossless JPEG using arithmetic coding (SOF15, hierarchical).
        /// </summary>
        StartOfDifferentialLosslessArithmeticFrame = 0xCF,
        /// <summary>
        /// Begins a top-to-bottom scan of the image. In baseline images, there is generally a single scan.
        /// Progressive images usually contain multiple scans. 
        /// </summary>
        StartOfScan = 0xDA,
        /// <summary>
        /// Specifies one or more quantization tables. 
        /// </summary>
        DefineQuantizationTable = 0xDB,
        /// <summary>
        /// Specifies the interval between RSTn markers, in Minimum Coded Units (MCUs).
        /// This marker is followed by two bytes indicating the fixed size so it can be treated like any other variable size segment.
        /// </summary>
        DefineRestartInterval = 0xDD,
        /// <summary>
        /// Define hierarchical progression (DHP), only present in hierarchical images, before the first frame.
        /// </summary>
        DefineHierarchicalProgression = 0xDE,
        /// <summary>
        /// Expand reference components (EXP), only present in hierarchical images.
        /// </summary>
        ExpandReferenceComponents = 0xDF,
        /// <summary>
        /// Inserted every r macroblocks.
        /// </summary>
        Restart0 = 0xD0,
        /// <summary>
        /// Inserted every r macroblocks.
        /// </summary>
        Restart1 = 0xD1,
        /// <summary>
        /// Inserted every r macroblocks.
        /// </summary>
        Restart2 = 0xD2,
        /// <summary>
        /// Inserted every r macroblocks.
        /// </summary>
        Restart3 = 0xD3,
        /// <summary>
        /// Inserted every r macroblocks.
        /// </summary>
        Restart4 = 0xD4,
        /// <summary>
        /// Inserted every r macroblocks.
        /// </summary>
        Restart5 = 0xD5,
        /// <summary>
        /// Inserted every r macroblocks.
        /// </summary>
        Restart6 = 0xD6,
        /// <summary>
        /// Inserted every r macroblocks.
        /// </summary>
        Restart7 = 0xD7,
        /// <summary>
        /// Marks the start of a JPEG image file.
        /// </summary>
        StartOfImage = 0xD8,
        /// <summary>
        /// Marks the end of a JPEG image file.
        /// </summary>
        EndOfImage = 0xD9,
        ApplicationSpecific0 = 0xE0,
        ApplicationSpecific1 = 0xE1,
        ApplicationSpecific2 = 0xE2,
        ApplicationSpecific3 = 0xE3,
        ApplicationSpecific4 = 0xE4,
        ApplicationSpecific5 = 0xE5,
        ApplicationSpecific6 = 0xE6,
        ApplicationSpecific7 = 0xE7,
        ApplicationSpecific8 = 0xE8,
        ApplicationSpecific9 = 0xE9,
        ApplicationSpecific10 = 0xEA,
        ApplicationSpecific11 = 0xEB,
        ApplicationSpecific12 = 0xEC,
        ApplicationSpecific13 = 0xED,
        ApplicationSpecific14 = 0xEE,
        ApplicationSpecific15 = 0xEF,
        /// <summary>
        /// Marks a text comment.
        /// </summary>
        Comment = 0xFE
    }
}