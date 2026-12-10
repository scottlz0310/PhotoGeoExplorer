using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MetadataExtractor;
using MetadataExtractor.Formats.Exif;
using MetadataExtractor.Formats.FileSystem;
using MetadataExtractor.Formats.Jpeg;
using MetadataExtractor.Formats.Png;
using MetadataExtractor.Formats.WebP;
using PhotoGeoExplorer.Models;

namespace PhotoGeoExplorer.Services;

/// <summary>
/// EXIF メタデータの読み取り責務を担う（MetadataExtractor 依存はこのクラスに局所化する）
/// </summary>
internal static class ExifReader
{
    public static Task<PhotoMetadata?> GetMetadataAsync(string filePath, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filePath);
        return Task.Run(() => ReadMetadata(filePath, cancellationToken), cancellationToken);
    }

    public static PhotoMetadata? GetMetadata(string filePath)
    {
        ArgumentNullException.ThrowIfNull(filePath);
        return ReadMetadata(filePath, CancellationToken.None);
    }

    private static PhotoMetadata? ReadMetadata(string filePath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        IReadOnlyList<MetadataExtractor.Directory> directories;
        try
        {
            directories = ImageMetadataReader.ReadMetadata(filePath);
        }
        catch (MetadataExtractor.ImageProcessingException ex)
        {
            AppLog.Error($"Failed to read metadata: {filePath}", ex);
            return null;
        }
        catch (IOException ex)
        {
            AppLog.Error($"Failed to read metadata: {filePath}", ex);
            return null;
        }
        catch (UnauthorizedAccessException ex)
        {
            AppLog.Error($"Failed to read metadata: {filePath}", ex);
            return null;
        }
        catch (NotSupportedException ex)
        {
            AppLog.Error($"Failed to read metadata: {filePath}", ex);
            return null;
        }
#pragma warning disable CA1031 // Do not catch general exception types
        catch (Exception ex)
        {
            // Catch any other unexpected exceptions from MetadataExtractor library
            // (e.g., IndexOutOfRangeException when processing certain MP3 files)
            // to prevent app crashes. These are logged and treated as metadata read failures.
            AppLog.Error($"Unexpected exception reading metadata: {filePath}", ex);
            return null;
        }
#pragma warning restore CA1031 // Do not catch general exception types

        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            var gpsDirectory = directories.OfType<GpsDirectory>().FirstOrDefault();
            GeoLocation? location = null;
            if (gpsDirectory is not null && gpsDirectory.TryGetGeoLocation(out var geoLocation))
            {
                location = geoLocation;
            }

            double? latitude = location?.Latitude;
            double? longitude = location?.Longitude;

            var exifIfd0 = directories.OfType<ExifIfd0Directory>().FirstOrDefault();
            var cameraMake = exifIfd0?.GetString(ExifDirectoryBase.TagMake);
            var cameraModel = exifIfd0?.GetString(ExifDirectoryBase.TagModel);

            var subIfd = directories.OfType<ExifSubIfdDirectory>().FirstOrDefault();
            DateTime? dateTime = null;
            if (subIfd is not null)
            {
                if (subIfd.TryGetDateTime(ExifDirectoryBase.TagDateTimeOriginal, out var dt))
                    dateTime = dt;
                else if (subIfd.TryGetDateTime(ExifDirectoryBase.TagDateTimeDigitized, out dt))
                    dateTime = dt;
            }

            if (dateTime is null)
            {
                var fileMeta = directories.OfType<FileMetadataDirectory>().FirstOrDefault();
                if (fileMeta is not null && fileMeta.TryGetDateTime(FileMetadataDirectory.TagFileModifiedDate, out var dt))
                    dateTime = dt;
            }

            DateTimeOffset? takenAt = null;
            if (dateTime.HasValue)
            {
                var localTime = DateTime.SpecifyKind(dateTime.Value, DateTimeKind.Local);
                takenAt = new DateTimeOffset(localTime);
            }

            return new PhotoMetadata(
                takenAt,
                cameraMake,
                cameraModel,
                latitude,
                longitude,
                hasGpsData: gpsDirectory is not null,
                shotDirection: ReadShotDirection(directories, gpsDirectory, exifIfd0, subIfd));
        }
        catch (MetadataExtractor.MetadataException ex)
        {
            AppLog.Error($"Partial metadata read failure: {filePath}", ex);
            return null;
        }
    }

    // 方向がない・範囲外の写真は null にする。方向だけがあり、焦点距離や寸法がない写真は、固定の画角にする
    private static ShotDirection? ReadShotDirection(
        IReadOnlyList<MetadataExtractor.Directory> directories,
        GpsDirectory? gpsDirectory,
        ExifIfd0Directory? exifIfd0,
        ExifSubIfdDirectory? subIfd)
    {
        if (gpsDirectory is null
            || !gpsDirectory.TryGetDouble(GpsDirectory.TagImgDirection, out var degrees)
            || !double.IsFinite(degrees)
            || degrees < 0
            || degrees > 360)
        {
            return null;
        }

        var reference = gpsDirectory.GetString(GpsDirectory.TagImgDirectionRef)?.Trim() switch
        {
            "T" => ShotDirectionReference.TrueNorth,
            "M" => ShotDirectionReference.MagneticNorth,
            _ => ShotDirectionReference.Unknown
        };

        var (width, height) = ReadPixelSize(directories, exifIfd0, subIfd);
        var fieldOfView = ShotDirection.HorizontalFieldOfView(
            ReadInt32(subIfd, ExifDirectoryBase.Tag35MMFilmEquivFocalLength),
            width,
            height,
            ReadInt32(exifIfd0, ExifDirectoryBase.TagOrientation));

        return new ShotDirection(degrees % 360, reference, fieldOfView);
    }

    // 画素数が入る場所は形式ごとに違う。形式のヘッダー、TIFF の IFD0、EXIF の記録値の順に採る
    private static (int? Width, int? Height) ReadPixelSize(
        IReadOnlyList<MetadataExtractor.Directory> directories,
        ExifIfd0Directory? exifIfd0,
        ExifSubIfdDirectory? subIfd)
    {
        var jpeg = directories.OfType<JpegDirectory>().FirstOrDefault();
        // PNG はチャンクごとにディレクトリーができるため、画素数を持つものを選ぶ
        var png = directories.OfType<PngDirectory>().FirstOrDefault(d => d.ContainsTag(PngDirectory.TagImageWidth));
        var webP = directories.OfType<WebPDirectory>().FirstOrDefault(d => d.ContainsTag(WebPDirectory.TagImageWidth));

        return (
            ReadInt32(jpeg, JpegDirectory.TagImageWidth)
                ?? ReadInt32(png, PngDirectory.TagImageWidth)
                ?? ReadInt32(webP, WebPDirectory.TagImageWidth)
                ?? ReadInt32(exifIfd0, ExifDirectoryBase.TagImageWidth)
                ?? ReadInt32(subIfd, ExifDirectoryBase.TagExifImageWidth),
            ReadInt32(jpeg, JpegDirectory.TagImageHeight)
                ?? ReadInt32(png, PngDirectory.TagImageHeight)
                ?? ReadInt32(webP, WebPDirectory.TagImageHeight)
                ?? ReadInt32(exifIfd0, ExifDirectoryBase.TagImageHeight)
                ?? ReadInt32(subIfd, ExifDirectoryBase.TagExifImageHeight));
    }

    private static int? ReadInt32(MetadataExtractor.Directory? directory, int tag)
        => directory is not null && directory.TryGetInt32(tag, out var value) ? value : null;
}
