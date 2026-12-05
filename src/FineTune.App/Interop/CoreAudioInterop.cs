// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Runtime.InteropServices;

namespace FineTune.Interop;

// Minimal Core Audio / Kernel Streaming COM declarations used by the managed Bluetooth reconnect path
// (BluetoothDeviceMonitor.ConnectAsync). Everything else in Core Audio is owned by the native engine.
// Vtable order follows mmdeviceapi.h / devicetopology.h / ks.h exactly; unused slots are declared so
// the order is preserved.

[StructLayout(LayoutKind.Sequential)]
public struct PROPERTYKEY
{
    public Guid fmtid;
    public uint pid;

    public PROPERTYKEY(Guid fmtid, uint pid)
    {
        this.fmtid = fmtid;
        this.pid = pid;
    }
}

/// <summary>PROPVARIANT (24 bytes on 64-bit). Only the members needed here are exposed.</summary>
[StructLayout(LayoutKind.Explicit, Size = 24)]
public struct PROPVARIANT
{
    [FieldOffset(0)] public ushort vt;
    [FieldOffset(8)] public IntPtr pointerValue;
    [FieldOffset(8)] public uint uintValue;
}

/// <summary>KSPROPERTY / KSIDENTIFIER.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct KSPROPERTY
{
    public Guid Set;
    public uint Id;
    public uint Flags;
}

[ComImport]
[Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IMMDeviceEnumerator
{
    [PreserveSig] int EnumAudioEndpoints(int dataFlow, uint stateMask, out IMMDeviceCollection devices);
    [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
    [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
    [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr client);
    [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr client);
}

[ComImport]
[Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IMMDeviceCollection
{
    [PreserveSig] int GetCount(out uint count);
    [PreserveSig] int Item(uint index, out IMMDevice device);
}

[ComImport]
[Guid("D666063F-1587-4E43-81F1-B948E807363F")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IMMDevice
{
    [PreserveSig] int Activate(ref Guid iid, uint clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
    [PreserveSig] int OpenPropertyStore(uint access, out IPropertyStore properties);
    [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    [PreserveSig] int GetState(out uint state);
}

[ComImport]
[Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IPropertyStore
{
    [PreserveSig] int GetCount(out uint count);
    [PreserveSig] int GetAt(uint index, out PROPERTYKEY key);
    [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
    [PreserveSig] int SetValue(ref PROPERTYKEY key, ref PROPVARIANT value);
    [PreserveSig] int Commit();
}

[ComImport]
[Guid("2A07407E-6497-4A18-9787-32F79BD0D98F")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IDeviceTopology
{
    [PreserveSig] int GetConnectorCount(out uint count);
    [PreserveSig] int GetConnector(uint index, out IConnector connector);
    [PreserveSig] int GetSubunitCount(out uint count);
    [PreserveSig] int GetSubunit(uint index, out IntPtr subunit);
    [PreserveSig] int GetPartById(uint id, out IPart part);
    [PreserveSig] int GetDeviceId([MarshalAs(UnmanagedType.LPWStr)] out string deviceId);
    [PreserveSig] int GetSignalPath(IPart from, IPart to, [MarshalAs(UnmanagedType.Bool)] bool rejectMixedPaths, out IntPtr parts);
}

[ComImport]
[Guid("9C2C4058-23F5-41DE-877A-DF3AF236A09E")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IConnector
{
    [PreserveSig] int GetType(out int type);
    [PreserveSig] int GetDataFlow(out int flow);
    [PreserveSig] int ConnectTo(IConnector connectTo);
    [PreserveSig] int Disconnect();
    [PreserveSig] int IsConnected([MarshalAs(UnmanagedType.Bool)] out bool connected);
    [PreserveSig] int GetConnectedTo(out IConnector connectedTo);
    [PreserveSig] int GetConnectorIdConnectedTo([MarshalAs(UnmanagedType.LPWStr)] out string connectorId);
    [PreserveSig] int GetDeviceIdConnectedTo([MarshalAs(UnmanagedType.LPWStr)] out string deviceId);
}

[ComImport]
[Guid("AE2DE0E4-5BCA-4F2D-AA46-5D13F8FDB3A9")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IPart
{
    [PreserveSig] int GetName([MarshalAs(UnmanagedType.LPWStr)] out string name);
    [PreserveSig] int GetLocalId(out uint id);
    [PreserveSig] int GetGlobalId([MarshalAs(UnmanagedType.LPWStr)] out string globalId);
    [PreserveSig] int GetPartType(out int partType);
    [PreserveSig] int GetSubType(out Guid subType);
    [PreserveSig] int GetControlInterfaceCount(out uint count);
    [PreserveSig] int GetControlInterface(uint index, out IntPtr controlInterface);
    [PreserveSig] int EnumPartsIncoming(out IntPtr parts);
    [PreserveSig] int EnumPartsOutgoing(out IntPtr parts);
    [PreserveSig] int GetTopologyObject(out IDeviceTopology topology);
    [PreserveSig] int Activate(uint clsContext, ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
    [PreserveSig] int RegisterControlChangeCallback(ref Guid iid, IntPtr notify);
    [PreserveSig] int UnregisterControlChangeCallback(IntPtr notify);
}

[ComImport]
[Guid("28F54685-06FD-11D2-B27A-00A0C9223196")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IKsControl
{
    [PreserveSig] int KsProperty(ref KSPROPERTY property, uint propertyLength, IntPtr propertyData, uint dataLength, out uint bytesReturned);
    [PreserveSig] int KsMethod(IntPtr method, uint methodLength, IntPtr methodData, uint dataLength, out uint bytesReturned);
    [PreserveSig] int KsEvent(IntPtr ksEvent, uint eventLength, IntPtr eventData, uint dataLength, out uint bytesReturned);
}

[ComImport]
[Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
public class MMDeviceEnumeratorComObject
{
}

public static partial class CoreAudioInterop
{
    public const int eRender = 0;
    public const int eCapture = 1;
    public const int eAll = 2;
    public const uint DEVICE_STATE_ACTIVE = 0x1;
    public const uint DEVICE_STATE_DISABLED = 0x2;
    public const uint DEVICE_STATE_NOTPRESENT = 0x4;
    public const uint DEVICE_STATE_UNPLUGGED = 0x8;
    public const uint CLSCTX_INPROC_SERVER = 0x1;
    public const uint CLSCTX_ALL = 0x17;
    public const uint STGM_READ = 0;
    public const ushort VT_CLSID = 72;
    public const uint KSPROPERTY_TYPE_GET = 0x1;
    public const uint KSPROPERTY_ONESHOT_RECONNECT = 0;
    public const uint KSPROPERTY_ONESHOT_DISCONNECT = 1;

    public static readonly Guid IID_IDeviceTopology = new("2A07407E-6497-4A18-9787-32F79BD0D98F");
    public static readonly Guid IID_IKsControl = new("28F54685-06FD-11D2-B27A-00A0C9223196");

    /// <summary>KSPROPSETID_BtAudio.</summary>
    public static readonly Guid KSPROPSETID_BtAudio = new("7FA06C40-B8F6-4C7E-8556-E8C33A12E54D");

    /// <summary>PKEY_Device_ContainerId.</summary>
    public static readonly PROPERTYKEY PKEY_Device_ContainerId = new(new Guid("8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C"), 2);

    [LibraryImport("ole32.dll")]
    public static partial int PropVariantClear(ref PROPVARIANT pvar);

    /// <summary>
    /// Asks the Bluetooth audio driver to (re)connect every audio endpoint whose container id equals
    /// <paramref name="containerId"/> (KSPROPERTY_ONESHOT_RECONNECT on the endpoint's KS filter — the same mechanism
    /// as the Windows "Connect" button in Settings). Returns the number of endpoints the request was sent to.
    /// Must run on an MTA thread (Task.Run) — never on the UI thread.
    /// </summary>
    public static int RequestBluetoothReconnect(Guid containerId) => SendOneShot(containerId, KSPROPERTY_ONESHOT_RECONNECT);

    /// <summary>KSPROPERTY_ONESHOT_DISCONNECT counterpart.</summary>
    public static int RequestBluetoothDisconnect(Guid containerId) => SendOneShot(containerId, KSPROPERTY_ONESHOT_DISCONNECT);

    private static int SendOneShot(Guid containerId, uint propertyId)
    {
        var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
        int sent = 0;
        try
        {
            if (enumerator.EnumAudioEndpoints(eAll, DEVICE_STATE_ACTIVE | DEVICE_STATE_UNPLUGGED, out var collection) < 0) return 0;
            try
            {
                collection.GetCount(out uint count);
                for (uint i = 0; i < count; i++)
                {
                    if (collection.Item(i, out var device) < 0) continue;
                    try
                    {
                        if (GetContainerId(device) != containerId) continue;
                        if (SendToEndpoint(device, propertyId)) sent++;
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(device);
                    }
                }
            }
            finally
            {
                Marshal.ReleaseComObject(collection);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(enumerator);
        }
        return sent;
    }

    private static Guid GetContainerId(IMMDevice device)
    {
        if (device.OpenPropertyStore(STGM_READ, out var store) < 0) return Guid.Empty;
        try
        {
            var key = PKEY_Device_ContainerId;
            if (store.GetValue(ref key, out var pv) < 0) return Guid.Empty;
            try
            {
                return pv.vt == VT_CLSID && pv.pointerValue != IntPtr.Zero ? Marshal.PtrToStructure<Guid>(pv.pointerValue) : Guid.Empty;
            }
            finally
            {
                PropVariantClear(ref pv);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(store);
        }
    }

    private static bool SendToEndpoint(IMMDevice device, uint propertyId)
    {
        var iidTopology = IID_IDeviceTopology;
        if (device.Activate(ref iidTopology, CLSCTX_ALL, IntPtr.Zero, out object topoObj) < 0) return false;
        var topology = (IDeviceTopology)topoObj;
        try
        {
            if (topology.GetConnector(0, out var connector) < 0) return false;
            try
            {
                if (connector.GetConnectedTo(out var other) < 0) return false;
                try
                {
                    if (other is not IPart part) return false;
                    var iidKs = IID_IKsControl;
                    if (part.Activate(CLSCTX_INPROC_SERVER, ref iidKs, out object ksObj) < 0) return false;
                    var ks = (IKsControl)ksObj;
                    try
                    {
                        var prop = new KSPROPERTY { Set = KSPROPSETID_BtAudio, Id = propertyId, Flags = KSPROPERTY_TYPE_GET };
                        int hr = ks.KsProperty(ref prop, (uint)Marshal.SizeOf<KSPROPERTY>(), IntPtr.Zero, 0, out _);
                        return hr >= 0;
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(ks);
                    }
                }
                finally
                {
                    Marshal.ReleaseComObject(other);
                }
            }
            finally
            {
                Marshal.ReleaseComObject(connector);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(topology);
        }
    }
}
