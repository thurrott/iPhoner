using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace iPhoner
{
    internal static class SelfTests
    {
        public static int RunAll()
        {
            int passed = 0;
            int failed = 0;

            RunTest("WPD COM DeviceManager & Collections instantiation", TestWpdComCreation, ref passed, ref failed);
            RunTest("PropVariant VT_DATE / VT_FILETIME / VT_LPWSTR layout", TestPropVariantDateExtraction, ref passed, ref failed);
            RunTest("WPD Date string & iOS folder date parsing", TestDateParsing, ref passed, ref failed);
            RunTest("Year argument parsing (lists, ranges, unknown)", TestYearArgParsing, ref passed, ref failed);
            RunTest("Media classification & year summary aggregation", TestClassificationAndSummary, ref passed, ref failed);
            RunTest("Pipelined copier: year filter, layouts, collision handling, resume & timestamps", TestPipelinedCopierEndToEnd, ref passed, ref failed);

            Console.WriteLine();
            Console.WriteLine(string.Format("Self-tests finished: {0} passed, {1} failed.", passed, failed));
            return failed == 0 ? 0 : 1;
        }

        private static void RunTest(string name, Action test, ref int passed, ref int failed)
        {
            try
            {
                test();
                passed++;
                Console.WriteLine("  [PASS] " + name);
            }
            catch (Exception ex)
            {
                failed++;
                Console.WriteLine("  [FAIL] " + name + " -> " + ex.Message);
            }
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }

        private static void TestWpdComCreation()
        {
            // Verify real OS WPD COM objects instantiate and enumerate without crashing.
            List<DeviceInfo> devices = WpdDeviceClient.EnumerateDevices();
            Assert(devices != null, "EnumerateDevices returned null");

            IPortableDeviceValues vals = WpdFactory.CreateValues();
            Assert(vals != null, "CreateValues returned null");
            PropertyKey k = WpdGuids.WPD_CLIENT_NAME;
            Assert(vals.SetStringValue(ref k, "iPhonerTest") >= 0, "SetStringValue failed");
            string roundTrip;
            Assert(vals.GetStringValue(ref k, out roundTrip) >= 0 && roundTrip == "iPhonerTest",
                "GetStringValue round-trip failed");

            IPortableDeviceKeyCollection keys = WpdFactory.CreateKeyCollection();
            Assert(keys != null, "CreateKeyCollection returned null");
            Assert(keys.Add(ref k) >= 0, "KeyCollection.Add failed");

            IPortableDevicePropVariantCollection pvs = WpdFactory.CreatePropVariantCollection();
            Assert(pvs != null, "CreatePropVariantCollection returned null");
            PropVariant pv = PropVariant.FromString("o123");
            try
            {
                Assert(pvs.Add(ref pv) >= 0, "PropVariantCollection.Add failed");
            }
            finally
            {
                pv.Clear();
            }
            uint count = 0;
            Assert(pvs.GetCount(ref count) >= 0 && count == 1, "PropVariantCollection.GetCount != 1");
        }

        private static void TestPropVariantDateExtraction()
        {
            // Verify VT_DATE round-trip through real IPortableDeviceValues COM storage!
            DateTime expected = new DateTime(2024, 7, 4, 18, 30, 0);
            double oa = expected.ToOADate();
            long bits = BitConverter.DoubleToInt64Bits(oa);

            PropVariant pvDate = new PropVariant();
            pvDate.vt = PropVariant.VT_DATE;
            if (IntPtr.Size == 8)
            {
                pvDate.ptr1 = new IntPtr(bits);
            }
            else
            {
                pvDate.ptr1 = new IntPtr(unchecked((int)(bits & 0xFFFFFFFFL)));
                pvDate.ptr2 = new IntPtr(unchecked((int)((bits >> 32) & 0xFFFFFFFFL)));
            }

            IPortableDeviceValues vals = WpdFactory.CreateValues();
            PropertyKey kDate = WpdGuids.WPD_OBJECT_DATE_CREATED;
            Assert(vals.SetValue(ref kDate, ref pvDate) >= 0, "SetValue(VT_DATE) failed");

            PropVariant outPv;
            Assert(vals.GetValue(ref kDate, out outPv) >= 0, "GetValue(VT_DATE) failed");
            try
            {
                Assert(outPv.vt == PropVariant.VT_DATE, "Returned vt was not VT_DATE: " + outPv.vt);
                DateTime parsed;
                Assert(outPv.TryGetDateTime(out parsed), "TryGetDateTime failed on VT_DATE");
                Assert(Math.Abs((parsed - expected).TotalSeconds) < 1.0,
                    "VT_DATE mismatch: expected " + expected + ", got " + parsed);
            }
            finally
            {
                outPv.Clear();
            }

            // Also verify VT_LPWSTR via IPortableDeviceValues.SetStringValue -> GetValue -> TryGetDateTime
            PropertyKey kAuth = WpdGuids.WPD_OBJECT_DATE_AUTHORED;
            Assert(vals.SetStringValue(ref kAuth, "2023/11/09:08:15:00.0") >= 0, "SetStringValue date failed");
            PropVariant outStr;
            Assert(vals.GetValue(ref kAuth, out outStr) >= 0, "GetValue string date failed");
            try
            {
                DateTime parsedStr;
                Assert(outStr.TryGetDateTime(out parsedStr) && parsedStr.Year == 2023 && parsedStr.Month == 11 && parsedStr.Day == 9,
                    "VT_LPWSTR date parse failed");
            }
            finally
            {
                outStr.Clear();
            }
        }

        private static void TestDateParsing()
        {
            DateTime dt;
            Assert(DateParser.TryParseWpdDateString("2024/06/15:14:30:22.0", out dt) && dt.Year == 2024 && dt.Month == 6 && dt.Day == 15,
                "Failed WPD slash-colon format");
            Assert(DateParser.TryParseWpdDateString("20231225T091500-0500", out dt) && dt.Year == 2023 && dt.Month == 12 && dt.Day == 25,
                "Failed PTP ISO basic format with tz");
            Assert(DateParser.TryParseIosFolderDate("202208__", out dt) && dt.Year == 2022 && dt.Month == 8,
                "Failed iOS YYYYMM__ folder parse");
            Assert(!DateParser.TryParseIosFolderDate("100APPLE", out dt),
                "100APPLE should not parse as date");
        }

        private static void TestYearArgParsing()
        {
            HashSet<int> years;
            string err;
            Assert(CliRunner.TryParseYearsArg("2021,2023-2025,unknown", out years, out err), "Parse failed: " + err);
            Assert(years.Count == 5, "Expected 5 entries");
            Assert(years.Contains(2021) && years.Contains(2023) && years.Contains(2024) && years.Contains(2025) && years.Contains(0),
                "Missing expected years");
            Assert(!CliRunner.TryParseYearsArg("2025-2020", out years, out err), "Inverted range should fail");
        }

        private static void TestClassificationAndSummary()
        {
            Assert(MediaClassifier.Classify("IMG_1234.HEIC", Guid.Empty) == MediaCategory.Photo, "HEIC should be Photo");
            Assert(MediaClassifier.Classify("IMG_1234.MOV", Guid.Empty) == MediaCategory.Video, "MOV should be Video");
            Assert(MediaClassifier.Classify("IMG_1234.AAE", Guid.Empty) == MediaCategory.Sidecar, "AAE should be Sidecar");
            Assert(MediaClassifier.Classify("notes.txt", Guid.Empty) == MediaCategory.Other, "txt should be Other");

            List<MediaItem> items = new List<MediaItem>();
            items.Add(MakeItem("1", "A.HEIC", "DCIM\\202401__", 1000, new DateTime(2024, 1, 10), MediaCategory.Photo));
            items.Add(MakeItem("2", "B.MOV", "DCIM\\202401__", 5000, new DateTime(2024, 1, 11), MediaCategory.Video));
            items.Add(MakeItem("3", "C.JPG", "DCIM\\202205__", 2000, new DateTime(2022, 5, 5), MediaCategory.Photo));
            items.Add(MakeItem("4", "D.PNG", "DCIM\\100APPLE", 500, null, MediaCategory.Photo));

            List<YearSummary> summaries = MediaClassifier.BuildYearSummaries(items);
            Assert(summaries.Count == 3, "Expected 3 year buckets (2024, 2022, Unknown)");
            Assert(summaries[0].Year == 2024 && summaries[0].PhotoCount == 1 && summaries[0].VideoCount == 1, "2024 bucket mismatch");
            Assert(summaries[1].Year == 2022 && summaries[1].PhotoCount == 1, "2022 bucket mismatch");
            Assert(summaries[2].Year == 0 && summaries[2].PhotoCount == 1, "Unknown bucket should be last");
        }

        private static void TestPipelinedCopierEndToEnd()
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "iPhoner_SelfTest_" + Guid.NewGuid().ToString("N"));
            try
            {
                MockStreamSource mock = new MockStreamSource();
                List<MediaItem> all = new List<MediaItem>();

                byte[] data1 = MakePayload(131072, 0x11);
                byte[] data2 = MakePayload(262144, 0x22);
                byte[] data3 = MakePayload(65536, 0x33);
                byte[] data4 = MakePayload(4096, 0x44);

                mock.Payloads["id1"] = data1;
                mock.Payloads["id2"] = data2;
                mock.Payloads["id3"] = data3;
                mock.Payloads["id4"] = data4;

                DateTime dt2024 = new DateTime(2024, 6, 15, 10, 20, 30);
                all.Add(MakeItem("id1", "IMG_0001.HEIC", "DCIM\\100APPLE", data1.Length, dt2024, MediaCategory.Photo));
                // Intentional filename collision in same year from a second DCIM folder:
                all.Add(MakeItem("id2", "IMG_0001.HEIC", "DCIM\\101APPLE", data2.Length, dt2024, MediaCategory.Photo));
                // Different year (should be excluded when filtering to 2024):
                all.Add(MakeItem("id3", "IMG_0002.JPG", "DCIM\\202205__", data3.Length, new DateTime(2022, 5, 1), MediaCategory.Photo));
                // Video in 2024 (should be excluded when IncludeVideos=false):
                all.Add(MakeItem("id4", "IMG_0003.MOV", "DCIM\\100APPLE", data4.Length, dt2024, MediaCategory.Video));

                CopyOptions opts = new CopyOptions();
                opts.DestinationRoot = tempRoot;
                opts.SelectedYears = new HashSet<int> { 2024 };
                opts.IncludePhotos = true;
                opts.IncludeVideos = false;
                opts.Layout = FolderLayout.ByYear;
                opts.SkipExisting = true;
                opts.PreserveTimestamps = true;

                List<MediaItem> matched = MediaClassifier.FilterItems(all, opts);
                Assert(matched.Count == 2, "Expected 2 photos in 2024");

                FastPhotoCopier copier = new FastPhotoCopier();
                CopyResult r1 = copier.CopyItems(mock, matched, opts, CancellationToken.None, null, null);
                Assert(r1.CopiedFiles == 2 && r1.SkippedFiles == 0 && r1.FailedFiles == 0, "First copy counts mismatch");
                Assert(r1.TransferredBytes == data1.Length + data2.Length, "Transferred bytes mismatch");

                string p1 = Path.Combine(tempRoot, "2024", "IMG_0001.HEIC");
                string p2 = Path.Combine(tempRoot, "2024", "IMG_0001_101APPLE.HEIC");
                Assert(File.Exists(p1) && new FileInfo(p1).Length == data1.Length, "Primary file missing or wrong size");
                Assert(File.Exists(p2) && new FileInfo(p2).Length == data2.Length, "Collision-disambiguated file missing or wrong size");
                Assert(File.GetLastWriteTime(p1) == dt2024, "Timestamp not preserved on copied file");

                // Second run with SkipExisting=true must skip both files with 0 bytes transferred!
                CopyResult r2 = copier.CopyItems(mock, matched, opts, CancellationToken.None, null, null);
                Assert(r2.CopiedFiles == 0 && r2.SkippedFiles == 2 && r2.TransferredBytes == 0,
                    "Resume skip failed on second run");
            }
            finally
            {
                if (Directory.Exists(tempRoot))
                {
                    try { Directory.Delete(tempRoot, true); } catch { }
                }
            }
        }

        private static MediaItem MakeItem(string id, string name, string folder, long size, DateTime? dt, MediaCategory cat)
        {
            MediaItem item = new MediaItem();
            item.ObjectId = id;
            item.FileName = name;
            item.DeviceFolderPath = folder;
            item.SizeBytes = size;
            item.DateTaken = dt;
            item.Category = cat;
            return item;
        }

        private static byte[] MakePayload(int len, byte fill)
        {
            byte[] b = new byte[len];
            for (int i = 0; i < len; i++) b[i] = (byte)((fill + i) & 0xFF);
            return b;
        }

        private sealed class MockStreamSource : IMediaStreamSource
        {
            public readonly Dictionary<string, byte[]> Payloads = new Dictionary<string, byte[]>();

            public Stream OpenObjectStream(string objectId, out int optimalBufferSize)
            {
                optimalBufferSize = 32768;
                return new MemoryStream(Payloads[objectId], false);
            }
        }
    }
}
