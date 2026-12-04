using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace ClassicControlPanel.Services
{
    public sealed class AudioEndpointInfo
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        public bool IsDefault { get; set; }
        public bool IsDefaultCommunications { get; set; }
        public int Volume { get; set; }
        public bool Muted { get; set; }
        public bool IsCapture { get; set; }
    }

    /// <summary>Core Audio (MMDevice API) access: endpoints, master volume, mute, default device.</summary>
    public static class AudioService
    {
        public static List<AudioEndpointInfo> GetEndpoints(bool capture)
        {
            var list = new List<AudioEndpointInfo>();
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            try
            {
                var flow = capture ? EDataFlow.eCapture : EDataFlow.eRender;
                string defaultId = TryGetDefaultId(enumerator, flow, ERole.eMultimedia);
                string defaultCommId = TryGetDefaultId(enumerator, flow, ERole.eCommunications);

                enumerator.EnumAudioEndpoints(flow, DEVICE_STATE_ACTIVE, out IMMDeviceCollection collection);
                collection.GetCount(out int count);
                for (int i = 0; i < count; i++)
                {
                    collection.Item(i, out IMMDevice device);
                    try
                    {
                        device.GetId(out string id);
                        var info = new AudioEndpointInfo
                        {
                            Id = id,
                            IsCapture = capture,
                            IsDefault = id == defaultId,
                            IsDefaultCommunications = id == defaultCommId
                        };
                        ReadNames(device, info);
                        ReadVolume(device, info);
                        list.Add(info);
                    }
                    finally { Marshal.ReleaseComObject(device); }
                }
                Marshal.ReleaseComObject(collection);
            }
            finally { Marshal.ReleaseComObject(enumerator); }
            return list;
        }

        public static void SetVolume(string deviceId, int volumePercent, bool muted)
        {
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            try
            {
                enumerator.GetDevice(deviceId, out IMMDevice device);
                var endpoint = ActivateVolume(device);
                Guid ctx = Guid.Empty;
                endpoint.SetMasterVolumeLevelScalar(Math.Max(0, Math.Min(100, volumePercent)) / 100f, ref ctx);
                endpoint.SetMute(muted, ref ctx);
                Marshal.ReleaseComObject(endpoint);
                Marshal.ReleaseComObject(device);
            }
            finally { Marshal.ReleaseComObject(enumerator); }
        }

        /// <summary>Makes the endpoint the default for every role (console, multimedia, communications).</summary>
        public static void SetDefault(string deviceId)
        {
            var policy = (IPolicyConfig)new PolicyConfigClientComObject();
            try
            {
                Marshal.ThrowExceptionForHR(policy.SetDefaultEndpoint(deviceId, ERole.eConsole));
                Marshal.ThrowExceptionForHR(policy.SetDefaultEndpoint(deviceId, ERole.eMultimedia));
                Marshal.ThrowExceptionForHR(policy.SetDefaultEndpoint(deviceId, ERole.eCommunications));
            }
            finally { Marshal.ReleaseComObject(policy); }
        }

        private static string TryGetDefaultId(IMMDeviceEnumerator enumerator, EDataFlow flow, ERole role)
        {
            try
            {
                enumerator.GetDefaultAudioEndpoint(flow, role, out IMMDevice device);
                device.GetId(out string id);
                Marshal.ReleaseComObject(device);
                return id;
            }
            catch (COMException) { return null; }
        }

        private static void ReadNames(IMMDevice device, AudioEndpointInfo info)
        {
            try
            {
                device.OpenPropertyStore(STGM_READ, out IPropertyStore store);
                info.Name = ReadString(store, PKEY_Device_DeviceDesc) ?? "Audio device";
                info.Description = ReadString(store, PKEY_DeviceInterface_FriendlyName) ?? string.Empty;
                Marshal.ReleaseComObject(store);
            }
            catch (COMException) { info.Name = info.Name ?? "Audio device"; }
        }

        private static void ReadVolume(IMMDevice device, AudioEndpointInfo info)
        {
            try
            {
                var endpoint = ActivateVolume(device);
                endpoint.GetMasterVolumeLevelScalar(out float level);
                endpoint.GetMute(out bool muted);
                info.Volume = (int)Math.Round(level * 100);
                info.Muted = muted;
                Marshal.ReleaseComObject(endpoint);
            }
            catch (COMException) { }
        }

        private static IAudioEndpointVolume ActivateVolume(IMMDevice device)
        {
            Guid iid = typeof(IAudioEndpointVolume).GUID;
            device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out object o);
            return (IAudioEndpointVolume)o;
        }

        private static string ReadString(IPropertyStore store, PROPERTYKEY key)
        {
            store.GetValue(ref key, out PROPVARIANT pv);
            try { return pv.vt == VT_LPWSTR ? Marshal.PtrToStringUni(pv.pointerValue) : null; }
            finally { PropVariantClear(ref pv); }
        }

        // ---- COM definitions -----------------------------------------------------------------------

        private const int DEVICE_STATE_ACTIVE = 0x1;
        private const int STGM_READ = 0;
        private const int CLSCTX_ALL = 0x17;
        private const ushort VT_LPWSTR = 31;

        private static readonly PROPERTYKEY PKEY_Device_DeviceDesc =
            new PROPERTYKEY(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 2);
        private static readonly PROPERTYKEY PKEY_DeviceInterface_FriendlyName =
            new PROPERTYKEY(new Guid("026e516e-b814-414b-83cd-856d6fef4822"), 2);

        [DllImport("ole32.dll")]
        private static extern int PropVariantClear(ref PROPVARIANT pvar);

        private enum EDataFlow { eRender = 0, eCapture = 1, eAll = 2 }
        private enum ERole { eConsole = 0, eMultimedia = 1, eCommunications = 2 }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROPERTYKEY
        {
            public Guid fmtid;
            public int pid;
            public PROPERTYKEY(Guid f, int p) { fmtid = f; pid = p; }
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct PROPVARIANT
        {
            [FieldOffset(0)] public ushort vt;
            [FieldOffset(8)] public IntPtr pointerValue;
            [FieldOffset(8)] public long pad1;
            [FieldOffset(16)] public long pad2;
        }

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumeratorComObject { }

        [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
        private class PolicyConfigClientComObject { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            void EnumAudioEndpoints(EDataFlow dataFlow, int stateMask, out IMMDeviceCollection devices);
            void GetDefaultAudioEndpoint(EDataFlow dataFlow, ERole role, out IMMDevice endpoint);
            void GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
            void RegisterEndpointNotificationCallback(IntPtr client);
            void UnregisterEndpointNotificationCallback(IntPtr client);
        }

        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceCollection
        {
            void GetCount(out int count);
            void Item(int index, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            void Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
            void OpenPropertyStore(int access, out IPropertyStore properties);
            void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
            void GetState(out int state);
        }

        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore
        {
            void GetCount(out int count);
            void GetAt(int index, out PROPERTYKEY key);
            void GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
            void SetValue(ref PROPERTYKEY key, ref PROPVARIANT value);
            void Commit();
        }

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioEndpointVolume
        {
            void RegisterControlChangeNotify(IntPtr notify);
            void UnregisterControlChangeNotify(IntPtr notify);
            void GetChannelCount(out uint count);
            void SetMasterVolumeLevel(float levelDb, ref Guid eventContext);
            void SetMasterVolumeLevelScalar(float level, ref Guid eventContext);
            void GetMasterVolumeLevel(out float levelDb);
            void GetMasterVolumeLevelScalar(out float level);
            void SetChannelVolumeLevel(uint channel, float levelDb, ref Guid eventContext);
            void SetChannelVolumeLevelScalar(uint channel, float level, ref Guid eventContext);
            void GetChannelVolumeLevel(uint channel, out float levelDb);
            void GetChannelVolumeLevelScalar(uint channel, out float level);
            void SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid eventContext);
            void GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
        }

        /// <summary>Undocumented but stable since Windows 7; only SetDefaultEndpoint is used.</summary>
        [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPolicyConfig
        {
            [PreserveSig] int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr format);
            [PreserveSig] int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id, int isDefault, IntPtr format);
            [PreserveSig] int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id);
            [PreserveSig] int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr endpointFormat, IntPtr mixFormat);
            [PreserveSig] int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string id, int isDefault, IntPtr defaultPeriod, IntPtr minPeriod);
            [PreserveSig] int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr period);
            [PreserveSig] int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr mode);
            [PreserveSig] int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr mode);
            [PreserveSig] int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr key, IntPtr value);
            [PreserveSig] int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr key, IntPtr value);
            [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, ERole role);
            [PreserveSig] int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string id, int visible);
        }
    }
}
