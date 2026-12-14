using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace iPhoner
{
    public enum MediaCategory
    {
        Photo,
        Video,
        Sidecar,
        Other
    }

    public enum FolderLayout
    {
        ByYear,
        ByYearMonth,
        Flat,
        PreserveDeviceFolders
    }

    public sealed class DeviceInfo
    {
        public string DeviceId { get; set; }
        public string FriendlyName { get; set; }
        public string Description { get; set; }
        public string Manufacturer { get; set; }

        public bool IsAppleDevice
        {
            get
            {
                string m = Manufacturer ?? string.Empty;
                string f = FriendlyName ?? string.Empty;
                string d = Description ?? string.Empty;
                return m.IndexOf("Apple", StringComparison.OrdinalIgnoreCase) >= 0 ||
                       f.IndexOf("iPhone", StringComparison.OrdinalIgnoreCase) >= 0 ||
                       f.IndexOf("iPad", StringComparison.OrdinalIgnoreCase) >= 0 ||
                       d.IndexOf("Apple", StringComparison.OrdinalIgnoreCase) >= 0 ||
                       d.IndexOf("iPhone", StringComparison.OrdinalIgnoreCase) >= 0;
            }
        }

        public string DisplayLabel
        {
            get
            {
                string name = !string.IsNullOrWhiteSpace(FriendlyName) ? FriendlyName : Description;
                if (string.IsNullOrWhiteSpace(name))
                {
                    name = "Portable Device";
                }
                if (!string.IsNullOrWhiteSpace(Manufacturer) &&
                    name.IndexOf(Manufacturer, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    return string.Format("{0} ({1})", name, Manufacturer);
                }
                return name;
            }
        }

        public override string ToString()
        {
            return DisplayLabel;
        }
    }

    public sealed class MediaItem
    {
        public string ObjectId { get; set; }
        public string FileName { get; set; }
        public string DeviceFolderPath { get; set; }
        public long SizeBytes { get; set; }
        public DateTime? DateTaken { get; set; }
        public string DateSource { get; set; }
        public MediaCategory Category { get; set; }

        // 0 means unknown date.
        public int Year
        {
            get { return DateTaken.HasValue ? DateTaken.Value.Year : 0; }
        }
    }

    public sealed class YearSummary
    {
        public int Year { get; set; }
        public int PhotoCount { get; set; }
        public long PhotoBytes { get; set; }
        public int VideoCount { get; set; }
        public long VideoBytes { get; set; }
        public int SidecarCount { get; set; }
        public long SidecarBytes { get; set; }

        public string YearLabel
        {
            get { return Year > 0 ? Year.ToString(CultureInfo.InvariantCulture) : "Unknown Date"; }
        }

        public int GetCount(bool photos, bool videos, bool sidecars)
        {
            int c = 0;
            if (photos) c += PhotoCount;
            if (videos) c += VideoCount;
            if (sidecars) c += SidecarCount;
            return c;
        }

        public long GetBytes(bool photos, bool videos, bool sidecars)
        {
            long b = 0;
            if (photos) b += PhotoBytes;
            if (videos) b += VideoBytes;
            if (sidecars) b += SidecarBytes;
            return b;
        }
    }

    public sealed class ScanProgress
    {
        public int FoldersScanned { get; set; }
        public int ObjectsExamined { get; set; }
        public int MediaFound { get; set; }
        public string CurrentFolder { get; set; }
    }

    public sealed class ScanResult
    {
        public DeviceInfo Device { get; set; }
        public List<MediaItem> Items { get; set; }
        public TimeSpan Elapsed { get; set; }
        public bool UsedBulkProperties { get; set; }
        public int TotalFoldersScanned { get; set; }
        public List<string> Warnings { get; set; }

        public ScanResult()
        {
            Items = new List<MediaItem>();
            Warnings = new List<string>();
        }
    }

    public sealed class CopyOptions
    {
        public string DestinationRoot { get; set; }
        public HashSet<int> SelectedYears { get; set; }
        public bool IncludePhotos { get; set; }
        public bool IncludeVideos { get; set; }
        public bool IncludeSidecars { get; set; }
        public FolderLayout Layout { get; set; }
        public bool SkipExisting { get; set; }
        public bool PreserveTimestamps { get; set; }

        public CopyOptions()
        {
            SelectedYears = new HashSet<int>();
            IncludePhotos = true;
            IncludeVideos = false;
            IncludeSidecars = false;
            Layout = FolderLayout.ByYear;
            SkipExisting = true;
            PreserveTimestamps = true;
        }
    }

    public sealed class CopyProgress
    {
        public int TotalFiles { get; set; }
        public int ProcessedFiles { get; set; }
        public int CopiedFiles { get; set; }
        public int SkippedFiles { get; set; }
        public int FailedFiles { get; set; }
        public long TotalBytes { get; set; }
        public long CompletedBytes { get; set; }
        public long TransferredBytes { get; set; }
        public double BytesPerSecond { get; set; }
        public TimeSpan Elapsed { get; set; }
        public TimeSpan? EstimatedRemaining { get; set; }
        public string CurrentFileName { get; set; }
    }

    public sealed class CopyResult
    {
        public int TotalMatched { get; set; }
        public int CopiedFiles { get; set; }
        public int SkippedFiles { get; set; }
        public int FailedFiles { get; set; }
        public long TransferredBytes { get; set; }
        public TimeSpan Elapsed { get; set; }
        public bool Cancelled { get; set; }
        public List<string> Errors { get; set; }

        public CopyResult()
        {
            Errors = new List<string>();
        }
    }

    public static class MediaClassifier
    {
        private static readonly HashSet<string> PhotoExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".heic", ".heif", ".jpg", ".jpeg", ".png", ".dng", ".raw",
            ".tif", ".tiff", ".gif", ".webp", ".bmp", ".avif", ".cr2",
            ".cr3", ".nef", ".arw", ".orf", ".rw2", ".pef", ".srw"
        };

        private static readonly HashSet<string> VideoExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".mov", ".mp4", ".m4v", ".3gp", ".3g2", ".avi", ".mkv", ".mts", ".m2ts"
        };

        private static readonly HashSet<string> SidecarExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".aae", ".xmp"
        };

        public static MediaCategory Classify(string fileName, Guid contentType)
        {
            string ext = string.Empty;
            if (!string.IsNullOrEmpty(fileName))
            {
                try
                {
                    ext = Path.GetExtension(fileName) ?? string.Empty;
                }
                catch
                {
                    ext = string.Empty;
                }
            }

            if (PhotoExtensions.Contains(ext)) return MediaCategory.Photo;
            if (VideoExtensions.Contains(ext)) return MediaCategory.Video;
            if (SidecarExtensions.Contains(ext)) return MediaCategory.Sidecar;

            if (contentType == WpdGuids.WPD_CONTENT_TYPE_IMAGE) return MediaCategory.Photo;
            if (contentType == WpdGuids.WPD_CONTENT_TYPE_VIDEO) return MediaCategory.Video;

            return MediaCategory.Other;
        }

        public static List<YearSummary> BuildYearSummaries(IEnumerable<MediaItem> items)
        {
            Dictionary<int, YearSummary> map = new Dictionary<int, YearSummary>();
            foreach (MediaItem item in items)
            {
                if (item.Category == MediaCategory.Other) continue;
                int year = item.Year;
                YearSummary summary;
                if (!map.TryGetValue(year, out summary))
                {
                    summary = new YearSummary();
                    summary.Year = year;
                    map[year] = summary;
                }
                if (item.Category == MediaCategory.Photo)
                {
                    summary.PhotoCount++;
                    summary.PhotoBytes += item.SizeBytes;
                }
                else if (item.Category == MediaCategory.Video)
                {
                    summary.VideoCount++;
                    summary.VideoBytes += item.SizeBytes;
                }
                else if (item.Category == MediaCategory.Sidecar)
                {
                    summary.SidecarCount++;
                    summary.SidecarBytes += item.SizeBytes;
                }
            }

            List<YearSummary> list = new List<YearSummary>(map.Values);
            // Sort newest years first, Unknown Date (0) last.
            list.Sort(delegate(YearSummary a, YearSummary b)
            {
                if (a.Year == 0 && b.Year == 0) return 0;
                if (a.Year == 0) return 1;
                if (b.Year == 0) return -1;
                return b.Year.CompareTo(a.Year);
            });
            return list;
        }

        public static List<MediaItem> FilterItems(IEnumerable<MediaItem> items, CopyOptions options)
        {
            List<MediaItem> filtered = new List<MediaItem>();
            bool filterByYear = options.SelectedYears != null && options.SelectedYears.Count > 0;
            foreach (MediaItem item in items)
            {
                if (item.Category == MediaCategory.Photo && !options.IncludePhotos) continue;
                if (item.Category == MediaCategory.Video && !options.IncludeVideos) continue;
                if (item.Category == MediaCategory.Sidecar && !options.IncludeSidecars) continue;
                if (item.Category == MediaCategory.Other) continue;

                if (filterByYear && !options.SelectedYears.Contains(item.Year))
                {
                    continue;
                }
                filtered.Add(item);
            }
            return filtered;
        }
    }

    public static class FormatHelpers
    {
        public static string FormatBytes(long bytes)
        {
            if (bytes < 0) bytes = 0;
            string[] units = new string[] { "B", "KB", "MB", "GB", "TB" };
            double value = bytes;
            int idx = 0;
            while (value >= 1024.0 && idx < units.Length - 1)
            {
                value /= 1024.0;
                idx++;
            }
            if (idx == 0) return string.Format("{0:N0} B", bytes);
            return string.Format(CultureInfo.InvariantCulture, "{0:0.##} {1}", value, units[idx]);
        }

        public static string FormatSpeed(double bytesPerSecond)
        {
            if (bytesPerSecond <= 0) return "0 MB/s";
            double mb = bytesPerSecond / (1024.0 * 1024.0);
            if (mb >= 1.0)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0:0.0} MB/s", mb);
            }
            double kb = bytesPerSecond / 1024.0;
            return string.Format(CultureInfo.InvariantCulture, "{0:0.0} KB/s", kb);
        }

        public static string FormatDuration(TimeSpan ts)
        {
            if (ts.TotalHours >= 1.0)
            {
                return string.Format("{0:00}:{1:00}:{2:00}", (int)ts.TotalHours, ts.Minutes, ts.Seconds);
            }
            return string.Format("{0:00}:{1:00}", ts.Minutes, ts.Seconds);
        }

        public static string SanitizeFileName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "unnamed";
            char[] invalid = Path.GetInvalidFileNameChars();
            char[] chars = name.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                if (Array.IndexOf(invalid, chars[i]) >= 0)
                {
                    chars[i] = '_';
                }
            }
            string cleaned = new string(chars).Trim().TrimEnd('.');
            return string.IsNullOrEmpty(cleaned) ? "unnamed" : cleaned;
        }
    }
}
