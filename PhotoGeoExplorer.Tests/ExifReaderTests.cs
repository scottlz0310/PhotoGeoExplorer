using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Services;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.PixelFormats;

namespace PhotoGeoExplorer.Tests;

public sealed class ExifReaderTests
{
    [Fact]
    public async Task GetMetadataAsyncJpegWithExifSubIfdButNoDateTimeTagsDoesNotThrow()
    {
        var root = CreateTempDirectory();
        try
        {
            var jpgPath = Path.Combine(root, "no_datetime.jpg");

            using (var image = new Image<Rgba32>(100, 100))
            {
                var exifProfile = new ExifProfile();
                // ExifVersion を設定して ExifSubIfdDirectory を生成させる（Date/Time Original は意図的に設定しない）
                exifProfile.SetValue(ExifTag.ExifVersion, new byte[] { 0x30, 0x32, 0x32, 0x30 });
                image.Metadata.ExifProfile = exifProfile;
                await image.SaveAsync(jpgPath, new JpegEncoder()).ConfigureAwait(true);
            }

            // MetadataException をスローせずに正常完了することを確認する
            // Date/Time Original 不在時はファイル更新日時にフォールバックするため TakenAt は非 null になる
            var metadata = await ExifReader.GetMetadataAsync(jpgPath, CancellationToken.None).ConfigureAwait(true);

            Assert.NotNull(metadata);
            Assert.NotNull(metadata.TakenAt);
        }
        finally
        {
            TryDeleteDirectory(root);
        }
    }

    [Fact]
    public async Task GetMetadataAsyncNonImageFileReturnsNull()
    {
        var root = CreateTempDirectory();
        try
        {
            var txtPath = Path.Combine(root, "test.txt");
            await File.WriteAllTextAsync(txtPath, "test content").ConfigureAwait(true);

            var metadata = await ExifReader.GetMetadataAsync(txtPath, CancellationToken.None).ConfigureAwait(true);

            Assert.Null(metadata);
        }
        finally
        {
            TryDeleteDirectory(root);
        }
    }

    [Fact]
    public async Task GetMetadataAsyncNonExistentFileReturnsNull()
    {
        var nonExistentPath = Path.Combine(Path.GetTempPath(), $"nonexistent_{Guid.NewGuid():N}.jpg");
        Assert.False(File.Exists(nonExistentPath));

        var metadata = await ExifReader.GetMetadataAsync(nonExistentPath, CancellationToken.None).ConfigureAwait(true);

        Assert.Null(metadata);
    }

    [Fact]
    public async Task GetMetadataSyncReadsSameMetadataAsAsync()
    {
        var root = CreateTempDirectory();
        try
        {
            var jpgPath = Path.Combine(root, "sync.jpg");

            using (var image = new Image<Rgba32>(100, 100))
            {
                var exifProfile = new ExifProfile();
                exifProfile.SetValue(ExifTag.DateTimeOriginal, "2024:01:15 12:30:00");
                image.Metadata.ExifProfile = exifProfile;
                await image.SaveAsync(jpgPath, new JpegEncoder()).ConfigureAwait(true);
            }

            var metadata = ExifReader.GetMetadata(jpgPath);

            Assert.NotNull(metadata);
            Assert.NotNull(metadata.TakenAt);
            Assert.Equal(2024, metadata.TakenAt.Value.Year);
            Assert.Equal(1, metadata.TakenAt.Value.Month);
            Assert.Equal(15, metadata.TakenAt.Value.Day);
        }
        finally
        {
            TryDeleteDirectory(root);
        }
    }

    [Theory]
    [InlineData("M", 330, 330, 2)]
    [InlineData("T", 65, 65, 1)]
    [InlineData(null, 90, 90, 0)]
    [InlineData("M", 360, 0, 2)]
    public async Task GetMetadataAsyncReadsTheShotDirection(string? reference, int written, double expected, int expectedReference)
    {
        var profile = new ExifProfile();
        profile.SetValue(ExifTag.GPSImgDirection, new Rational((uint)written, 1));
        if (reference is not null)
        {
            profile.SetValue(ExifTag.GPSImgDirectionRef, reference);
        }

        profile.SetValue(ExifTag.FocalLengthIn35mmFilm, (ushort)28);

        var metadata = await ReadJpegAsync(profile, width: 160, height: 120).ConfigureAwait(true);

        Assert.NotNull(metadata.ShotDirection);
        Assert.Equal(expected, metadata.ShotDirection.Degrees);
        Assert.Equal((ShotDirectionReference)expectedReference, metadata.ShotDirection.Reference);
        Assert.Equal(63.4, metadata.ShotDirection.HorizontalFieldOfViewDegrees, precision: 1);
    }

    [Theory]
    // 縦位置: 保存が横長で Orientation が 90 度回転
    [InlineData(160, 120, (ushort)6, (ushort)28, 49.7)]
    // 焦点距離がない写真は固定の画角
    [InlineData(160, 120, (ushort)1, null, 60)]
    public async Task GetMetadataAsyncTakesTheFieldOfViewFromTheDisplayedImage(
        int width, int height, ushort orientation, ushort? focalLength, double expected)
    {
        var profile = new ExifProfile();
        profile.SetValue(ExifTag.GPSImgDirection, new Rational(10, 1));
        profile.SetValue(ExifTag.Orientation, orientation);
        if (focalLength is { } value)
        {
            profile.SetValue(ExifTag.FocalLengthIn35mmFilm, value);
        }

        var metadata = await ReadJpegAsync(profile, width, height).ConfigureAwait(true);

        Assert.NotNull(metadata.ShotDirection);
        Assert.Equal(expected, metadata.ShotDirection.HorizontalFieldOfViewDegrees, precision: 1);
    }

    [Theory]
    [InlineData(null, 1u)]
    [InlineData(361u, 1u)]
    [InlineData(1u, 0u)]
    public async Task GetMetadataAsyncIgnoresAMissingOrInvalidShotDirection(uint? numerator, uint denominator)
    {
        var profile = new ExifProfile();
        profile.SetValue(ExifTag.GPSImgDirectionRef, "M");
        if (numerator is { } value)
        {
            profile.SetValue(ExifTag.GPSImgDirection, new Rational(value, denominator, false));
        }

        var metadata = await ReadJpegAsync(profile, width: 160, height: 120).ConfigureAwait(true);

        Assert.Null(metadata.ShotDirection);
    }

    private static async Task<PhotoMetadata> ReadJpegAsync(ExifProfile profile, int width, int height)
    {
        var root = CreateTempDirectory();
        try
        {
            var jpgPath = Path.Combine(root, "direction.jpg");
            using (var image = new Image<Rgba32>(width, height))
            {
                image.Metadata.ExifProfile = profile;
                await image.SaveAsync(jpgPath, new JpegEncoder()).ConfigureAwait(true);
            }

            var metadata = await ExifReader.GetMetadataAsync(jpgPath, CancellationToken.None).ConfigureAwait(true);
            Assert.NotNull(metadata);
            return metadata;
        }
        finally
        {
            TryDeleteDirectory(root);
        }
    }

    private static string CreateTempDirectory()
    {
        var root = Path.Combine(Path.GetTempPath(), "PhotoGeoExplorerTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
