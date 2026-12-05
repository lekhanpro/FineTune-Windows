// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
/*
 * FineTune Audio Sink - adapter.cpp
 *
 * Driver entry, AddDevice and StartDevice for the root-enumerated virtual
 * audio adapter ROOT\FineTuneVirtualSink. KMDF is initialised in "miniport"
 * mode (WdfDriverInitNoDispatchOverride) so PortCls keeps ownership of every
 * IRP dispatch routine, exactly like the SysVAD sample.
 */
#include "definitions.h"
#include <wdf.h>
#include <wdfminiport.h>
#include "common.h"
#include "minipairs.h"

extern "C" DRIVER_INITIALIZE DriverEntry;
DRIVER_ADD_DEVICE FtAddDevice;
DRIVER_UNLOAD FtDriverUnload;
_Dispatch_type_(IRP_MJ_PNP) DRIVER_DISPATCH FtPnpHandler;

NTSTATUS FtStartDevice(_In_ PDEVICE_OBJECT DeviceObject,
                       _In_ PIRP Irp,
                       _In_ PRESOURCELIST ResourceList);

/* PortCls' unload routine, chained from FtDriverUnload. */
static PDRIVER_UNLOAD g_PcDriverUnload = NULL;

static VOID FtReleaseAdapterCommon(_In_ PDEVICE_OBJECT DeviceObject)
{
    PortClassDeviceContext* ext = static_cast<PortClassDeviceContext*>(DeviceObject->DeviceExtension);
    if (ext != NULL && ext->m_pCommon != NULL)
    {
        ext->m_pCommon->Cleanup();
        ext->m_pCommon->Release();
        ext->m_pCommon = NULL;
    }
}

#pragma code_seg("PAGE")

_Use_decl_annotations_
VOID FtDriverUnload(PDRIVER_OBJECT DriverObject)
{
    PAGED_CODE();

    FT_LOG("FineTuneSink: DriverUnload\n");

    if (DriverObject == NULL)
    {
        return;
    }

    /* PortCls first, then the KMDF miniport-mode driver object. */
    if (g_PcDriverUnload != NULL)
    {
        g_PcDriverUnload(DriverObject);
    }
    if (WdfGetDriver() != NULL)
    {
        WdfDriverMiniportUnload(WdfGetDriver());
    }
}

_Use_decl_annotations_
NTSTATUS FtPnpHandler(PDEVICE_OBJECT DeviceObject, PIRP Irp)
{
    PAGED_CODE();

    PIO_STACK_LOCATION stack = IoGetCurrentIrpStackLocation(Irp);

    switch (stack->MinorFunction)
    {
    case IRP_MN_STOP_DEVICE:
    case IRP_MN_SURPRISE_REMOVAL:
    case IRP_MN_REMOVE_DEVICE:
        /* Drop our port/miniport references before PortCls tears the
           subdevices down. */
        FtReleaseAdapterCommon(DeviceObject);
        break;

    default:
        break;
    }

    return PcDispatchIrp(DeviceObject, Irp);
}

_Use_decl_annotations_
NTSTATUS FtAddDevice(PDRIVER_OBJECT DriverObject, PDEVICE_OBJECT PhysicalDeviceObject)
{
    PAGED_CODE();

    FT_LOG("FineTuneSink: AddDevice\n");

    /* 0 = default PortCls device-extension size (PORT_CLASS_DEVICE_EXTENSION_SIZE). */
    return PcAddAdapterDevice(DriverObject,
                              PhysicalDeviceObject,
                              PCPFNSTARTDEVICE(FtStartDevice),
                              FT_MAX_MINIPORTS,
                              0);
}

NTSTATUS FtStartDevice(_In_ PDEVICE_OBJECT DeviceObject,
                       _In_ PIRP Irp,
                       _In_ PRESOURCELIST ResourceList)
{
    PAGED_CODE();

    NTSTATUS        ntStatus;
    PUNKNOWN        unknownCommon = NULL;
    PADAPTERCOMMON  adapterCommon = NULL;

    FT_LOG("FineTuneSink: StartDevice\n");

    if (DeviceObject == NULL)
    {
        return STATUS_INVALID_PARAMETER;
    }

    PortClassDeviceContext* ext = static_cast<PortClassDeviceContext*>(DeviceObject->DeviceExtension);

    /* A restart after IRP_MN_STOP_DEVICE: make sure nothing stale survives. */
    FtReleaseAdapterCommon(DeviceObject);

    ntStatus = NewAdapterCommon(&unknownCommon, NULL);
    if (!NT_SUCCESS(ntStatus))
    {
        goto Exit;
    }

    ntStatus = unknownCommon->QueryInterface(IID_IAdapterCommon, (PVOID*)&adapterCommon);
    if (!NT_SUCCESS(ntStatus))
    {
        goto Exit;
    }

    ntStatus = adapterCommon->Init(DeviceObject);
    if (!NT_SUCCESS(ntStatus))
    {
        goto Exit;
    }

    ntStatus = adapterCommon->InstallEndpoint(Irp, &g_FtSpeakerMiniports, ResourceList);
    if (!NT_SUCCESS(ntStatus))
    {
        FT_ERR("FineTuneSink: InstallEndpoint failed 0x%08X\n", ntStatus);
        goto Exit;
    }

    /* Keep the adapter object alive for the lifetime of the device. */
    ext->m_pCommon = adapterCommon;
    adapterCommon->AddRef();

Exit:
    if (!NT_SUCCESS(ntStatus) && adapterCommon != NULL)
    {
        adapterCommon->Cleanup();
    }
    if (adapterCommon != NULL)
    {
        adapterCommon->Release();
    }
    if (unknownCommon != NULL)
    {
        unknownCommon->Release();
    }
    return ntStatus;
}

#pragma code_seg("INIT")

_Use_decl_annotations_
NTSTATUS DriverEntry(PDRIVER_OBJECT DriverObject, PUNICODE_STRING RegistryPathName)   /* C linkage from the declaration above */
{
    NTSTATUS          ntStatus;
    WDF_DRIVER_CONFIG config;

    FT_LOG("FineTuneSink: DriverEntry\n");

    /*
     * KMDF in miniport mode: the framework must not install dispatch routines,
     * PortCls handles every IRP.
     */
    WDF_DRIVER_CONFIG_INIT(&config, WDF_NO_EVENT_CALLBACK);
    config.DriverInitFlags |= WdfDriverInitNoDispatchOverride;
    config.DriverPoolTag    = FT_POOLTAG;

    ntStatus = WdfDriverCreate(DriverObject,
                               RegistryPathName,
                               WDF_NO_OBJECT_ATTRIBUTES,
                               &config,
                               WDF_NO_HANDLE);
    if (!NT_SUCCESS(ntStatus))
    {
        FT_ERR("FineTuneSink: WdfDriverCreate failed 0x%08X\n", ntStatus);
        return ntStatus;
    }

    ntStatus = PcInitializeAdapterDriver(DriverObject,
                                         RegistryPathName,
                                         (PDRIVER_ADD_DEVICE)FtAddDevice);
    if (!NT_SUCCESS(ntStatus))
    {
        FT_ERR("FineTuneSink: PcInitializeAdapterDriver failed 0x%08X\n", ntStatus);
        WdfDriverMiniportUnload(WdfGetDriver());
        return ntStatus;
    }

    /* Intercept stop/remove so we can release our references first. */
    DriverObject->MajorFunction[IRP_MJ_PNP] = FtPnpHandler;

    /* Chain PortCls' unload routine. */
    g_PcDriverUnload = DriverObject->DriverUnload;
    DriverObject->DriverUnload = FtDriverUnload;

    return STATUS_SUCCESS;
}

#pragma code_seg()
