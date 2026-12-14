using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace iPhoner
{
    internal sealed class FastPhotoCopier
    {
        // Keep up to ~64 MB of read-ahead chunks buffered in RAM so USB reads never stall on disk flushes.
        private const int MaxQueuedChunks = 64;
        private const int DefaultBufferSize = 524288; // 512 KB
        private const int MaxRetriesPerFile = 2;

        public CopyResult CopyItems(
            IMediaStreamSource source,
            IList<MediaItem> items,
            CopyOptions options,
            CancellationToken cancelToken,
            Action<CopyProgress> onProgress,
            Action<string> onLog)
        {
            if (source == null) throw new ArgumentNullException("source");
            if (items == null) throw new ArgumentNullException("items");
            if (options == null) throw new ArgumentNullException("options");
            if (string.IsNullOrWhiteSpace(options.DestinationRoot))
            {
                throw new ArgumentException("Destination folder is required.");
            }

            Stopwatch sw = Stopwatch.StartNew();
            CopyResult result = new CopyResult();
            result.TotalMatched = items.Count;

            if (items.Count == 0)
            {
                sw.Stop();
                result.Elapsed = sw.Elapsed;
                return result;
            }

            Directory.CreateDirectory(options.DestinationRoot);

            // Step 1: Pre-compute deterministic destination paths and resolve any within-batch name collisions.
            List<CopyPlanItem> plan = BuildCopyPlan(items, options);

            // Step 2: Pre-create target directories and check existing files once for fast skip/resume.
            HashSet<string> createdDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<CopyPlanItem> toTransfer = new List<CopyPlanItem>(plan.Count);

            long totalBytes = 0;
            long completedBytes = 0;
            int skippedFiles = 0;

            for (int i = 0; i < plan.Count; i++)
            {
                CopyPlanItem entry = plan[i];
                totalBytes += entry.Item.SizeBytes;

                string dir = Path.GetDirectoryName(entry.DestinationPath);
                if (!string.IsNullOrEmpty(dir) && createdDirs.Add(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                if (options.SkipExisting && File.Exists(entry.DestinationPath))
                {
                    try
                    {
                        FileInfo fi = new FileInfo(entry.DestinationPath);
                        if (entry.Item.SizeBytes > 0 && fi.Length == entry.Item.SizeBytes)
                        {
                            skippedFiles++;
                            completedBytes += entry.Item.SizeBytes;
                            continue;
                        }
                        if (entry.Item.SizeBytes == 0 && fi.Length > 0)
                        {
                            skippedFiles++;
                            continue;
                        }
                    }
                    catch
                    {
                        // If we cannot inspect existing file, proceed to copy.
                    }
                }

                toTransfer.Add(entry);
            }

            result.SkippedFiles = skippedFiles;

            if (skippedFiles > 0 && onLog != null)
            {
                onLog(string.Format("Skipped {0:N0} already-copied file(s).", skippedFiles));
            }

            if (toTransfer.Count == 0)
            {
                sw.Stop();
                result.Elapsed = sw.Elapsed;
                ReportProgress(onProgress, plan.Count, plan.Count, 0, skippedFiles, 0,
                    totalBytes, totalBytes, 0, sw.Elapsed, "Done (all files already present)");
                return result;
            }

            // Step 3: Pipelined producer (USB reader) -> consumer (disk writer) with pooled byte buffers.
            BlockingCollection<WriteCommand> queue = new BlockingCollection<WriteCommand>(MaxQueuedChunks);
            BufferPool bufferPool = new BufferPool();

            int copiedFiles = 0;
            int failedFiles = 0;
            long transferredBytes = 0;
            string currentFile = string.Empty;
            object statsLock = new object();
            long lastProgressMs = 0;

            // Background disk writer consumer task.
            Task writerTask = Task.Factory.StartNew(delegate
            {
                FileStream activeStream = null;
                string activeTempPath = null;
                CopyPlanItem activeEntry = null;

                try
                {
                    foreach (WriteCommand cmd in queue.GetConsumingEnumerable())
                    {
                        try
                        {
                            if (cmd.Kind == WriteCommandKind.StartFile)
                            {
                                CloseAndDeleteTemp(ref activeStream, ref activeTempPath);
                                activeEntry = cmd.Entry;
                                activeTempPath = activeEntry.DestinationPath + ".iphoner.tmp";
                                activeStream = new FileStream(
                                    activeTempPath,
                                    FileMode.Create,
                                    FileAccess.Write,
                                    FileShare.None,
                                    131072,
                                    FileOptions.SequentialScan);
                            }
                            else if (cmd.Kind == WriteCommandKind.Chunk)
                            {
                                if (activeStream != null && cmd.Length > 0)
                                {
                                    activeStream.Write(cmd.Buffer, 0, cmd.Length);
                                }
                            }
                            else if (cmd.Kind == WriteCommandKind.FinishFile)
                            {
                                if (activeStream != null && activeEntry != null)
                                {
                                    activeStream.Dispose();
                                    activeStream = null;

                                    if (File.Exists(activeEntry.DestinationPath))
                                    {
                                        File.Delete(activeEntry.DestinationPath);
                                    }
                                    File.Move(activeTempPath, activeEntry.DestinationPath);
                                    activeTempPath = null;

                                    if (options.PreserveTimestamps && activeEntry.Item.DateTaken.HasValue)
                                    {
                                        try
                                        {
                                            DateTime dt = activeEntry.Item.DateTaken.Value;
                                            File.SetCreationTime(activeEntry.DestinationPath, dt);
                                            File.SetLastWriteTime(activeEntry.DestinationPath, dt);
                                        }
                                        catch
                                        {
                                            // Timestamp failure should never fail the copy.
                                        }
                                    }

                                    lock (statsLock)
                                    {
                                        copiedFiles++;
                                    }
                                }
                                activeEntry = null;
                            }
                            else if (cmd.Kind == WriteCommandKind.AbortFile)
                            {
                                CloseAndDeleteTemp(ref activeStream, ref activeTempPath);
                                activeEntry = null;
                            }
                        }
                        catch (Exception ex)
                        {
                            string failedName = activeEntry != null ? activeEntry.Item.FileName : "unknown";
                            CloseAndDeleteTemp(ref activeStream, ref activeTempPath);
                            activeEntry = null;
                            lock (statsLock)
                            {
                                failedFiles++;
                                result.Errors.Add(string.Format("Disk write failed for {0}: {1}", failedName, ex.Message));
                            }
                            if (onLog != null)
                            {
                                onLog(string.Format("ERROR writing {0}: {1}", failedName, ex.Message));
                            }
                        }
                        finally
                        {
                            if (cmd.Buffer != null)
                            {
                                bufferPool.Return(cmd.Buffer);
                            }
                        }
                    }
                }
                finally
                {
                    CloseAndDeleteTemp(ref activeStream, ref activeTempPath);
                }
            }, TaskCreationOptions.LongRunning);

            // Producer loop on caller's worker thread: reads continuously from iPhone over USB.
            try
            {
                for (int i = 0; i < toTransfer.Count; i++)
                {
                    if (cancelToken.IsCancellationRequested)
                    {
                        result.Cancelled = true;
                        break;
                    }

                    CopyPlanItem entry = toTransfer[i];
                    lock (statsLock)
                    {
                        currentFile = entry.Item.FileName;
                    }

                    bool succeeded = false;
                    Exception lastEx = null;

                    for (int attempt = 1; attempt <= MaxRetriesPerFile; attempt++)
                    {
                        if (cancelToken.IsCancellationRequested)
                        {
                            result.Cancelled = true;
                            break;
                        }

                        long fileBytesRead = 0;
                        bool started = false;

                        try
                        {
                            int optBufSize;
                            using (Stream deviceStream = source.OpenObjectStream(entry.Item.ObjectId, out optBufSize))
                            {
                                int chunkSize = optBufSize > 0 ? optBufSize : DefaultBufferSize;
                                queue.Add(WriteCommand.Start(entry), cancelToken);
                                started = true;

                                while (true)
                                {
                                    cancelToken.ThrowIfCancellationRequested();

                                    byte[] buf = bufferPool.Rent(chunkSize);
                                    int read = deviceStream.Read(buf, 0, chunkSize);
                                    if (read <= 0)
                                    {
                                        bufferPool.Return(buf);
                                        break;
                                    }

                                    queue.Add(WriteCommand.Chunk(buf, read), cancelToken);
                                    fileBytesRead += read;

                                    long nowMs = sw.ElapsedMilliseconds;
                                    lock (statsLock)
                                    {
                                        transferredBytes += read;
                                        completedBytes += read;
                                        if (nowMs - lastProgressMs >= 100)
                                        {
                                            lastProgressMs = nowMs;
                                            ReportProgress(
                                                onProgress,
                                                plan.Count,
                                                skippedFiles + copiedFiles + failedFiles,
                                                copiedFiles,
                                                skippedFiles,
                                                failedFiles,
                                                totalBytes,
                                                completedBytes,
                                                transferredBytes,
                                                sw.Elapsed,
                                                currentFile);
                                        }
                                    }
                                }

                                queue.Add(WriteCommand.Finish(), cancelToken);
                                succeeded = true;
                                break;
                            }
                        }
                        catch (OperationCanceledException)
                        {
                            if (started)
                            {
                                try { queue.Add(WriteCommand.Abort()); } catch { }
                            }
                            result.Cancelled = true;
                            break;
                        }
                        catch (Exception ex)
                        {
                            lastEx = ex;
                            if (started)
                            {
                                try { queue.Add(WriteCommand.Abort()); } catch { }
                            }
                            if (fileBytesRead > 0)
                            {
                                lock (statsLock)
                                {
                                    completedBytes -= fileBytesRead;
                                    transferredBytes -= fileBytesRead;
                                }
                            }
                            if (attempt < MaxRetriesPerFile && !cancelToken.IsCancellationRequested)
                            {
                                Thread.Sleep(250);
                            }
                        }
                    }

                    if (result.Cancelled)
                    {
                        break;
                    }

                    if (!succeeded)
                    {
                        string msg = string.Format("Failed to copy {0}: {1}",
                            entry.Item.FileName,
                            lastEx != null ? lastEx.Message : "Unknown error");
                        lock (statsLock)
                        {
                            failedFiles++;
                            result.Errors.Add(msg);
                        }
                        if (onLog != null)
                        {
                            onLog("ERROR: " + msg);
                        }
                    }

                    // Emit progress update between files too.
                    long ms = sw.ElapsedMilliseconds;
                    if (ms - lastProgressMs >= 80 || i == toTransfer.Count - 1)
                    {
                        lastProgressMs = ms;
                        lock (statsLock)
                        {
                            ReportProgress(
                                onProgress,
                                plan.Count,
                                skippedFiles + copiedFiles + failedFiles,
                                copiedFiles,
                                skippedFiles,
                                failedFiles,
                                totalBytes,
                                completedBytes,
                                transferredBytes,
                                sw.Elapsed,
                                currentFile);
                        }
                    }
                }
            }
            finally
            {
                queue.CompleteAdding();
                writerTask.Wait();
                queue.Dispose();
            }

            sw.Stop();
            result.CopiedFiles = copiedFiles;
            result.SkippedFiles = skippedFiles;
            result.FailedFiles = failedFiles;
            result.TransferredBytes = transferredBytes;
            result.Elapsed = sw.Elapsed;

            ReportProgress(
                onProgress,
                plan.Count,
                skippedFiles + copiedFiles + failedFiles,
                copiedFiles,
                skippedFiles,
                failedFiles,
                totalBytes,
                completedBytes,
                transferredBytes,
                sw.Elapsed,
                result.Cancelled ? "Cancelled" : "Complete");

            return result;
        }

        public static List<CopyPlanItem> BuildCopyPlan(IList<MediaItem> items, CopyOptions options)
        {
            List<CopyPlanItem> plan = new List<CopyPlanItem>(items.Count);
            HashSet<string> usedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < items.Count; i++)
            {
                MediaItem item = items[i];
                string folder = ResolveTargetDirectory(item, options);
                string safeName = FormatHelpers.SanitizeFileName(item.FileName);
                string candidate = Path.Combine(folder, safeName);

                // Disambiguate collisions within the same copy batch (e.g. IMG_0001.JPG in two DCIM folders).
                if (!usedPaths.Add(candidate))
                {
                    string stem = Path.GetFileNameWithoutExtension(safeName);
                    string ext = Path.GetExtension(safeName);
                    string folderTag = string.Empty;
                    if (!string.IsNullOrEmpty(item.DeviceFolderPath))
                    {
                        folderTag = FormatHelpers.SanitizeFileName(Path.GetFileName(item.DeviceFolderPath));
                    }

                    if (!string.IsNullOrEmpty(folderTag))
                    {
                        string tagged = Path.Combine(folder, stem + "_" + folderTag + ext);
                        if (usedPaths.Add(tagged))
                        {
                            candidate = tagged;
                        }
                        else
                        {
                            candidate = FindUniqueNumberedPath(folder, stem + "_" + folderTag, ext, usedPaths);
                        }
                    }
                    else
                    {
                        candidate = FindUniqueNumberedPath(folder, stem, ext, usedPaths);
                    }
                }

                plan.Add(new CopyPlanItem(item, candidate));
            }

            return plan;
        }

        private static string FindUniqueNumberedPath(string folder, string stem, string ext, HashSet<string> usedPaths)
        {
            int suffix = 2;
            while (true)
            {
                string path = Path.Combine(folder, string.Format("{0}_{1}{2}", stem, suffix, ext));
                if (usedPaths.Add(path))
                {
                    return path;
                }
                suffix++;
            }
        }

        private static string ResolveTargetDirectory(MediaItem item, CopyOptions options)
        {
            string root = options.DestinationRoot;
            if (options.Layout == FolderLayout.Flat)
            {
                return root;
            }
            if (options.Layout == FolderLayout.ByYear)
            {
                string yearDir = item.Year > 0
                    ? item.Year.ToString(CultureInfo.InvariantCulture)
                    : "Unknown Date";
                return Path.Combine(root, yearDir);
            }
            if (options.Layout == FolderLayout.ByYearMonth)
            {
                if (item.DateTaken.HasValue)
                {
                    string y = item.DateTaken.Value.Year.ToString("0000", CultureInfo.InvariantCulture);
                    string ym = item.DateTaken.Value.ToString("yyyy-MM", CultureInfo.InvariantCulture);
                    return Path.Combine(Path.Combine(root, y), ym);
                }
                return Path.Combine(root, "Unknown Date");
            }
            // PreserveDeviceFolders
            if (!string.IsNullOrEmpty(item.DeviceFolderPath))
            {
                string[] parts = item.DeviceFolderPath.Split(new char[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
                string dir = root;
                for (int i = 0; i < parts.Length; i++)
                {
                    dir = Path.Combine(dir, FormatHelpers.SanitizeFileName(parts[i]));
                }
                return dir;
            }
            return root;
        }

        private static void CloseAndDeleteTemp(ref FileStream stream, ref string tempPath)
        {
            if (stream != null)
            {
                try { stream.Dispose(); } catch { }
                stream = null;
            }
            if (!string.IsNullOrEmpty(tempPath))
            {
                try
                {
                    if (File.Exists(tempPath)) File.Delete(tempPath);
                }
                catch { }
                tempPath = null;
            }
        }

        private static void ReportProgress(
            Action<CopyProgress> onProgress,
            int totalFiles,
            int processedFiles,
            int copiedFiles,
            int skippedFiles,
            int failedFiles,
            long totalBytes,
            long completedBytes,
            long transferredBytes,
            TimeSpan elapsed,
            string currentFile)
        {
            if (onProgress == null) return;

            double secs = elapsed.TotalSeconds;
            double bps = secs > 0.05 ? transferredBytes / secs : 0.0;
            long remainingBytes = Math.Max(0, totalBytes - completedBytes);
            TimeSpan? eta = null;
            if (bps > 1024.0 && remainingBytes > 0)
            {
                double remSecs = remainingBytes / bps;
                if (remSecs < 86400 * 7)
                {
                    eta = TimeSpan.FromSeconds(remSecs);
                }
            }

            CopyProgress prog = new CopyProgress();
            prog.TotalFiles = totalFiles;
            prog.ProcessedFiles = processedFiles;
            prog.CopiedFiles = copiedFiles;
            prog.SkippedFiles = skippedFiles;
            prog.FailedFiles = failedFiles;
            prog.TotalBytes = totalBytes;
            prog.CompletedBytes = completedBytes;
            prog.TransferredBytes = transferredBytes;
            prog.BytesPerSecond = bps;
            prog.Elapsed = elapsed;
            prog.EstimatedRemaining = eta;
            prog.CurrentFileName = currentFile;
            onProgress(prog);
        }

        public sealed class CopyPlanItem
        {
            public readonly MediaItem Item;
            public readonly string DestinationPath;

            public CopyPlanItem(MediaItem item, string destinationPath)
            {
                Item = item;
                DestinationPath = destinationPath;
            }
        }

        private enum WriteCommandKind
        {
            StartFile,
            Chunk,
            FinishFile,
            AbortFile
        }

        private struct WriteCommand
        {
            public WriteCommandKind Kind;
            public CopyPlanItem Entry;
            public byte[] Buffer;
            public int Length;

            public static WriteCommand Start(CopyPlanItem entry)
            {
                WriteCommand c = new WriteCommand();
                c.Kind = WriteCommandKind.StartFile;
                c.Entry = entry;
                return c;
            }

            public static WriteCommand Chunk(byte[] buffer, int length)
            {
                WriteCommand c = new WriteCommand();
                c.Kind = WriteCommandKind.Chunk;
                c.Buffer = buffer;
                c.Length = length;
                return c;
            }

            public static WriteCommand Finish()
            {
                WriteCommand c = new WriteCommand();
                c.Kind = WriteCommandKind.FinishFile;
                return c;
            }

            public static WriteCommand Abort()
            {
                WriteCommand c = new WriteCommand();
                c.Kind = WriteCommandKind.AbortFile;
                return c;
            }
        }

        // Simple lock-free pool keyed by buffer size to eliminate large object heap churn.
        private sealed class BufferPool
        {
            private readonly ConcurrentBag<byte[]> _pool = new ConcurrentBag<byte[]>();
            private int _pooledSize;

            public byte[] Rent(int size)
            {
                byte[] buf;
                if (_pool.TryTake(out buf))
                {
                    if (buf.Length == size)
                    {
                        return buf;
                    }
                }
                return new byte[size];
            }

            public void Return(byte[] buf)
            {
                if (buf == null) return;
                if (_pooledSize == 0) _pooledSize = buf.Length;
                if (buf.Length == _pooledSize && _pool.Count < MaxQueuedChunks + 4)
                {
                    _pool.Add(buf);
                }
            }
        }
    }
}
