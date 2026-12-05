// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
/*
 * FineTune Audio Sink - common.cpp
 *
 * CAdapterCommon: installs the topology and WaveRT subdevices for the endpoint
 * and connects them. Derived from the SysVAD CAdapterCommon design, reduced to
 * one static endpoint (no jack detection, no dynamic endpoints, no offload).
 */
#include "definitions.h"
#include "common.h"

class CAdapterCommon : public IAdapterCommon, public CUnknown
{
public:
    DECLARE_STD_UNKNOWN();

    explicit CAdapterCommon(_In_opt_ PUNKNOWN UnknownOuter)
        : CUnknown(UnknownOuter),
          m_pDeviceObject(NULL),
          m_pTopoPort(NULL),
          m_pWavePort(NULL),
          m_pTopoMiniport(NULL),
          m_pWaveMiniport(NULL)
    {
    }

    ~CAdapterCommon();

    /* IAdapterCommon */
    STDMETHODIMP_(NTSTATUS)       Init(_In_ PDEVICE_OBJECT DeviceObject);
    STDMETHODIMP_(PDEVICE_OBJECT) GetDeviceObject();
    STDMETHODIMP_(NTSTATUS)       InstallEndpoint(_In_opt_ PIRP Irp,
                                                  _In_ const ENDPOINT_MINIPAIR* MiniportPair,
                                                  _In_opt_ PRESOURCELIST ResourceList);
    STDMETHODIMP_(VOID)           Cleanup();

private:
    NTSTATUS InstallSubdevice(_In_opt_ PIRP Irp,
                              _In_ PCWSTR Name,
                              _In_ REFGUID PortClassId,
                              _In_ PFN_FT_CREATE_MINIPORT CreateMiniport,
                              _In_ const ENDPOINT_MINIPAIR* MiniportPair,
                              _In_opt_ PRESOURCELIST ResourceList,
                              _Out_ PUNKNOWN* PortUnknown,
                              _Out_ PUNKNOWN* MiniportUnknown);

    VOID UnregisterSubdevice(_In_ PUNKNOWN PortUnknown);
    VOID UnregisterPhysicalConnection(_In_ PUNKNOWN FromPort, _In_ ULONG FromPin,
                                      _In_ PUNKNOWN ToPort, _In_ ULONG ToPin);
    VOID ReleaseAll();

    PDEVICE_OBJECT m_pDeviceObject;
    PUNKNOWN       m_pTopoPort;
    PUNKNOWN       m_pWavePort;
    PUNKNOWN       m_pTopoMiniport;
    PUNKNOWN       m_pWaveMiniport;
};

#pragma code_seg("PAGE")

NTSTATUS NewAdapterCommon(_Out_ PUNKNOWN* Unknown, _In_opt_ PUNKNOWN UnknownOuter)
{
    PAGED_CODE();

    if (Unknown == NULL)
    {
        return STATUS_INVALID_PARAMETER;
    }
    *Unknown = NULL;

    CAdapterCommon* common = new (POOL_FLAG_NON_PAGED, FT_POOLTAG) CAdapterCommon(UnknownOuter);
    if (common == NULL)
    {
        return STATUS_INSUFFICIENT_RESOURCES;
    }

    *Unknown = PUNKNOWN(PADAPTERCOMMON(common));
    (*Unknown)->AddRef();
    return STATUS_SUCCESS;
}

CAdapterCommon::~CAdapterCommon()
{
    PAGED_CODE();
    ReleaseAll();
    FT_LOG("FineTuneSink: CAdapterCommon destroyed\n");
}

STDMETHODIMP_(NTSTATUS)
CAdapterCommon::NonDelegatingQueryInterface(_In_ REFIID Interface, _COM_Outptr_ PVOID* Object)
{
    PAGED_CODE();

    if (Object == NULL)
    {
        return STATUS_INVALID_PARAMETER;
    }

    if (IsEqualGUID(Interface, IID_IUnknown))
    {
        *Object = PVOID(PUNKNOWN(PADAPTERCOMMON(this)));
    }
    else if (IsEqualGUID(Interface, IID_IAdapterCommon))
    {
        *Object = PVOID(PADAPTERCOMMON(this));
    }
    else
    {
        *Object = NULL;
        return STATUS_INVALID_PARAMETER;
    }

    PUNKNOWN(*Object)->AddRef();
    return STATUS_SUCCESS;
}

STDMETHODIMP_(NTSTATUS) CAdapterCommon::Init(_In_ PDEVICE_OBJECT DeviceObject)
{
    PAGED_CODE();

    if (DeviceObject == NULL)
    {
        return STATUS_INVALID_PARAMETER;
    }
    m_pDeviceObject = DeviceObject;
    return STATUS_SUCCESS;
}

STDMETHODIMP_(PDEVICE_OBJECT) CAdapterCommon::GetDeviceObject()
{
    PAGED_CODE();
    return m_pDeviceObject;
}

NTSTATUS CAdapterCommon::InstallSubdevice(_In_opt_ PIRP Irp,
                                          _In_ PCWSTR Name,
                                          _In_ REFGUID PortClassId,
                                          _In_ PFN_FT_CREATE_MINIPORT CreateMiniport,
                                          _In_ const ENDPOINT_MINIPAIR* MiniportPair,
                                          _In_opt_ PRESOURCELIST ResourceList,
                                          _Out_ PUNKNOWN* PortUnknown,
                                          _Out_ PUNKNOWN* MiniportUnknown)
{
    PAGED_CODE();

    NTSTATUS ntStatus;
    PPORT    port = NULL;
    PUNKNOWN miniport = NULL;

    *PortUnknown = NULL;
    *MiniportUnknown = NULL;

    ntStatus = PcNewPort(&port, PortClassId);
    if (!NT_SUCCESS(ntStatus))
    {
        FT_ERR("FineTuneSink: PcNewPort(%ls) failed 0x%08X\n", Name, ntStatus);
        goto Exit;
    }

    ntStatus = CreateMiniport(&miniport, PUNKNOWN(PADAPTERCOMMON(this)), MiniportPair);
    if (!NT_SUCCESS(ntStatus))
    {
        FT_ERR("FineTuneSink: miniport create (%ls) failed 0x%08X\n", Name, ntStatus);
        goto Exit;
    }

    ntStatus = port->Init(m_pDeviceObject,
                          Irp,
                          miniport,
                          PUNKNOWN(PADAPTERCOMMON(this)),
                          ResourceList);
    if (!NT_SUCCESS(ntStatus))
    {
        FT_ERR("FineTuneSink: port Init (%ls) failed 0x%08X\n", Name, ntStatus);
        goto Exit;
    }

    ntStatus = PcRegisterSubdevice(m_pDeviceObject, const_cast<PWSTR>(Name), port);
    if (!NT_SUCCESS(ntStatus))
    {
        FT_ERR("FineTuneSink: PcRegisterSubdevice(%ls) failed 0x%08X\n", Name, ntStatus);
        goto Exit;
    }

    /* Hand our references over to the caller. */
    *PortUnknown = PUNKNOWN(port);
    *MiniportUnknown = miniport;
    port = NULL;
    miniport = NULL;

Exit:
    if (miniport != NULL)
    {
        miniport->Release();
    }
    if (port != NULL)
    {
        port->Release();
    }
    return ntStatus;
}

VOID CAdapterCommon::UnregisterSubdevice(_In_ PUNKNOWN PortUnknown)
{
    PAGED_CODE();

    IUnregisterSubdevice* unregister = NULL;
    NTSTATUS ntStatus = PortUnknown->QueryInterface(IID_IUnregisterSubdevice, (PVOID*)&unregister);
    if (NT_SUCCESS(ntStatus) && unregister != NULL)
    {
        ntStatus = unregister->UnregisterSubdevice(m_pDeviceObject, PortUnknown);
        if (!NT_SUCCESS(ntStatus))
        {
            FT_ERR("FineTuneSink: UnregisterSubdevice failed 0x%08X\n", ntStatus);
        }
        unregister->Release();
    }
}

VOID CAdapterCommon::UnregisterPhysicalConnection(_In_ PUNKNOWN FromPort, _In_ ULONG FromPin,
                                                  _In_ PUNKNOWN ToPort, _In_ ULONG ToPin)
{
    PAGED_CODE();

    IUnregisterPhysicalConnection* unregister = NULL;
    NTSTATUS ntStatus = FromPort->QueryInterface(IID_IUnregisterPhysicalConnection, (PVOID*)&unregister);
    if (NT_SUCCESS(ntStatus) && unregister != NULL)
    {
        ntStatus = unregister->UnregisterPhysicalConnection(m_pDeviceObject, FromPort, FromPin, ToPort, ToPin);
        if (!NT_SUCCESS(ntStatus))
        {
            FT_ERR("FineTuneSink: UnregisterPhysicalConnection failed 0x%08X\n", ntStatus);
        }
        unregister->Release();
    }
}

STDMETHODIMP_(NTSTATUS) CAdapterCommon::InstallEndpoint(_In_opt_ PIRP Irp,
                                                        _In_ const ENDPOINT_MINIPAIR* MiniportPair,
                                                        _In_opt_ PRESOURCELIST ResourceList)
{
    PAGED_CODE();

    NTSTATUS ntStatus;
    BOOLEAN  connected = FALSE;

    if (MiniportPair == NULL || m_pDeviceObject == NULL)
    {
        return STATUS_INVALID_PARAMETER;
    }
    if (m_pTopoPort != NULL || m_pWavePort != NULL)
    {
        /* Single static endpoint: installing twice is a caller bug. */
        return STATUS_DEVICE_ALREADY_ATTACHED;
    }

    /* 1. Topology filter first (SysVAD ordering). */
    ntStatus = InstallSubdevice(Irp,
                                MiniportPair->TopoName,
                                CLSID_PortTopology,
                                MiniportPair->TopoCreateCallback,
                                MiniportPair,
                                ResourceList,
                                &m_pTopoPort,
                                &m_pTopoMiniport);
    if (!NT_SUCCESS(ntStatus))
    {
        goto Exit;
    }

    /* 2. WaveRT filter. */
    ntStatus = InstallSubdevice(Irp,
                                MiniportPair->WaveName,
                                CLSID_PortWaveRT,
                                MiniportPair->WaveCreateCallback,
                                MiniportPair,
                                ResourceList,
                                &m_pWavePort,
                                &m_pWaveMiniport);
    if (!NT_SUCCESS(ntStatus))
    {
        goto Exit;
    }

    /* 3. Render: wave bridge (out) -> topology bridge (in). */
    ntStatus = PcRegisterPhysicalConnection(m_pDeviceObject,
                                            m_pWavePort,
                                            MiniportPair->WaveBridgePin,
                                            m_pTopoPort,
                                            MiniportPair->TopoBridgePin);
    if (!NT_SUCCESS(ntStatus))
    {
        FT_ERR("FineTuneSink: PcRegisterPhysicalConnection failed 0x%08X\n", ntStatus);
        goto Exit;
    }
    connected = TRUE;

    FT_LOG("FineTuneSink: endpoint installed\n");

Exit:
    if (!NT_SUCCESS(ntStatus))
    {
        /* Roll back whatever was registered so a retry of StartDevice starts clean. */
        if (connected)
        {
            UnregisterPhysicalConnection(m_pWavePort, MiniportPair->WaveBridgePin,
                                         m_pTopoPort, MiniportPair->TopoBridgePin);
        }
        if (m_pWavePort != NULL)
        {
            UnregisterSubdevice(m_pWavePort);
        }
        if (m_pTopoPort != NULL)
        {
            UnregisterSubdevice(m_pTopoPort);
        }
        ReleaseAll();
    }
    return ntStatus;
}

VOID CAdapterCommon::ReleaseAll()
{
    PAGED_CODE();

    if (m_pWaveMiniport != NULL)
    {
        m_pWaveMiniport->Release();
        m_pWaveMiniport = NULL;
    }
    if (m_pWavePort != NULL)
    {
        m_pWavePort->Release();
        m_pWavePort = NULL;
    }
    if (m_pTopoMiniport != NULL)
    {
        m_pTopoMiniport->Release();
        m_pTopoMiniport = NULL;
    }
    if (m_pTopoPort != NULL)
    {
        m_pTopoPort->Release();
        m_pTopoPort = NULL;
    }
}

STDMETHODIMP_(VOID) CAdapterCommon::Cleanup()
{
    PAGED_CODE();

    /*
     * On stop/remove PortCls tears the subdevices down itself; we only drop the
     * references we cached so the port/miniport objects can be destroyed.
     */
    ReleaseAll();
}

#pragma code_seg()
