using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace iPhoner
{
    internal static class CliRunner
    {
        private const int ATTACH_PARENT_PROCESS = -1;

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AttachConsole(int dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AllocConsole();

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GetStdHandle(int nStdHandle);

        private const int STD_OUTPUT_HANDLE = -11;

        public static int Run(string[] args)
        {
            EnsureConsoleAttached();

            bool modeList = false;
            bool modeScan = false;
            bool modeCopy = false;
            bool modeHelp = false;
            bool modeSelfTest = false;

            string deviceFilter = null;
            string destFolder = null;
            string yearsArg = null;
            bool includePhotos = true;
            bool includeVideos = false;
            bool includeSidecars = false;
            bool skipExisting = true;
            bool preserveDates = true;
            FolderLayout layout = FolderLayout.ByYear;

            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                string lower = arg.ToLowerInvariant();

                if (lower == "-h" || lower == "--help" || lower == "/?")
                {
                    modeHelp = true;
                }
                else if (lower == "--list" || lower == "-l")
                {
                    modeList = true;
                }
                else if (lower == "--scan" || lower == "-s")
                {
                    modeScan = true;
                }
                else if (lower == "--copy" || lower == "-c")
                {
                    modeCopy = true;
                }
                else if (lower == "--self-test")
                {
                    modeSelfTest = true;
                }
                else if (lower == "--device" || lower == "-d")
                {
                    if (i + 1 >= args.Length) return Fail("Missing value for " + arg);
                    deviceFilter = args[++i];
                }
                else if (lower == "--dest" || lower == "--out" || lower == "-o")
                {
                    if (i + 1 >= args.Length) return Fail("Missing value for " + arg);
                    destFolder = args[++i];
                }
                else if (lower == "--years" || lower == "-y")
                {
                    if (i + 1 >= args.Length) return Fail("Missing value for " + arg);
                    yearsArg = args[++i];
                }
                else if (lower == "--include-videos")
                {
                    includeVideos = true;
                }
                else if (lower == "--include-sidecars")
                {
                    includeSidecars = true;
                }
                else if (lower == "--videos-only")
                {
                    includePhotos = false;
                    includeVideos = true;
                }
                else if (lower == "--all-media")
                {
                    includePhotos = true;
                    includeVideos = true;
                    includeSidecars = true;
                }
                else if (lower == "--overwrite")
                {
                    skipExisting = false;
                }
                else if (lower == "--no-timestamps")
                {
                    preserveDates = false;
                }
                else if (lower == "--layout")
                {
                    if (i + 1 >= args.Length) return Fail("Missing value for --layout");
                    string lv = args[++i].ToLowerInvariant();
                    if (lv == "year") layout = FolderLayout.ByYear;
                    else if (lv == "year-month" || lv == "month") layout = FolderLayout.ByYearMonth;
                    else if (lv == "flat") layout = FolderLayout.Flat;
                    else if (lv == "dcim" || lv == "preserve") layout = FolderLayout.PreserveDeviceFolders;
                    else return Fail("Invalid --layout value: " + lv + " (expected year, year-month, flat, or dcim)");
                }
                else
                {
                    return Fail("Unknown argument: " + arg + ". Use --help to see usage.");
                }
            }

            if (modeHelp)
            {
                PrintHelp();
                return 0;
            }

            if (modeSelfTest)
            {
                return SelfTests.RunAll();
            }

            if (!modeList && !modeScan && !modeCopy)
            {
                if (!string.IsNullOrEmpty(destFolder))
                {
                    modeCopy = true;
                }
                else
                {
                    PrintHelp();
                    return 1;
                }
            }

            if (modeList)
            {
                List<DeviceInfo> devices = WpdDeviceClient.EnumerateDevices();
                if (devices.Count == 0)
                {
                    Console.WriteLine("No portable devices detected. Connect your iPhone over USB, unlock it, and tap Trust.");
                    return 0;
                }
                Console.WriteLine("Connected portable devices:");
                for (int i = 0; i < devices.Count; i++)
                {
                    DeviceInfo d = devices[i];
                    Console.WriteLine(string.Format("  [{0}] {1}{2}",
                        i,
                        d.DisplayLabel,
                        d.IsAppleDevice ? " [Apple]" : string.Empty));
                }
                return 0;
            }

            DeviceInfo chosen = ResolveDevice(deviceFilter);
            if (chosen == null)
            {
                return 2;
            }

            HashSet<int> selectedYears = null;
            if (!string.IsNullOrWhiteSpace(yearsArg) &&
                !string.Equals(yearsArg.Trim(), "all", StringComparison.OrdinalIgnoreCase))
            {
                string parseErr;
                if (!TryParseYearsArg(yearsArg, out selectedYears, out parseErr))
                {
                    return Fail(parseErr);
                }
            }

            CancellationTokenSource cts = new CancellationTokenSource();
            Console.CancelKeyPress += delegate(object s, ConsoleCancelEventArgs e)
            {
                e.Cancel = true;
                cts.Cancel();
                Console.WriteLine();
                Console.WriteLine("Cancelling...");
            };

            using (WpdDeviceClient client = new WpdDeviceClient())
            {
                Console.WriteLine("Connecting to " + chosen.DisplayLabel + "...");
                client.Open(chosen);

                Console.WriteLine("Scanning media...");
                bool interactive = !Console.IsOutputRedirected;
                ScanResult scan = client.ScanAllMedia(cts.Token, delegate(ScanProgress p)
                {
                    if (interactive)
                    {
                        Console.Write(string.Format("\r  Folders: {0:N0} | Objects: {1:N0} | Media: {2:N0}   ",
                            p.FoldersScanned, p.ObjectsExamined, p.MediaFound));
                    }
                });
                if (interactive) Console.WriteLine();
                Console.WriteLine(string.Format("Scan finished in {0:0.0}s ({1} WPD): {2:N0} media item(s).",
                    scan.Elapsed.TotalSeconds,
                    scan.UsedBulkProperties ? "bulk" : "standard",
                    scan.Items.Count));

                PrintYearTable(scan.Items);

                if (modeScan && !modeCopy)
                {
                    return 0;
                }

                if (string.IsNullOrWhiteSpace(destFolder))
                {
                    return Fail("Missing --dest <folder> for --copy.");
                }

                CopyOptions opts = new CopyOptions();
                opts.DestinationRoot = Path.GetFullPath(destFolder);
                opts.IncludePhotos = includePhotos;
                opts.IncludeVideos = includeVideos;
                opts.IncludeSidecars = includeSidecars;
                opts.Layout = layout;
                opts.SkipExisting = skipExisting;
                opts.PreserveTimestamps = preserveDates;
                if (selectedYears != null)
                {
                    opts.SelectedYears = selectedYears;
                }

                List<MediaItem> matching = MediaClassifier.FilterItems(scan.Items, opts);
                if (matching.Count == 0)
                {
                    Console.WriteLine("No files matched the specified years and media filters.");
                    return 0;
                }

                Console.WriteLine(string.Format("Copying {0:N0} file(s) to {1}...",
                    matching.Count, opts.DestinationRoot));

                FastPhotoCopier copier = new FastPhotoCopier();
                CopyResult res = copier.CopyItems(
                    client,
                    matching,
                    opts,
                    cts.Token,
                    delegate(CopyProgress p)
                    {
                        if (!interactive) return;
                        double pct = p.TotalBytes > 0
                            ? (100.0 * p.CompletedBytes / p.TotalBytes)
                            : (p.TotalFiles > 0 ? 100.0 * p.ProcessedFiles / p.TotalFiles : 0.0);
                        string eta = p.EstimatedRemaining.HasValue
                            ? " ETA " + FormatHelpers.FormatDuration(p.EstimatedRemaining.Value)
                            : string.Empty;
                        Console.Write(string.Format("\r  [{0,5:0.0}%] {1:N0}/{2:N0} | {3}{4} | {5}        ",
                            pct, p.ProcessedFiles, p.TotalFiles,
                            FormatHelpers.FormatSpeed(p.BytesPerSecond),
                            eta, p.CurrentFileName));
                    },
                    delegate(string msg)
                    {
                        if (interactive) Console.WriteLine();
                        Console.WriteLine("  " + msg);
                    });

                if (interactive) Console.WriteLine();
                double avgSpeed = res.Elapsed.TotalSeconds > 0.05
                    ? res.TransferredBytes / res.Elapsed.TotalSeconds
                    : 0.0;
                Console.WriteLine(string.Format(
                    "{0}: {1:N0} copied ({2}), {3:N0} skipped, {4:N0} failed in {5} (avg {6}).",
                    res.Cancelled ? "Cancelled" : "Done",
                    res.CopiedFiles,
                    FormatHelpers.FormatBytes(res.TransferredBytes),
                    res.SkippedFiles,
                    res.FailedFiles,
                    FormatHelpers.FormatDuration(res.Elapsed),
                    FormatHelpers.FormatSpeed(avgSpeed)));

                return res.FailedFiles > 0 ? 3 : 0;
            }
        }

        public static bool TryParseYearsArg(string spec, out HashSet<int> years, out string error)
        {
            years = new HashSet<int>();
            error = null;
            string[] parts = spec.Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0)
            {
                error = "Empty --years value.";
                return false;
            }

            for (int i = 0; i < parts.Length; i++)
            {
                string token = parts[i].Trim();
                if (string.Equals(token, "unknown", StringComparison.OrdinalIgnoreCase))
                {
                    years.Add(0);
                    continue;
                }

                int dashIdx = token.IndexOf('-');
                if (dashIdx > 0)
                {
                    int startY;
                    int endY;
                    if (!int.TryParse(token.Substring(0, dashIdx).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out startY) ||
                        !int.TryParse(token.Substring(dashIdx + 1).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out endY) ||
                        startY < 1901 || endY > 2100 || startY > endY)
                    {
                        error = "Invalid year range: " + token;
                        return false;
                    }
                    for (int y = startY; y <= endY; y++) years.Add(y);
                }
                else
                {
                    int y;
                    if (!int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out y) || y < 1901 || y > 2100)
                    {
                        error = "Invalid year: " + token;
                        return false;
                    }
                    years.Add(y);
                }
            }
            return true;
        }

        private static DeviceInfo ResolveDevice(string filter)
        {
            List<DeviceInfo> devices = WpdDeviceClient.EnumerateDevices();
            if (devices.Count == 0)
            {
                Console.Error.WriteLine("No portable devices found. Plug in your iPhone over USB, unlock it, and tap Trust.");
                return null;
            }

            if (string.IsNullOrWhiteSpace(filter))
            {
                return devices[0];
            }

            int idx;
            if (int.TryParse(filter, out idx) && idx >= 0 && idx < devices.Count)
            {
                return devices[idx];
            }

            for (int i = 0; i < devices.Count; i++)
            {
                if (devices[i].DisplayLabel.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return devices[i];
                }
            }

            Console.Error.WriteLine("No connected device matched: " + filter);
            return null;
        }

        private static void PrintYearTable(List<MediaItem> items)
        {
            List<YearSummary> summaries = MediaClassifier.BuildYearSummaries(items);
            if (summaries.Count == 0)
            {
                Console.WriteLine("  (No photos or videos found)");
                return;
            }

            Console.WriteLine();
            Console.WriteLine(string.Format("  {0,-14} {1,9} {2,9} {3,9} {4,14}",
                "Year", "Photos", "Videos", "Sidecars", "Total Size"));
            Console.WriteLine("  " + new string('-', 59));
            for (int i = 0; i < summaries.Count; i++)
            {
                YearSummary y = summaries[i];
                long totalBytes = y.PhotoBytes + y.VideoBytes + y.SidecarBytes;
                Console.WriteLine(string.Format("  {0,-14} {1,9:N0} {2,9:N0} {3,9:N0} {4,14}",
                    y.YearLabel, y.PhotoCount, y.VideoCount, y.SidecarCount,
                    FormatHelpers.FormatBytes(totalBytes)));
            }
            Console.WriteLine();
        }

        private static void PrintHelp()
        {
            Console.WriteLine("iPhoner - Fast Windows USB iPhone Photo Copier");
            Console.WriteLine();
            Console.WriteLine("Usage:");
            Console.WriteLine("  iPhoner.exe                             Launch desktop GUI");
            Console.WriteLine("  iPhoner.exe --list                      List connected USB portable devices");
            Console.WriteLine("  iPhoner.exe --scan [--device <n|name>]  Scan iPhone and summarize photos by year");
            Console.WriteLine("  iPhoner.exe --copy --dest <folder> [options]");
            Console.WriteLine();
            Console.WriteLine("Options:");
            Console.WriteLine("  --device, -d <index|name>   Device index from --list or partial name (default: first iPhone)");
            Console.WriteLine("  --dest, -o <folder>         Destination directory on PC");
            Console.WriteLine("  --years, -y <spec>          Years to copy, e.g. 2024 or 2022,2024 or 2021-2024 or unknown (default: all)");
            Console.WriteLine("  --include-videos            Also copy videos (.MOV, .MP4, etc.)");
            Console.WriteLine("  --include-sidecars          Also copy edit sidecars (.AAE, .XMP)");
            Console.WriteLine("  --videos-only               Copy only videos (exclude photos)");
            Console.WriteLine("  --all-media                 Copy photos, videos, and sidecars");
            Console.WriteLine("  --layout <mode>             Folder layout: year (default), year-month, flat, dcim");
            Console.WriteLine("  --overwrite                 Overwrite existing destination files instead of skipping");
            Console.WriteLine("  --no-timestamps             Do not set creation/modified timestamps on copied files");
            Console.WriteLine("  --self-test                 Run built-in verification tests");
            Console.WriteLine("  --help, -h                  Show this help");
        }

        private static int Fail(string message)
        {
            Console.Error.WriteLine("Error: " + message);
            return 1;
        }

        private static void EnsureConsoleAttached()
        {
            // If stdout is already redirected (e.g., piping or PowerShell capture), do not disturb handles.
            if (Console.IsOutputRedirected)
            {
                return;
            }
            if (GetStdHandle(STD_OUTPUT_HANDLE) != IntPtr.Zero)
            {
                // Attach to parent cmd/PowerShell console for WinExe binaries.
                if (!AttachConsole(ATTACH_PARENT_PROCESS))
                {
                    AllocConsole();
                }
            }
            else
            {
                if (!AttachConsole(ATTACH_PARENT_PROCESS))
                {
                    AllocConsole();
                }
            }
        }
    }
}
