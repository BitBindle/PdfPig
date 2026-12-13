namespace UglyToad.PdfPig.Images.Png
{
    using System.IO;

    internal static class StreamHelper
    {
        public static bool TryReadHeaderBytes(Stream stream, out byte[] bytes)
        {
            bytes = new byte[8];

            // A stream can return fewer bytes than asked for before its end, for example a network stream.
            var total = 0;
            int read;
            while (total < bytes.Length && (read = stream.Read(bytes, total, bytes.Length - total)) > 0)
            {
                total += read;
            }

            return total == bytes.Length;
        }
    }
}