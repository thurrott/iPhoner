using System;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace iPhoner
{
    internal static class WpdGuids
    {
        public const string CLSID_PortableDeviceManager = "0af10cec-2ecd-4b92-9581-34f6ae0637f3";
        public const string CLSID_PortableDevice = "728a21c5-3d9e-48d7-9810-864848f0f404";
        public const string CLSID_PortableDeviceFTM = "f7c0039a-4762-488a-b4b3-760ef9a1ba9b";
        public const string CLSID_PortableDeviceValues = "0c15d503-d017-47ce-9016-7b3f978721cc";
        public const string CLSID_PortableDeviceKeyCollection = "de2d022d-2480-43be-97f0-d1fa2cf98f4f";
        public const string CLSID_PortableDevicePropVariantCollection = "08a99e2f-6d6d-4b80-af5a-baf2bcbe4cb9";

        public const string WPD_DEVICE_OBJECT_ID = "DEVICE";

        public static readonly Guid WPD_CONTENT_TYPE_FUNCTIONAL_OBJECT =
            new Guid("99ED0160-17FF-4C44-9D98-1D7A6F941921");

        public static readonly Guid WPD_CONTENT_TYPE_FOLDER =
            new Guid("27E2E392-A111-48E0-AB0C-E17705A05F85");

        public static readonly Guid WPD_CONTENT_TYPE_IMAGE =
            new Guid("EF2107D5-A52A-4243-A26B-62D4176D7603");

        public static readonly Guid WPD_CONTENT_TYPE_VIDEO =
            new Guid("9261B03C-3D78-4519-85E3-02C5E1F50BB9");

        private static readonly Guid FMTID_Object =
            new Guid("EF6B490D-5CD8-437A-AFFC-DA8B60EE4A3C");

        private static readonly Guid FMTID_Client =
            new Guid("204D9F0C-2292-4080-9F42-40664E70F859");

        private static readonly Guid FMTID_Resource =
            new Guid("E81E79BE-34F0-41BF-B53F-F1A06AE87842");

        public static readonly PropertyKey WPD_OBJECT_ID = new PropertyKey(FMTID_Object, 2);
        public static readonly PropertyKey WPD_OBJECT_PARENT_ID = new PropertyKey(FMTID_Object, 3);
        public static readonly PropertyKey WPD_OBJECT_NAME = new PropertyKey(FMTID_Object, 4);
        public static readonly PropertyKey WPD_OBJECT_CONTENT_TYPE = new PropertyKey(FMTID_Object, 7);
        public static readonly PropertyKey WPD_OBJECT_SIZE = new PropertyKey(FMTID_Object, 11);
        public static readonly PropertyKey WPD_OBJECT_ORIGINAL_FILE_NAME = new PropertyKey(FMTID_Object, 12);
        public static readonly PropertyKey WPD_OBJECT_DATE_CREATED = new PropertyKey(FMTID_Object, 18);
        public static readonly PropertyKey WPD_OBJECT_DATE_MODIFIED = new PropertyKey(FMTID_Object, 19);
        public static readonly PropertyKey WPD_OBJECT_DATE_AUTHORED = new PropertyKey(FMTID_Object, 20);

        public static readonly PropertyKey WPD_RESOURCE_DEFAULT = new PropertyKey(FMTID_Resource, 0);

        public static readonly PropertyKey WPD_CLIENT_NAME = new PropertyKey(FMTID_Client, 2);
        public static readonly PropertyKey WPD_CLIENT_MAJOR_VERSION = new PropertyKey(FMTID_Client, 3);
        public static readonly PropertyKey WPD_CLIENT_MINOR_VERSION = new PropertyKey(FMTID_Client, 4);
        public static readonly PropertyKey WPD_CLIENT_REVISION = new PropertyKey(FMTID_Client, 5);
        public static readonly PropertyKey WPD_CLIENT_DESIRED_ACCESS = new PropertyKey(FMTID_Client, 9);

        public const uint GENERIC_READ = 0x80000000;
        public const uint STGM_READ = 0x00000000;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    internal struct PropertyKey
    {
        public Guid fmtid;
        public uint pid;

        public PropertyKey(Guid fmtid, uint pid)
        {
            this.fmtid = fmtid;
            this.pid = pid;
        }
    }

    // ABI-exact PROPVARIANT for both x86 (16 bytes) and x64 (24 bytes).
    [StructLayout(LayoutKind.Sequential)]
    internal struct PropVariant
    {
        public ushort vt;
        public ushort wReserved1;
        public ushort wReserved2;
        public ushort wReserved3;
        public IntPtr ptr1;
        public IntPtr ptr2;

        public const ushort VT_EMPTY = 0;
        public const ushort VT_NULL = 1;
        public const ushort VT_DATE = 7;
        public const ushort VT_BSTR = 8;
        public const ushort VT_UI4 = 19;
        public const ushort VT_I8 = 20;
        public const ushort VT_UI8 = 21;
        public const ushort VT_LPWSTR = 31;
        public const ushort VT_FILETIME = 64;

        [DllImport("ole32.dll")]
        private static extern int PropVariantClear(ref PropVariant pvar);

        public static PropVariant FromString(string value)
        {
            PropVariant pv = new PropVariant();
            pv.vt = VT_LPWSTR;
            pv.ptr1 = Marshal.StringToCoTaskMemUni(value);
            return pv;
        }

        public void Clear()
        {
            if (vt != VT_EMPTY)
            {
                PropVariantClear(ref this);
            }
        }

        private long ReadInt64()
        {
            if (IntPtr.Size == 8)
            {
                return ptr1.ToInt64();
            }
            uint low = (uint)ptr1.ToInt32();
            uint high = (uint)ptr2.ToInt32();
            return (long)(((ulong)high << 32) | low);
        }

        public bool TryGetDateTime(out DateTime result)
        {
            result = DateTime.MinValue;
            try
            {
                if (vt == VT_DATE)
                {
                    double oaDate = BitConverter.Int64BitsToDouble(ReadInt64());
                    if (oaDate > 1.0 && oaDate < 2958465.0)
                    {
                        DateTime dt = DateTime.FromOADate(oaDate);
                        if (dt.Year >= 1901 && dt.Year <= 2100)
                        {
                            result = dt;
                            return true;
                        }
                    }
                    return false;
                }
                if (vt == VT_FILETIME)
                {
                    long ft = ReadInt64();
                    if (ft > 0)
                    {
                        DateTime dt = DateTime.FromFileTime(ft);
                        if (dt.Year >= 1901 && dt.Year <= 2100)
                        {
                            result = dt;
                            return true;
                        }
                    }
                    return false;
                }
                if ((vt == VT_LPWSTR || vt == VT_BSTR) && ptr1 != IntPtr.Zero)
                {
                    string s = vt == VT_BSTR
                        ? Marshal.PtrToStringBSTR(ptr1)
                        : Marshal.PtrToStringUni(ptr1);
                    return DateParser.TryParseWpdDateString(s, out result);
                }
            }
            catch
            {
                return false;
            }
            return false;
        }
    }

    internal static class DateParser
    {
        private static readonly string[] WpdDateFormats = new string[]
        {
            "yyyy/MM/dd:HH:mm:ss.fff",
            "yyyy/MM/dd:HH:mm:ss.f",
            "yyyy/MM/dd:HH:mm:ss",
            "yyyy:MM:dd HH:mm:ss",
            "yyyy-MM-dd HH:mm:ss",
            "yyyy-MM-ddTHH:mm:ss",
            "yyyy-MM-ddTHH:mm:ssZ",
            "yyyyMMddTHHmmss",
            "yyyyMMddTHHmmss.f",
            "yyyyMMddTHHmmss.ff",
            "yyyyMMddTHHmmss.fff",
            "yyyyMMddTHHmmssZ",
            "yyyy-MM-dd"
        };

        public static bool TryParseWpdDateString(string raw, out DateTime result)
        {
            result = DateTime.MinValue;
            if (string.IsNullOrWhiteSpace(raw))
            {
                return false;
            }

            string trimmed = raw.Trim();
            // Strip trailing timezone offset like +0000 or -0500 on PTP strings (e.g. 20240615T143022-0400)
            if (trimmed.Length >= 20 && trimmed[8] == 'T' && (trimmed[15] == '+' || trimmed[15] == '-'))
            {
                trimmed = trimmed.Substring(0, 15);
            }

            DateTime parsed;
            if (DateTime.TryParseExact(trimmed, WpdDateFormats, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeLocal | DateTimeStyles.AllowWhiteSpaces, out parsed))
            {
                if (parsed.Year >= 1901 && parsed.Year <= 2100)
                {
                    result = parsed;
                    return true;
                }
            }

            if (DateTime.TryParse(trimmed, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeLocal, out parsed))
            {
                if (parsed.Year >= 1901 && parsed.Year <= 2100)
                {
                    result = parsed;
                    return true;
                }
            }

            return false;
        }

        // Modern iOS creates DCIM folders like "202406__" or "202312_A"
        public static bool TryParseIosFolderDate(string folderName, out DateTime result)
        {
            result = DateTime.MinValue;
            if (string.IsNullOrEmpty(folderName) || folderName.Length < 6)
            {
                return false;
            }

            for (int i = 0; i < 6; i++)
            {
                if (!char.IsDigit(folderName[i]))
                {
                    return false;
                }
            }

            int year;
            int month;
            if (!int.TryParse(folderName.Substring(0, 4), out year) ||
                !int.TryParse(folderName.Substring(4, 2), out month))
            {
                return false;
            }

            if (year >= 2007 && year <= 2100 && month >= 1 && month <= 12)
            {
                result = new DateTime(year, month, 1);
                return true;
            }
            return false;
        }
    }

    [ComImport]
    [Guid("a1567595-4c2f-4574-a6fa-ecef917b9a40")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPortableDeviceManager
    {
        [PreserveSig]
        int GetDevices(
            [In, Out, MarshalAs(UnmanagedType.LPArray)] IntPtr[] pPnPDeviceIDs,
            ref uint pcPnPDeviceIDs);

        [PreserveSig]
        int RefreshDeviceList();

        [PreserveSig]
        int GetDeviceFriendlyName(
            [MarshalAs(UnmanagedType.LPWStr)] string pszPnPDeviceID,
            [In, Out, MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.U2)] char[] pDeviceFriendlyName,
            ref uint pcchDeviceFriendlyName);

        [PreserveSig]
        int GetDeviceDescription(
            [MarshalAs(UnmanagedType.LPWStr)] string pszPnPDeviceID,
            [In, Out, MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.U2)] char[] pDeviceDescription,
            ref uint pcchDeviceDescription);

        [PreserveSig]
        int GetDeviceManufacturer(
            [MarshalAs(UnmanagedType.LPWStr)] string pszPnPDeviceID,
            [In, Out, MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.U2)] char[] pDeviceManufacturer,
            ref uint pcchDeviceManufacturer);

        [PreserveSig]
        int GetDeviceProperty(
            [MarshalAs(UnmanagedType.LPWStr)] string pszPnPDeviceID,
            [MarshalAs(UnmanagedType.LPWStr)] string pszDevicePropertyName,
            IntPtr pData,
            ref uint pcbData,
            ref uint pdwType);

        [PreserveSig]
        int GetPrivateDevices(
            [In, Out, MarshalAs(UnmanagedType.LPArray)] IntPtr[] pPnPDeviceIDs,
            ref uint pcPnPDeviceIDs);
    }

    [ComImport]
    [Guid("625e2df8-6392-4cf0-9ad1-3cfa5f17775c")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPortableDevice
    {
        [PreserveSig]
        int Open(
            [MarshalAs(UnmanagedType.LPWStr)] string pszPnPDeviceID,
            IPortableDeviceValues pClientInfo);

        [PreserveSig]
        int SendCommand(
            uint dwFlags,
            IPortableDeviceValues pParameters,
            out IPortableDeviceValues ppResults);

        [PreserveSig]
        int Content(out IPortableDeviceContent ppContent);

        [PreserveSig]
        int Capabilities(out IntPtr ppCapabilities);

        [PreserveSig]
        int Cancel();

        [PreserveSig]
        int Close();

        [PreserveSig]
        int Advise(
            uint dwFlags,
            IntPtr pCallback,
            IPortableDeviceValues pParameters,
            [MarshalAs(UnmanagedType.LPWStr)] out string ppszCookie);

        [PreserveSig]
        int Unadvise([MarshalAs(UnmanagedType.LPWStr)] string pszCookie);

        [PreserveSig]
        int GetPnPDeviceID([MarshalAs(UnmanagedType.LPWStr)] out string ppszPnPDeviceID);
    }

    [ComImport]
    [Guid("6a96ed84-7c73-4480-9938-bf5af477d426")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPortableDeviceContent
    {
        [PreserveSig]
        int EnumObjects(
            uint dwFlags,
            [MarshalAs(UnmanagedType.LPWStr)] string pszParentObjectID,
            IPortableDeviceValues pFilter,
            out IEnumPortableDeviceObjectIDs ppenum);

        [PreserveSig]
        int Properties(out IPortableDeviceProperties ppProperties);

        [PreserveSig]
        int Transfer(out IPortableDeviceResources ppResources);

        [PreserveSig]
        int CreateObjectWithPropertiesOnly(
            IPortableDeviceValues pValues,
            [MarshalAs(UnmanagedType.LPWStr)] out string ppszObjectID);

        [PreserveSig]
        int CreateObjectWithPropertiesAndData(
            IPortableDeviceValues pValues,
            out IStream ppData,
            ref uint pdwOptimalWriteBufferSize,
            [MarshalAs(UnmanagedType.LPWStr)] out string ppszCookie);

        [PreserveSig]
        int Delete(
            uint dwOptions,
            IPortableDevicePropVariantCollection pObjectIDs,
            out IPortableDevicePropVariantCollection ppResults);

        [PreserveSig]
        int GetObjectIDsFromPersistentUniqueIDs(
            IPortableDevicePropVariantCollection pPersistentUniqueIDs,
            out IPortableDevicePropVariantCollection ppObjectIDs);

        [PreserveSig]
        int Cancel();

        [PreserveSig]
        int Move(
            IPortableDevicePropVariantCollection pObjectIDs,
            [MarshalAs(UnmanagedType.LPWStr)] string pszDestinationFolderObjectID,
            out IPortableDevicePropVariantCollection ppResults);

        [PreserveSig]
        int Copy(
            IPortableDevicePropVariantCollection pObjectIDs,
            [MarshalAs(UnmanagedType.LPWStr)] string pszDestinationFolderObjectID,
            out IPortableDevicePropVariantCollection ppResults);
    }

    [ComImport]
    [Guid("10ece955-cf41-4728-bfa0-41eedf1bbf19")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IEnumPortableDeviceObjectIDs
    {
        [PreserveSig]
        int Next(
            uint cObjects,
            [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] IntPtr[] pObjIDs,
            ref uint pcFetched);

        [PreserveSig]
        int Skip(uint cObjects);

        [PreserveSig]
        int Reset();

        [PreserveSig]
        int Clone(out IEnumPortableDeviceObjectIDs ppenum);

        [PreserveSig]
        int Cancel();
    }

    [ComImport]
    [Guid("7f6d695c-03df-4439-a809-59266beee3a6")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPortableDeviceProperties
    {
        [PreserveSig]
        int GetSupportedProperties(
            [MarshalAs(UnmanagedType.LPWStr)] string pszObjectID,
            out IPortableDeviceKeyCollection ppKeys);

        [PreserveSig]
        int GetPropertyAttributes(
            [MarshalAs(UnmanagedType.LPWStr)] string pszObjectID,
            ref PropertyKey key,
            out IPortableDeviceValues ppAttributes);

        [PreserveSig]
        int GetValues(
            [MarshalAs(UnmanagedType.LPWStr)] string pszObjectID,
            IPortableDeviceKeyCollection pKeys,
            out IPortableDeviceValues ppValues);

        [PreserveSig]
        int SetValues(
            [MarshalAs(UnmanagedType.LPWStr)] string pszObjectID,
            IPortableDeviceValues pValues,
            out IPortableDeviceValues ppResults);

        [PreserveSig]
        int Delete(
            [MarshalAs(UnmanagedType.LPWStr)] string pszObjectID,
            IPortableDeviceKeyCollection pKeys);

        [PreserveSig]
        int Cancel();
    }

    [ComImport]
    [Guid("482b05c0-4056-44ed-9e0f-5e23b009da93")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPortableDevicePropertiesBulk
    {
        [PreserveSig]
        int QueueGetValuesByObjectList(
            IPortableDevicePropVariantCollection pObjectIDs,
            IPortableDeviceKeyCollection pKeys,
            IPortableDevicePropertiesBulkCallback pCallback,
            out Guid pContext);

        [PreserveSig]
        int QueueGetValuesByObjectFormat(
            ref Guid pguidObjectFormat,
            [MarshalAs(UnmanagedType.LPWStr)] string pszParentObjectID,
            uint dwDepth,
            IPortableDeviceKeyCollection pKeys,
            IPortableDevicePropertiesBulkCallback pCallback,
            out Guid pContext);

        [PreserveSig]
        int QueueSetValuesByObjectList(
            IPortableDeviceValuesCollection pObjectValues,
            IPortableDevicePropertiesBulkCallback pCallback,
            out Guid pContext);

        [PreserveSig]
        int Start(ref Guid pContext);

        [PreserveSig]
        int Cancel(ref Guid pContext);
    }

    [ComImport]
    [Guid("9deacb80-11e8-40e3-a9f3-f557986a7845")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPortableDevicePropertiesBulkCallback
    {
        [PreserveSig]
        int OnStart(ref Guid pContext);

        [PreserveSig]
        int OnProgress(ref Guid pContext, IPortableDeviceValuesCollection pResults);

        [PreserveSig]
        int OnEnd(ref Guid pContext, int hrStatus);
    }

    [ComImport]
    [Guid("fd8878ac-d841-4d17-891c-e6829cdb6934")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPortableDeviceResources
    {
        [PreserveSig]
        int GetSupportedResources(
            [MarshalAs(UnmanagedType.LPWStr)] string pszObjectID,
            out IPortableDeviceKeyCollection ppKeys);

        [PreserveSig]
        int GetResourceAttributes(
            [MarshalAs(UnmanagedType.LPWStr)] string pszObjectID,
            ref PropertyKey key,
            out IPortableDeviceValues ppResourceAttributes);

        [PreserveSig]
        int GetStream(
            [MarshalAs(UnmanagedType.LPWStr)] string pszObjectID,
            ref PropertyKey key,
            uint dwMode,
            ref uint pdwOptimalBufferSize,
            out IStream ppStream);

        [PreserveSig]
        int Delete(
            [MarshalAs(UnmanagedType.LPWStr)] string pszObjectID,
            IPortableDeviceKeyCollection pKeys);

        [PreserveSig]
        int Cancel();

        [PreserveSig]
        int CreateResource(
            IPortableDeviceValues pResourceAttributes,
            out IStream ppData,
            ref uint pdwOptimalWriteBufferSize,
            [MarshalAs(UnmanagedType.LPWStr)] out string ppszCookie);
    }

    [ComImport]
    [Guid("6848f6f2-3155-4f86-b6f5-263eeeab3143")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPortableDeviceValues
    {
        [PreserveSig] int GetCount(ref uint pcelt);
        [PreserveSig] int GetAt(uint index, ref PropertyKey pKey, out PropVariant pValue);
        [PreserveSig] int SetValue(ref PropertyKey key, ref PropVariant pValue);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant pValue);
        [PreserveSig] int SetStringValue(ref PropertyKey key, [MarshalAs(UnmanagedType.LPWStr)] string Value);
        [PreserveSig] int GetStringValue(ref PropertyKey key, [MarshalAs(UnmanagedType.LPWStr)] out string pValue);
        [PreserveSig] int SetUnsignedIntegerValue(ref PropertyKey key, uint Value);
        [PreserveSig] int GetUnsignedIntegerValue(ref PropertyKey key, out uint pValue);
        [PreserveSig] int SetSignedIntegerValue(ref PropertyKey key, int Value);
        [PreserveSig] int GetSignedIntegerValue(ref PropertyKey key, out int pValue);
        [PreserveSig] int SetUnsignedLargeIntegerValue(ref PropertyKey key, ulong Value);
        [PreserveSig] int GetUnsignedLargeIntegerValue(ref PropertyKey key, out ulong pValue);
        [PreserveSig] int SetSignedLargeIntegerValue(ref PropertyKey key, long Value);
        [PreserveSig] int GetSignedLargeIntegerValue(ref PropertyKey key, out long pValue);
        [PreserveSig] int SetFloatValue(ref PropertyKey key, float Value);
        [PreserveSig] int GetFloatValue(ref PropertyKey key, out float pValue);
        [PreserveSig] int SetErrorValue(ref PropertyKey key, int Value);
        [PreserveSig] int GetErrorValue(ref PropertyKey key, out int pValue);
        [PreserveSig] int SetKeyValue(ref PropertyKey key, ref PropertyKey Value);
        [PreserveSig] int GetKeyValue(ref PropertyKey key, out PropertyKey pValue);
        [PreserveSig] int SetBoolValue(ref PropertyKey key, [MarshalAs(UnmanagedType.Bool)] bool Value);
        [PreserveSig] int GetBoolValue(ref PropertyKey key, [MarshalAs(UnmanagedType.Bool)] out bool pValue);
        [PreserveSig] int SetIUnknownValue(ref PropertyKey key, [MarshalAs(UnmanagedType.IUnknown)] object pValue);
        [PreserveSig] int GetIUnknownValue(ref PropertyKey key, [MarshalAs(UnmanagedType.IUnknown)] out object ppValue);
        [PreserveSig] int SetGuidValue(ref PropertyKey key, ref Guid Value);
        [PreserveSig] int GetGuidValue(ref PropertyKey key, out Guid pValue);
        [PreserveSig] int SetBufferValue(ref PropertyKey key, IntPtr pValue, uint cbValue);
        [PreserveSig] int GetBufferValue(ref PropertyKey key, out IntPtr ppValue, out uint pcbValue);
        [PreserveSig] int SetIPortableDeviceValuesValue(ref PropertyKey key, IPortableDeviceValues pValue);
        [PreserveSig] int GetIPortableDeviceValuesValue(ref PropertyKey key, out IPortableDeviceValues ppValue);
        [PreserveSig] int SetIPortableDevicePropVariantCollectionValue(ref PropertyKey key, IPortableDevicePropVariantCollection pValue);
        [PreserveSig] int GetIPortableDevicePropVariantCollectionValue(ref PropertyKey key, out IPortableDevicePropVariantCollection ppValue);
        [PreserveSig] int SetIPortableDeviceKeyCollectionValue(ref PropertyKey key, IPortableDeviceKeyCollection pValue);
        [PreserveSig] int GetIPortableDeviceKeyCollectionValue(ref PropertyKey key, out IPortableDeviceKeyCollection ppValue);
        [PreserveSig] int SetIPortableDeviceValuesCollectionValue(ref PropertyKey key, IPortableDeviceValuesCollection pValue);
        [PreserveSig] int GetIPortableDeviceValuesCollectionValue(ref PropertyKey key, out IPortableDeviceValuesCollection ppValue);
        [PreserveSig] int RemoveValue(ref PropertyKey key);
        [PreserveSig] int CopyValuesFromPropertyStore(IntPtr pStore);
        [PreserveSig] int CopyValuesToPropertyStore(IntPtr pStore);
        [PreserveSig] int Clear();
    }

    [ComImport]
    [Guid("dada2357-e0ad-492e-98db-dd61c53ba353")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPortableDeviceKeyCollection
    {
        [PreserveSig] int GetCount(ref uint pcElems);
        [PreserveSig] int GetAt(uint dwIndex, ref PropertyKey pKey);
        [PreserveSig] int Add(ref PropertyKey key);
        [PreserveSig] int Clear();
        [PreserveSig] int RemoveAt(uint dwIndex);
    }

    [ComImport]
    [Guid("89b2e422-4f1b-4316-bcef-a44afea83eb3")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPortableDevicePropVariantCollection
    {
        [PreserveSig] int GetCount(ref uint pcElems);
        [PreserveSig] int GetAt(uint dwIndex, out PropVariant pValue);
        [PreserveSig] int Add(ref PropVariant pValue);
        [PreserveSig] int GetType(out ushort pvt);
        [PreserveSig] int ChangeType(ushort vt);
        [PreserveSig] int Clear();
        [PreserveSig] int RemoveAt(uint dwIndex);
    }

    [ComImport]
    [Guid("6e3f2d79-4e07-48c4-8208-d8c2e5af4a99")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPortableDeviceValuesCollection
    {
        [PreserveSig] int GetCount(ref uint pcElems);
        [PreserveSig] int GetAt(uint dwIndex, out IPortableDeviceValues ppValues);
        [PreserveSig] int Add(IPortableDeviceValues pValues);
        [PreserveSig] int Clear();
        [PreserveSig] int RemoveAt(uint dwIndex);
    }

    internal static class WpdFactory
    {
        public static IPortableDeviceManager CreateDeviceManager()
        {
            Type t = Type.GetTypeFromCLSID(new Guid(WpdGuids.CLSID_PortableDeviceManager));
            return (IPortableDeviceManager)Activator.CreateInstance(t);
        }

        public static IPortableDevice CreatePortableDevice()
        {
            try
            {
                Type ftm = Type.GetTypeFromCLSID(new Guid(WpdGuids.CLSID_PortableDeviceFTM));
                return (IPortableDevice)Activator.CreateInstance(ftm);
            }
            catch
            {
                Type std = Type.GetTypeFromCLSID(new Guid(WpdGuids.CLSID_PortableDevice));
                return (IPortableDevice)Activator.CreateInstance(std);
            }
        }

        public static IPortableDeviceValues CreateValues()
        {
            Type t = Type.GetTypeFromCLSID(new Guid(WpdGuids.CLSID_PortableDeviceValues));
            return (IPortableDeviceValues)Activator.CreateInstance(t);
        }

        public static IPortableDeviceKeyCollection CreateKeyCollection()
        {
            Type t = Type.GetTypeFromCLSID(new Guid(WpdGuids.CLSID_PortableDeviceKeyCollection));
            return (IPortableDeviceKeyCollection)Activator.CreateInstance(t);
        }

        public static IPortableDevicePropVariantCollection CreatePropVariantCollection()
        {
            Type t = Type.GetTypeFromCLSID(new Guid(WpdGuids.CLSID_PortableDevicePropVariantCollection));
            return (IPortableDevicePropVariantCollection)Activator.CreateInstance(t);
        }
    }
}
