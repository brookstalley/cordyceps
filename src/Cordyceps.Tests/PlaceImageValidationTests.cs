using System;
using System.Collections.Generic;
using System.IO;
using Cordyceps.Core;
using Xunit;

namespace Cordyceps.Tests;

public class PlaceImageValidationTests
{
    private static readonly byte[] Png = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0 };

    private static string TempFile(byte[] bytes, string ext = ".png")
    {
        var path = Path.Combine(Path.GetTempPath(), $"cordyceps-place-image-{Guid.NewGuid():N}{ext}");
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static byte[] Pad(params byte[] head)
    {
        var b = new byte[16];
        Array.Copy(head, b, head.Length);
        return b;
    }

    public static IEnumerable<object[]> ImageHeaders => new[]
    {
        new object[] { "png", Png },
        new object[] { "jpeg", Pad(0xFF, 0xD8, 0xFF, 0xE0) },
        new object[] { "gif87a", Pad(0x47, 0x49, 0x46, 0x38, 0x37, 0x61) },
        new object[] { "gif89a", Pad(0x47, 0x49, 0x46, 0x38, 0x39, 0x61) },
        new object[] { "bmp", Pad(0x42, 0x4D) },
        new object[] { "tiff-le", Pad(0x49, 0x49, 0x2A, 0x00) },
        new object[] { "tiff-be", Pad(0x4D, 0x4D, 0x00, 0x2A) },
        new object[] { "bigtiff-le", Pad(0x49, 0x49, 0x2B, 0x00) },
        new object[] { "bigtiff-be", Pad(0x4D, 0x4D, 0x00, 0x2B) },
        new object[] { "hdr-radiance", Pad(0x23, 0x3F, 0x52, 0x41, 0x44, 0x49, 0x41, 0x4E, 0x43, 0x45) },
        new object[] { "hdr-rgbe", Pad(0x23, 0x3F, 0x52, 0x47, 0x42, 0x45) },
        new object[] { "exr", Pad(0x76, 0x2F, 0x31, 0x01) },
        new object[] { "psd", Pad(0x38, 0x42, 0x50, 0x53) },
        new object[] { "jp2", Pad(0x00, 0x00, 0x00, 0x0C, 0x6A, 0x50, 0x20, 0x20) },
        new object[] { "j2k", Pad(0xFF, 0x4F, 0xFF, 0x51) },
        new object[] { "heic", Pad(0, 0, 0, 0x18, 0x66, 0x74, 0x79, 0x70, 0x68, 0x65, 0x69, 0x63) },
        new object[] { "avif", Pad(0, 0, 0, 0x1C, 0x66, 0x74, 0x79, 0x70, 0x61, 0x76, 0x69, 0x66) },
        new object[] { "dds", Pad(0x44, 0x44, 0x53, 0x20) },
        new object[] { "pcx", Pad(0x0A, 0x05, 0x01) },
        new object[] { "webp", Pad(0x52, 0x49, 0x46, 0x46, 0, 0, 0, 0, 0x57, 0x45, 0x42, 0x50) },
    };

    [Theory]
    [MemberData(nameof(ImageHeaders))]
    public void Accepts_EachImageFormat(string label, byte[] bytes)
    {
        var path = TempFile(bytes, ".dat");
        try { Assert.Null(PlaceImageValidation.Validate(path, 200, 150)); }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Error_WhenTextFileHasImageExtension()
    {
        var path = TempFile(System.Text.Encoding.UTF8.GetBytes("this is not a picture at all"));
        try
        {
            var result = PlaceImageValidation.Validate(path, 200, 150);
            Assert.StartsWith("File is not a recognized image:", result);
            Assert.Contains(path, result);
            Assert.Contains("PNG", result);
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public void Error_WhenFileEmptyOrShorterThanAnySignature(int length)
    {
        var path = TempFile(new byte[length]);
        try { Assert.NotNull(PlaceImageValidation.Validate(path, 200, 150)); }
        finally { File.Delete(path); }
    }

    // Uncompressed true-colour TGA header: no colour map, type 2, 24 bits per pixel.
    private static byte[] TgaHeader()
    {
        var b = new byte[18];
        b[2] = 2;
        b[16] = 24;
        return b;
    }

    [Theory]
    [InlineData(".tga")]
    [InlineData(".TGA")]
    public void Accepts_TgaHeaderUnderTgaExtension(string ext)
    {
        var path = TempFile(TgaHeader(), ext);
        try { Assert.Null(PlaceImageValidation.Validate(path, 200, 150)); }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData(".png")]
    [InlineData(".dat")]
    [InlineData("")]
    public void Error_WhenTgaHeaderIsUnderAnotherExtension(string ext)
    {
        var path = TempFile(TgaHeader(), ext);
        try { Assert.StartsWith("File is not a recognized image:", PlaceImageValidation.Validate(path, 200, 150)); }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData(".pcx")]
    [InlineData(".png")]
    [InlineData("")]
    public void Accepts_PcxHeaderUnderAnyExtension(string ext)
    {
        var path = TempFile(Pad(0x0A, 0x05, 0x01), ext);
        try { Assert.Null(PlaceImageValidation.Validate(path, 200, 150)); }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData(".tga")]
    [InlineData(".pcx")]
    public void Error_WhenTextFileHasTgaOrPcxExtension(string ext)
    {
        var path = TempFile(System.Text.Encoding.UTF8.GetBytes("notes about the picture, plain text, long enough"), ext);
        try { Assert.StartsWith("File is not a recognized image:", PlaceImageValidation.Validate(path, 200, 150)); }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Error_WhenTgaIsEmpty()
    {
        var path = TempFile(new byte[0], ".tga");
        try { Assert.Contains("empty", PlaceImageValidation.Validate(path, 200, 150)); }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData("isom")]
    [InlineData("qt  ")]
    [InlineData("M4A ")]
    public void Error_WhenTheFileIsAVideoOrAudioContainer(string brand)
    {
        var head = new byte[] { 0, 0, 0, 0x18, 0x66, 0x74, 0x79, 0x70 };
        var bytes = Pad(System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Concat(head, System.Text.Encoding.ASCII.GetBytes(brand))));
        var path = TempFile(bytes, ".heic");
        try { Assert.StartsWith("File is not a recognized image:", PlaceImageValidation.Validate(path, 200, 150)); }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Error_WhenTextStartsWithTheLettersOfABmpHeader()
    {
        var path = TempFile(System.Text.Encoding.UTF8.GetBytes("BM is how this note about bitmaps begins"), ".bmp");
        try { Assert.StartsWith("File is not a recognized image:", PlaceImageValidation.Validate(path, 200, 150)); }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Error_WhenTextFileHasNoExtension()
    {
        var path = TempFile(System.Text.Encoding.UTF8.GetBytes("plain text, not a picture"), "");
        try { Assert.StartsWith("File is not a recognized image:", PlaceImageValidation.Validate(path, 200, 150)); }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Error_WhenSignatureIsTruncated()
    {
        var path = TempFile(new byte[] { 0x89, 0x50, 0x4E, 0x47 });
        try { Assert.StartsWith("File is not a recognized image:", PlaceImageValidation.Validate(path, 200, 150)); }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Error_WhenFileCannotBeRead()
    {
        if (OperatingSystem.IsWindows()) return; // permission bits are the unreadable-file lever here
        var path = TempFile(Png);
        try
        {
            File.SetUnixFileMode(path, UnixFileMode.None);
            if (Environment.UserName == "root") return; // root reads anything
            var result = PlaceImageValidation.Validate(path, 200, 150);
            Assert.StartsWith("Image file could not be read:", result);
            Assert.Contains(path, result);
        }
        finally
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            File.Delete(path);
        }
    }

    // A real, existing file so the path/exists checks pass and dimension checks are exercised.
    private static string TempImage()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cordyceps-place-image-{Guid.NewGuid():N}.png");
        File.WriteAllBytes(path, Png); // PNG signature, content irrelevant
        return path;
    }

    [Fact]
    public void Valid_WhenFileExistsAndDimensionsPositive()
    {
        var path = TempImage();
        try
        {
            Assert.Null(PlaceImageValidation.Validate(path, 200, 150));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Error_WhenPathMissing(string path)
    {
        Assert.Equal("path is required", PlaceImageValidation.Validate(path, 200, 150));
    }

    [Theory]
    [InlineData("art.png")]
    [InlineData("textures/art.png")]
    public void Error_WhenPathRelative(string relative)
    {
        // Normalize separators per-platform so the case is meaningful on Windows and macOS.
        relative = relative.Replace('/', Path.DirectorySeparatorChar);
        var result = PlaceImageValidation.Validate(relative, 200, 150);
        Assert.StartsWith("path must be an absolute path", result);
        Assert.Contains(relative, result);
    }

    [Fact]
    public void RelativePath_RejectedEvenIfFileExistsInCwd()
    {
        // A relative path that File.Exists would accept against the process CWD must still be
        // rejected — the absolute-path rule fires before the existence check.
        var fileName = $"cordyceps-relative-{Guid.NewGuid():N}.png";
        var cwdPath = Path.Combine(Directory.GetCurrentDirectory(), fileName);
        File.WriteAllBytes(cwdPath, Png);
        try
        {
            Assert.True(File.Exists(fileName)); // relative form resolves against CWD
            var result = PlaceImageValidation.Validate(fileName, 200, 150);
            Assert.StartsWith("path must be an absolute path", result);
        }
        finally
        {
            File.Delete(cwdPath);
        }
    }

    [Fact]
    public void AbsolutePath_PassesTheRootedCheck()
    {
        // A rooted-but-missing path must get past the absolute-path rule and fail on existence
        // instead (proves rooted paths are accepted by the new check).
        var rooted = Path.Combine(Path.GetTempPath(), $"cordyceps-rooted-missing-{Guid.NewGuid():N}.png");
        Assert.True(Path.IsPathRooted(rooted));
        Assert.StartsWith("Image file not found:", PlaceImageValidation.Validate(rooted, 200, 150));
    }

    [Fact]
    public void Error_WhenFileDoesNotExist()
    {
        var missing = Path.Combine(Path.GetTempPath(), $"cordyceps-does-not-exist-{Guid.NewGuid():N}.png");
        var result = PlaceImageValidation.Validate(missing, 200, 150);
        Assert.StartsWith("Image file not found:", result);
        Assert.Contains(missing, result);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    public void Error_WhenWidthNotPositive(double width)
    {
        var path = TempImage();
        try
        {
            Assert.Equal("width must be greater than 0", PlaceImageValidation.Validate(path, width, 150));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    public void Error_WhenHeightNotPositive(double height)
    {
        var path = TempImage();
        try
        {
            Assert.Equal("height must be greater than 0", PlaceImageValidation.Validate(path, 200, height));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void PathMissing_TakesPrecedenceOverDimensions()
    {
        // Missing path is reported before non-positive dimensions (checked first).
        Assert.Equal("path is required", PlaceImageValidation.Validate(null, -5, -5));
    }
}
