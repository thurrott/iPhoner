using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Threading;

namespace iPhoner
{
    internal interface IMediaStreamSource
    {
        Stream OpenObjectStream(string objectId, out int optimalBufferSize);
    }

    internal sealed class WpdDeviceClient : IMediaStreamSource, IDisposable
    {
        private const int EnumBatchSize = 256;
        private const int BulkPropertyBatchSize = 512;

        private IPortableDevice _device;
        private IPortableDeviceContent _content;
        private IPortableDeviceProperties _properties;
        private IPortableDeviceResources _resources;
        private bool _isOpen;
        private bool _disposed;

        public DeviceInfo ConnectedDevice { get; private set; }

        public static List<DeviceInfo> EnumerateDevices()
        {
            List<DeviceInfo> results = new List<DeviceInfo>();
            IPortableDeviceManager manager = null;
            try
            {
                manager = WpdFactory.CreateDeviceManager();
                manager.RefreshDeviceList();

                uint count = 0;
                int hr = manager.GetDevices(null, ref count);
                if (hr < 0 || count == 0)
                {
                    return results;
                }

                IntPtr[] ptrs = new IntPtr[count];
                hr = manager.GetDevices(ptrs, ref count);
                if (hr < 0)
                {
                    return results;
                }

                for (uint i = 0; i < count; i++)
                {
                    if (ptrs[i] == IntPtr.Zero) continue;
                    string id;
                    try
                    {
                        id = Marshal.PtrToStringUni(ptrs[i]);
                    }
                    finally
                    {
                        Marshal.FreeCoTaskMem(ptrs[i]);
                    }

                    if (string.IsNullOrEmpty(id)) continue;

                    DeviceInfo info = new DeviceInfo();
                    info.DeviceId = id;
                    info.FriendlyName = ReadDeviceString(manager, id, 0);
                    info.Description = ReadDeviceString(manager, id, 1);
                    info.Manufacturer = ReadDeviceString(manager, id, 2);
                    results.Add(info);
                }

                // Sort Apple / iPhone devices first, then alphabetically.
                results.Sort(delegate(DeviceInfo a, DeviceInfo b)
                {
                    int appleCmp = b.IsAppleDevice.CompareTo(a.IsAppleDevice);
                    if (appleCmp != 0) return appleCmp;
                    return string.Compare(a.DisplayLabel, b.DisplayLabel, StringComparison.OrdinalIgnoreCase);
                });
            }
            finally
            {
                ReleaseComObject(manager);
            }
            return results;
        }

        private static string ReadDeviceString(IPortableDeviceManager manager, string deviceId, int kind)
        {
            uint len = 0;
            int hr;
            if (kind == 0) hr = manager.GetDeviceFriendlyName(deviceId, null, ref len);
            else if (kind == 1) hr = manager.GetDeviceDescription(deviceId, null, ref len);
            else hr = manager.GetDeviceManufacturer(deviceId, null, ref len);

            if (hr < 0 || len == 0) return string.Empty;

            char[] buffer = new char[len];
            if (kind == 0) hr = manager.GetDeviceFriendlyName(deviceId, buffer, ref len);
            else if (kind == 1) hr = manager.GetDeviceDescription(deviceId, buffer, ref len);
            else hr = manager.GetDeviceManufacturer(deviceId, buffer, ref len);

            if (hr < 0 || len == 0) return string.Empty;
            int validLen = Math.Min((int)len, buffer.Length);
            return new string(buffer, 0, validLen).TrimEnd('\0');
        }

        public void Open(DeviceInfo deviceInfo)
        {
            if (deviceInfo == null) throw new ArgumentNullException("deviceInfo");
            Close();

            IPortableDeviceValues clientInfo = null;
            try
            {
                clientInfo = WpdFactory.CreateValues();
                PropertyKey kName = WpdGuids.WPD_CLIENT_NAME;
                PropertyKey kMaj = WpdGuids.WPD_CLIENT_MAJOR_VERSION;
                PropertyKey kMin = WpdGuids.WPD_CLIENT_MINOR_VERSION;
                PropertyKey kRev = WpdGuids.WPD_CLIENT_REVISION;
                PropertyKey kAccess = WpdGuids.WPD_CLIENT_DESIRED_ACCESS;

                clientInfo.SetStringValue(ref kName, "iPhoner");
                clientInfo.SetUnsignedIntegerValue(ref kMaj, 1);
                clientInfo.SetUnsignedIntegerValue(ref kMin, 0);
                clientInfo.SetUnsignedIntegerValue(ref kRev, 0);
                clientInfo.SetUnsignedIntegerValue(ref kAccess, WpdGuids.GENERIC_READ);

                _device = WpdFactory.CreatePortableDevice();
                int hr = _device.Open(deviceInfo.DeviceId, clientInfo);
                if (hr < 0)
                {
                    Marshal.ThrowExceptionForHR(hr);
                }

                hr = _device.Content(out _content);
                if (hr < 0) Marshal.ThrowExceptionForHR(hr);

                hr = _content.Properties(out _properties);
                if (hr < 0) Marshal.ThrowExceptionForHR(hr);

                hr = _content.Transfer(out _resources);
                if (hr < 0) Marshal.ThrowExceptionForHR(hr);

                ConnectedDevice = deviceInfo;
                _isOpen = true;
            }
            catch
            {
                Close();
                throw;
            }
            finally
            {
                ReleaseComObject(clientInfo);
            }
        }

        public ScanResult ScanAllMedia(CancellationToken cancelToken, Action<ScanProgress> onProgress)
        {
            if (!_isOpen) throw new InvalidOperationException("Device is not open.");

            Stopwatch sw = Stopwatch.StartNew();
            ScanResult result = new ScanResult();
            result.Device = ConnectedDevice;

            IPortableDeviceKeyCollection keys = BuildMetadataKeyCollection();
            IPortableDevicePropertiesBulk bulkProps = _properties as IPortableDevicePropertiesBulk;
            bool allowBulk = bulkProps != null;
            result.UsedBulkProperties = allowBulk;

            int foldersScanned = 0;
            int objectsExamined = 0;
            int mediaFound = 0;
            long lastProgressTick = 0;

            Queue<FolderNode> folderQueue = new Queue<FolderNode>();
            folderQueue.Enqueue(new FolderNode(WpdGuids.WPD_DEVICE_OBJECT_ID, string.Empty));

            try
            {
                while (folderQueue.Count > 0)
                {
                    cancelToken.ThrowIfCancellationRequested();

                    FolderNode currentFolder = folderQueue.Dequeue();
                    foldersScanned++;

                    List<string> childIds = EnumerateChildObjectIds(currentFolder.ObjectId, cancelToken);
                    if (childIds.Count == 0)
                    {
                        continue;
                    }

                    // Process children in batches using bulk property retrieval (much faster over USB/WPD).
                    for (int offset = 0; offset < childIds.Count; offset += BulkPropertyBatchSize)
                    {
                        cancelToken.ThrowIfCancellationRequested();

                        int batchLen = Math.Min(BulkPropertyBatchSize, childIds.Count - offset);
                        List<string> batch = childIds.GetRange(offset, batchLen);

                        List<RawObjectMeta> metas;
                        if (allowBulk)
                        {
                            if (!TryFetchBulkProperties(bulkProps, batch, keys, cancelToken, out metas))
                            {
                                // Graceful fallback if device/driver rejects bulk API.
                                allowBulk = false;
                                result.UsedBulkProperties = false;
                                metas = FetchPropertiesIndividually(batch, keys, cancelToken);
                            }
                        }
                        else
                        {
                            metas = FetchPropertiesIndividually(batch, keys, cancelToken);
                        }

                        for (int i = 0; i < metas.Count; i++)
                        {
                            RawObjectMeta meta = metas[i];
                            objectsExamined++;

                            if (meta.IsContainer)
                            {
                                string subName = FormatHelpers.SanitizeFileName(
                                    !string.IsNullOrEmpty(meta.Name) ? meta.Name : meta.OriginalFileName);
                                string subPath = string.IsNullOrEmpty(currentFolder.RelativePath)
                                    ? subName
                                    : currentFolder.RelativePath + "\\" + subName;
                                folderQueue.Enqueue(new FolderNode(meta.ObjectId, subPath));
                            }
                            else
                            {
                                string fileName = !string.IsNullOrWhiteSpace(meta.OriginalFileName)
                                    ? meta.OriginalFileName
                                    : meta.Name;

                                if (string.IsNullOrWhiteSpace(fileName))
                                {
                                    continue;
                                }

                                MediaCategory cat = MediaClassifier.Classify(fileName, meta.ContentType);
                                if (cat == MediaCategory.Other)
                                {
                                    continue;
                                }

                                DateTime? dateTaken = meta.DateTaken;
                                string dateSource = meta.DateSource;

                                // Fallback: parse modern iOS YYYYMM__ folder name if PTP date is absent.
                                if (!dateTaken.HasValue && !string.IsNullOrEmpty(currentFolder.RelativePath))
                                {
                                    string leafFolder = Path.GetFileName(currentFolder.RelativePath);
                                    DateTime folderDate;
                                    if (DateParser.TryParseIosFolderDate(leafFolder, out folderDate))
                                    {
                                        dateTaken = folderDate;
                                        dateSource = "Folder (" + leafFolder + ")";
                                    }
                                }

                                MediaItem item = new MediaItem();
                                item.ObjectId = meta.ObjectId;
                                item.FileName = fileName;
                                item.DeviceFolderPath = currentFolder.RelativePath;
                                item.SizeBytes = meta.SizeBytes;
                                item.DateTaken = dateTaken;
                                item.DateSource = dateSource;
                                item.Category = cat;

                                result.Items.Add(item);
                                mediaFound++;
                            }
                        }

                        long nowTick = sw.ElapsedMilliseconds;
                        if (onProgress != null && (nowTick - lastProgressTick >= 100 || offset + batchLen >= childIds.Count))
                        {
                            lastProgressTick = nowTick;
                            ScanProgress prog = new ScanProgress();
                            prog.FoldersScanned = foldersScanned;
                            prog.ObjectsExamined = objectsExamined;
                            prog.MediaFound = mediaFound;
                            prog.CurrentFolder = string.IsNullOrEmpty(currentFolder.RelativePath)
                                ? "Device Root"
                                : currentFolder.RelativePath;
                            onProgress(prog);
                        }
                    }
                }
            }
            finally
            {
                ReleaseComObject(keys);
            }

            if (result.Items.Count == 0)
            {
                result.Warnings.Add(
                    "No photos found on this device. Make sure the iPhone is unlocked, you tapped 'Trust' on the iPhone screen, and it has photos stored locally (not iCloud-only placeholders).");
            }

            sw.Stop();
            result.Elapsed = sw.Elapsed;
            result.TotalFoldersScanned = foldersScanned;
            return result;
        }

        private List<string> EnumerateChildObjectIds(string parentObjectId, CancellationToken cancelToken)
        {
            List<string> ids = new List<string>();
            IEnumPortableDeviceObjectIDs enumerator = null;
            try
            {
                int hr = _content.EnumObjects(0, parentObjectId, null, out enumerator);
                if (hr < 0 || enumerator == null)
                {
                    return ids;
                }

                IntPtr[] ptrs = new IntPtr[EnumBatchSize];
                while (true)
                {
                    cancelToken.ThrowIfCancellationRequested();

                    uint fetched = 0;
                    hr = enumerator.Next((uint)EnumBatchSize, ptrs, ref fetched);
                    if (hr < 0)
                    {
                        break;
                    }

                    for (uint i = 0; i < fetched; i++)
                    {
                        if (ptrs[i] != IntPtr.Zero)
                        {
                            try
                            {
                                string objId = Marshal.PtrToStringUni(ptrs[i]);
                                if (!string.IsNullOrEmpty(objId))
                                {
                                    ids.Add(objId);
                                }
                            }
                            finally
                            {
                                Marshal.FreeCoTaskMem(ptrs[i]);
                                ptrs[i] = IntPtr.Zero;
                            }
                        }
                    }

                    if (fetched == 0 || hr == 1) // S_FALSE
                    {
                        break;
                    }
                }
            }
            finally
            {
                ReleaseComObject(enumerator);
            }
            return ids;
        }

        private static IPortableDeviceKeyCollection BuildMetadataKeyCollection()
        {
            IPortableDeviceKeyCollection keys = WpdFactory.CreateKeyCollection();
            AddKey(keys, WpdGuids.WPD_OBJECT_ID);
            AddKey(keys, WpdGuids.WPD_OBJECT_NAME);
            AddKey(keys, WpdGuids.WPD_OBJECT_ORIGINAL_FILE_NAME);
            AddKey(keys, WpdGuids.WPD_OBJECT_CONTENT_TYPE);
            AddKey(keys, WpdGuids.WPD_OBJECT_SIZE);
            AddKey(keys, WpdGuids.WPD_OBJECT_DATE_AUTHORED);
            AddKey(keys, WpdGuids.WPD_OBJECT_DATE_CREATED);
            AddKey(keys, WpdGuids.WPD_OBJECT_DATE_MODIFIED);
            return keys;
        }

        private static void AddKey(IPortableDeviceKeyCollection keys, PropertyKey key)
        {
            PropertyKey copy = key;
            keys.Add(ref copy);
        }

        private bool TryFetchBulkProperties(
            IPortableDevicePropertiesBulk bulkProps,
            List<string> objectIds,
            IPortableDeviceKeyCollection keys,
            CancellationToken cancelToken,
            out List<RawObjectMeta> metas)
        {
            metas = new List<RawObjectMeta>(objectIds.Count);
            IPortableDevicePropVariantCollection idCollection = null;
            BulkCallback callback = new BulkCallback(metas);
            Guid context = Guid.Empty;

            try
            {
                idCollection = WpdFactory.CreatePropVariantCollection();
                for (int i = 0; i < objectIds.Count; i++)
                {
                    PropVariant pv = PropVariant.FromString(objectIds[i]);
                    try
                    {
                        int addHr = idCollection.Add(ref pv);
                        if (addHr < 0) return false;
                    }
                    finally
                    {
                        pv.Clear();
                    }
                }

                int hr = bulkProps.QueueGetValuesByObjectList(idCollection, keys, callback, out context);
                if (hr < 0) return false;

                hr = bulkProps.Start(ref context);
                if (hr < 0) return false;

                // Wait for bulk callback completion while honoring cancellation.
                while (!callback.DoneEvent.Wait(50))
                {
                    if (cancelToken.IsCancellationRequested)
                    {
                        bulkProps.Cancel(ref context);
                        callback.DoneEvent.Wait(2000);
                        cancelToken.ThrowIfCancellationRequested();
                    }
                }

                if (callback.StatusHr < 0 || metas.Count == 0)
                {
                    return false;
                }

                return true;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                return false;
            }
            finally
            {
                callback.DoneEvent.Dispose();
                ReleaseComObject(idCollection);
            }
        }

        private List<RawObjectMeta> FetchPropertiesIndividually(
            List<string> objectIds,
            IPortableDeviceKeyCollection keys,
            CancellationToken cancelToken)
        {
            List<RawObjectMeta> metas = new List<RawObjectMeta>(objectIds.Count);
            for (int i = 0; i < objectIds.Count; i++)
            {
                cancelToken.ThrowIfCancellationRequested();
                IPortableDeviceValues values = null;
                try
                {
                    int hr = _properties.GetValues(objectIds[i], keys, out values);
                    if (hr >= 0 && values != null)
                    {
                        metas.Add(ExtractMeta(objectIds[i], values));
                    }
                }
                finally
                {
                    ReleaseComObject(values);
                }
            }
            return metas;
        }

        internal static RawObjectMeta ExtractMeta(string fallbackObjectId, IPortableDeviceValues values)
        {
            RawObjectMeta meta = new RawObjectMeta();

            string objId = TryGetString(values, WpdGuids.WPD_OBJECT_ID);
            meta.ObjectId = !string.IsNullOrEmpty(objId) ? objId : fallbackObjectId;
            meta.Name = TryGetString(values, WpdGuids.WPD_OBJECT_NAME);
            meta.OriginalFileName = TryGetString(values, WpdGuids.WPD_OBJECT_ORIGINAL_FILE_NAME);
            meta.ContentType = TryGetGuid(values, WpdGuids.WPD_OBJECT_CONTENT_TYPE);
            meta.SizeBytes = TryGetSize(values, WpdGuids.WPD_OBJECT_SIZE);

            meta.IsContainer =
                meta.ContentType == WpdGuids.WPD_CONTENT_TYPE_FOLDER ||
                meta.ContentType == WpdGuids.WPD_CONTENT_TYPE_FUNCTIONAL_OBJECT;

            DateTime dt;
            if (TryGetDate(values, WpdGuids.WPD_OBJECT_DATE_AUTHORED, out dt))
            {
                meta.DateTaken = dt;
                meta.DateSource = "Date Authored";
            }
            else if (TryGetDate(values, WpdGuids.WPD_OBJECT_DATE_CREATED, out dt))
            {
                meta.DateTaken = dt;
                meta.DateSource = "Date Created";
            }
            else if (TryGetDate(values, WpdGuids.WPD_OBJECT_DATE_MODIFIED, out dt))
            {
                meta.DateTaken = dt;
                meta.DateSource = "Date Modified";
            }

            return meta;
        }

        private static string TryGetString(IPortableDeviceValues values, PropertyKey key)
        {
            PropertyKey k = key;
            string s;
            int hr = values.GetStringValue(ref k, out s);
            return hr >= 0 ? s : null;
        }

        private static Guid TryGetGuid(IPortableDeviceValues values, PropertyKey key)
        {
            PropertyKey k = key;
            Guid g;
            int hr = values.GetGuidValue(ref k, out g);
            return hr >= 0 ? g : Guid.Empty;
        }

        private static long TryGetSize(IPortableDeviceValues values, PropertyKey key)
        {
            PropertyKey k = key;
            ulong u64;
            if (values.GetUnsignedLargeIntegerValue(ref k, out u64) >= 0)
            {
                return (long)Math.Min(u64, (ulong)long.MaxValue);
            }
            uint u32;
            if (values.GetUnsignedIntegerValue(ref k, out u32) >= 0)
            {
                return u32;
            }
            return 0;
        }

        private static bool TryGetDate(IPortableDeviceValues values, PropertyKey key, out DateTime result)
        {
            result = DateTime.MinValue;
            PropertyKey k = key;
            PropVariant pv;
            int hr = values.GetValue(ref k, out pv);
            if (hr < 0) return false;
            try
            {
                return pv.TryGetDateTime(out result);
            }
            finally
            {
                pv.Clear();
            }
        }

        public Stream OpenObjectStream(string objectId, out int optimalBufferSize)
        {
            if (!_isOpen) throw new InvalidOperationException("Device is not open.");

            PropertyKey resKey = WpdGuids.WPD_RESOURCE_DEFAULT;
            uint optSize = 0;
            IStream comStream;
            int hr = _resources.GetStream(objectId, ref resKey, WpdGuids.STGM_READ, ref optSize, out comStream);
            if (hr < 0 || comStream == null)
            {
                Marshal.ThrowExceptionForHR(hr < 0 ? hr : unchecked((int)0x80004005));
            }

            // Clamp transfer buffer to a sweet spot for high USB throughput (256 KB .. 2 MB).
            int bufferSize = (int)optSize;
            if (bufferSize < 262144) bufferSize = 262144;
            if (bufferSize > 2097152) bufferSize = 2097152;
            optimalBufferSize = bufferSize;

            return new ComReadStream(comStream);
        }

        public void Close()
        {
            if (_device != null && _isOpen)
            {
                try { _device.Close(); } catch { }
            }
            _isOpen = false;
            ConnectedDevice = null;

            ReleaseComObject(_resources); _resources = null;
            ReleaseComObject(_properties); _properties = null;
            ReleaseComObject(_content); _content = null;
            ReleaseComObject(_device); _device = null;
        }

        public void Dispose()
        {
            if (!_disposed)
            {
                Close();
                _disposed = true;
            }
        }

        private static void ReleaseComObject(object obj)
        {
            if (obj != null && Marshal.IsComObject(obj))
            {
                try { Marshal.ReleaseComObject(obj); } catch { }
            }
        }

        private sealed class FolderNode
        {
            public readonly string ObjectId;
            public readonly string RelativePath;

            public FolderNode(string objectId, string relativePath)
            {
                ObjectId = objectId;
                RelativePath = relativePath;
            }
        }

        internal sealed class RawObjectMeta
        {
            public string ObjectId;
            public string Name;
            public string OriginalFileName;
            public Guid ContentType;
            public long SizeBytes;
            public bool IsContainer;
            public DateTime? DateTaken;
            public string DateSource;
        }

        private sealed class BulkCallback : IPortableDevicePropertiesBulkCallback
        {
            private readonly List<RawObjectMeta> _target;
            public readonly ManualResetEventSlim DoneEvent = new ManualResetEventSlim(false);
            public int StatusHr;

            public BulkCallback(List<RawObjectMeta> target)
            {
                _target = target;
            }

            public int OnStart(ref Guid pContext)
            {
                return 0;
            }

            public int OnProgress(ref Guid pContext, IPortableDeviceValuesCollection pResults)
            {
                if (pResults == null) return 0;
                uint count = 0;
                if (pResults.GetCount(ref count) < 0) return 0;

                for (uint i = 0; i < count; i++)
                {
                    IPortableDeviceValues values = null;
                    try
                    {
                        if (pResults.GetAt(i, out values) >= 0 && values != null)
                        {
                            RawObjectMeta meta = ExtractMeta(null, values);
                            if (!string.IsNullOrEmpty(meta.ObjectId))
                            {
                                lock (_target)
                                {
                                    _target.Add(meta);
                                }
                            }
                        }
                    }
                    finally
                    {
                        ReleaseComObject(values);
                    }
                }
                return 0;
            }

            public int OnEnd(ref Guid pContext, int hrStatus)
            {
                StatusHr = hrStatus;
                DoneEvent.Set();
                return 0;
            }
        }

        // Lightweight wrapper around COM IStream for fast sequential reads with zero extra copies.
        private sealed class ComReadStream : Stream
        {
            private IStream _comStream;
            private readonly IntPtr _bytesReadPtr;
            private bool _disposed;

            public ComReadStream(IStream comStream)
            {
                _comStream = comStream;
                _bytesReadPtr = Marshal.AllocHGlobal(sizeof(int));
            }

            public override bool CanRead { get { return true; } }
            public override bool CanSeek { get { return false; } }
            public override bool CanWrite { get { return false; } }
            public override long Length { get { throw new NotSupportedException(); } }
            public override long Position
            {
                get { throw new NotSupportedException(); }
                set { throw new NotSupportedException(); }
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                if (_disposed) throw new ObjectDisposedException("ComReadStream");
                if (offset == 0)
                {
                    Marshal.WriteInt32(_bytesReadPtr, 0);
                    _comStream.Read(buffer, count, _bytesReadPtr);
                    return Marshal.ReadInt32(_bytesReadPtr);
                }

                byte[] temp = new byte[count];
                Marshal.WriteInt32(_bytesReadPtr, 0);
                _comStream.Read(temp, count, _bytesReadPtr);
                int read = Marshal.ReadInt32(_bytesReadPtr);
                if (read > 0)
                {
                    Buffer.BlockCopy(temp, 0, buffer, offset, read);
                }
                return read;
            }

            public override void Flush() { }
            public override long Seek(long offset, SeekOrigin origin) { throw new NotSupportedException(); }
            public override void SetLength(long value) { throw new NotSupportedException(); }
            public override void Write(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }

            protected override void Dispose(bool disposing)
            {
                if (!_disposed)
                {
                    _disposed = true;
                    Marshal.FreeHGlobal(_bytesReadPtr);
                    ReleaseComObject(_comStream);
                    _comStream = null;
                }
                base.Dispose(disposing);
            }
        }
    }
}
