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

        private const int HeaderLength = 12;

        /// <summary>
        /// Refuses a file whose leading bytes are not those of PNG, JPEG, GIF, BMP, TIFF (either
        /// byte order) or WebP. Reads at most 12 bytes and never decodes, so a well-headed but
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

            // TGA and PCX have no leading signature worth trusting (a TGA has no magic number at
            // all), so a .tga or .pcx file is let through on its extension and Rhino's own answer is
            // the only guard for it. Every other file must match a signature.
            var ext = Path.GetExtension(path);
            if (string.Equals(ext, ".tga", StringComparison.OrdinalIgnoreCase)
                || string.Equals(ext, ".pcx", StringComparison.OrdinalIgnoreCase))
                return null;

            if (!HasImageSignature(header, read))
                return $"File is not a recognized image: {path}. Its first bytes are not those of a PNG, JPEG, GIF, BMP, TIFF or WebP image, and other formats are refused (.tga and .pcx are accepted by extension)";
            return null;
        }

        private static bool StartsWith(byte[] h, int read, params byte[] sig)
        {
            if (read < sig.Length) return false;
            for (int i = 0; i < sig.Length; i++)
                if (h[i] != sig[i]) return false;
            return true;
        }

        // "BM" alone is two letters any text can start with, so the four reserved bytes that
        // follow the file size in a BMP header, always zero, are required as well.
        private static bool IsBmp(byte[] h, int read)
        {
            return StartsWith(h, read, 0x42, 0x4D) && read >= 10
                && h[6] == 0 && h[7] == 0 && h[8] == 0 && h[9] == 0;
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
                    && h[8] == 0x57 && h[9] == 0x45 && h[10] == 0x42 && h[11] == 0x50);   // WebP
        }
    }
}
