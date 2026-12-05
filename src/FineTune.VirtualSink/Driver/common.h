// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
/*
 * FineTune Audio Sink - common.h
 *
 * IAdapterCommon: per-device adapter object created in StartDevice. It owns the
 * wave + topology subdevices of the single "FineTune Audio Sink" endpoint.
 */
#pragma once

#include "endpoints.h"

/* {A1EFF9D5-FF9C-4E70-AE20-05E73AD1A420} */
DEFINE_GUID(IID_IAdapterCommon,
    0xa1eff9d5, 0xff9c, 0x4e70, 0xae, 0x20, 0x05, 0xe7, 0x3a, 0xd1, 0xa4, 0x20);

DECLARE_INTERFACE_(IAdapterCommon, IUnknown)
{
    DEFINE_ABSTRACT_UNKNOWN()   /* IUnknown */

    STDMETHOD_(NTSTATUS, Init)
    (   THIS_
        _In_ PDEVICE_OBJECT DeviceObject
    ) PURE;

    STDMETHOD_(PDEVICE_OBJECT, GetDeviceObject)
    (   THIS
    ) PURE;

    /* Creates/registers the topology + wave subdevices of one endpoint and
       registers the physical connection between them. */
    STDMETHOD_(NTSTATUS, InstallEndpoint)
    (   THIS_
        _In_opt_ PIRP                       Irp,
        _In_     const ENDPOINT_MINIPAIR*   MiniportPair,
        _In_opt_ PRESOURCELIST              ResourceList
    ) PURE;

    /* Drops every reference this object holds on ports/miniports. Called on
       stop / surprise-removal / removal before PortCls processes the IRP. */
    STDMETHOD_(VOID, Cleanup)
    (   THIS
    ) PURE;
};

typedef IAdapterCommon* PADAPTERCOMMON;

/* Factory (common.cpp). Returns the object's IUnknown with one reference. */
NTSTATUS NewAdapterCommon(_Out_ PUNKNOWN* Unknown, _In_opt_ PUNKNOWN UnknownOuter);

/*
 * Layout of the PortCls device extension (PORT_CLASS_DEVICE_EXTENSION_SIZE).
 * The first slots are reserved by PortCls; the slot at index 5 is available to
 * the adapter driver (same convention as the SysVAD sample).
 */
typedef struct _PortClassDeviceContext
{
    ULONG_PTR       m_pulReserved1[2];
    PDEVICE_OBJECT  m_DoNotUsePhysicalDeviceObject;
    PVOID           m_pvReserved2;
    PVOID           m_pvReserved3;
    IAdapterCommon* m_pCommon;
    PVOID           m_pvUnused1;
    PVOID           m_pvUnused2;
    /* Opaque PortCls data follows; do not touch. */
} PortClassDeviceContext;
