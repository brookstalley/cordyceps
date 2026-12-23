using System;
using System.IO;

namespace Cordyceps.Core
{
    /// <summary>
    /// Pure, host-free validation for <c>rhino_scene(action='place_image')</c>.
    ///
    /// Validates the value constraints of a PictureFrame placement request — the path must be
    /// absolute, the file must exist, the dimensions must be positive and the file must start like an image. Presence/required-ness of the numeric
    /// placement params (<c>x</c>/<c>y</c>/<c>z</c>/<c>width</c>/<c>height</c>) is enforced
    /// upstream by <see cref="UnifiedToolHelpers.ValidateAction"/> (which excludes NaN doubles
    /// from the provided-params set), so this only checks the values themselves.
    ///
    /// Intentionally free of Grasshopper/RhinoCommon types (plane construction lives in the
    /// host handler) so it can be linked into and unit-tested by <c>Cordyceps.Tests</c>.
    /// </summary>
    public static class PlaceImageValidation
    {
        /// <summary>
        /// Returns an error message describing the first failed constraint, or <c>null</c> if
        /// the request is valid. The <c>!(x &gt; 0)</c> form also rejects <c>NaN</c>.
        /// </summary>
        public static string Validate(string path, double width, double height)
        {
            if (string.IsNullOrWhiteSpace(path))
                return "path is required";
            // A relative path can pass File.Exists against the plugin process's CWD yet break
            // later as a linked texture (resolved from a different directory) — require absolute.
            if (!Path.IsPathRooted(path))
                return $"path must be an absolute path (got relative path: {path})";
            if (!File.Exists(path))
                return $"Image file not found: {path}";
            if (!(width > 0))
                return "width must be greater than 0";
            if (!(height > 0))
                return "height must be greater than 0";
            return CheckIsImage(path);
        }

        private const int HeaderLength = 20;

        /// <summary>
        /// Refuses a file whose leading bytes are not those of an image format Cordyceps
        /// recognises (see <see cref="HasImageSignature"/>, plus PCX and, for a .tga extension,
        /// TGA header fields). Reads at most 20 bytes and never decodes, so a well-headed but
        /// truncated or corrupt file can still pass here; Rhino's own answer (AddPictureFrame
        /// returning an empty id) remains the second guard. A file that cannot be read is an
        /// error, never an empty header.
        /// </summary>
        private static string CheckIsImage(string path)
        {
            var header = new byte[HeaderLength];
            int read = 0;
            try
            {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    int n;
                    while (read < HeaderLength && (n = stream.Read(header, read, HeaderLength - read)) > 0)
                        read += n;
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException)
            {
                return $"Image file could not be read: {path} ({ex.Message})";
            }

            if (read == 0)
                return $"Image file is empty: {path}";

            // TGA has no magic number, so its header fields are checked, and only for a .tga
            // extension: the same bytes under another name are not trusted as a picture. PCX has a
            // magic byte and is checked under any extension. ASCII text fails both, since its bytes
            // are 0x20 or above where these fields need small values.
            if (HasImageSignature(header, read) || IsPcx(header, read)
                || (string.Equals(Path.GetExtension(path), ".tga", StringComparison.OrdinalIgnoreCase)
                    && IsTgaHeader(header, read)))
                return null;
            return $"File is not a recognized image: {path}. Its first bytes are not those of an image format Cordyceps recognises (such as PNG, JPEG, TIFF, BMP, GIF, WebP, HDR, EXR, TGA or PCX). Nothing was changed";
        }

        private static bool StartsWith(byte[] h, int read, params byte[] sig)
        {
            if (read < sig.Length) return false;
            for (int i = 0; i < sig.Length; i++)
                if (h[i] != sig[i]) return false;
            return true;
        }

        // HEIC, HEIF and AVIF share the "ftyp" box at bytes 4-7 with MP4, MOV and M4A, so the box
        // alone would let a video through. The major brand that follows says which it is.
        private static readonly string[] HeifBrands =
            { "heic", "heix", "heim", "heis", "hevc", "hevx", "mif1", "msf1", "avif", "avis" };

        private static bool IsHeifFamily(byte[] h, int read)
        {
            if (read < 12 || h[4] != 0x66 || h[5] != 0x74 || h[6] != 0x79 || h[7] != 0x70) return false;
            var brand = System.Text.Encoding.ASCII.GetString(h, 8, 4);
            return Array.IndexOf(HeifBrands, brand) >= 0;
        }

        // "BM" alone is two letters any text can start with, so the four reserved bytes that
        // follow the file size in a BMP header, always zero, are required as well.
        private static bool IsBmp(byte[] h, int read)
        {
            return StartsWith(h, read, 0x42, 0x4D) && read >= 10
                && h[6] == 0 && h[7] == 0 && h[8] == 0 && h[9] == 0;
        }

        // Byte 0 is the 0x0A manufacturer mark, byte 1 the version, byte 2 the encoding (1 = RLE).
        private static bool IsPcx(byte[] h, int read)
        {
            return read >= 3 && h[0] == 0x0A
                && (h[1] == 0 || (h[1] >= 2 && h[1] <= 5)) && h[2] == 1;
        }

        // Byte 1 colour-map type, byte 2 image type, byte 16 pixel depth.
        private static bool IsTgaHeader(byte[] h, int read)
        {
            if (read < 17) return false;
            bool type = h[2] == 1 || h[2] == 2 || h[2] == 3 || h[2] == 9 || h[2] == 10 || h[2] == 11;
            bool depth = h[16] == 8 || h[16] == 15 || h[16] == 16 || h[16] == 24 || h[16] == 32;
            return (h[1] == 0 || h[1] == 1) && type && depth;
        }

        private static bool Ascii(byte[] h, int read, string text)
        {
            if (read < text.Length) return false;
            for (int i = 0; i < text.Length; i++)
                if (h[i] != (byte)text[i]) return false;
            return true;
        }

        private static bool HasImageSignature(byte[] h, int read)
        {
            return StartsWith(h, read, 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A)   // PNG
                || StartsWith(h, read, 0xFF, 0xD8, 0xFF)                                  // JPEG
                || StartsWith(h, read, 0x47, 0x49, 0x46, 0x38, 0x37, 0x61)                // GIF87a
                || StartsWith(h, read, 0x47, 0x49, 0x46, 0x38, 0x39, 0x61)                // GIF89a
                || IsBmp(h, read)
                || StartsWith(h, read, 0x49, 0x49, 0x2A, 0x00)                            // TIFF little-endian
                || StartsWith(h, read, 0x4D, 0x4D, 0x00, 0x2A)                            // TIFF big-endian
                || (StartsWith(h, read, 0x52, 0x49, 0x46, 0x46) && read >= 12
                    && h[8] == 0x57 && h[9] == 0x45 && h[10] == 0x42 && h[11] == 0x50)    // WebP
                || StartsWith(h, read, 0x49, 0x49, 0x2B, 0x00)                            // BigTIFF little-endian
                || StartsWith(h, read, 0x4D, 0x4D, 0x00, 0x2B)                            // BigTIFF big-endian
                || Ascii(h, read, "#?RADIANCE") || Ascii(h, read, "#?RGBE")               // Radiance HDR
                || StartsWith(h, read, 0x76, 0x2F, 0x31, 0x01)                            // OpenEXR
                || StartsWith(h, read, 0x38, 0x42, 0x50, 0x53)                            // PSD
                || StartsWith(h, read, 0x00, 0x00, 0x00, 0x0C, 0x6A, 0x50, 0x20, 0x20)    // JPEG 2000 file
                || StartsWith(h, read, 0xFF, 0x4F, 0xFF, 0x51)                            // JPEG 2000 codestream
                || IsHeifFamily(h, read)
                || StartsWith(h, read, 0x44, 0x44, 0x53, 0x20);                           // DDS
        }
    }
}
