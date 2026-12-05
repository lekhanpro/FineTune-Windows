// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
/*
 * FineTune Audio Sink - mintopo.cpp
 */
#include "definitions.h"
#include "endpoints.h"
#include "mintopo.h"

#pragma code_seg("PAGE")

NTSTATUS CreateMiniportTopology(_Out_ PUNKNOWN* Unknown,
                                _In_ PUNKNOWN UnknownAdapter,
                                _In_ const ENDPOINT_MINIPAIR* MiniportPair)
{
    PAGED_CODE();

    if (Unknown == NULL || MiniportPair == NULL)
    {
        return STATUS_INVALID_PARAMETER;
    }
    *Unknown = NULL;

    CMiniportTopology* miniport =
        new (POOL_FLAG_NON_PAGED, FT_POOLTAG) CMiniportTopology(UnknownAdapter, MiniportPair);
    if (miniport == NULL)
    {
        return STATUS_INSUFFICIENT_RESOURCES;
    }

    *Unknown = PUNKNOWN(PMINIPORTTOPOLOGY(miniport));
    (*Unknown)->AddRef();
    return STATUS_SUCCESS;
}

CMiniportTopology::CMiniportTopology(_In_ PUNKNOWN UnknownAdapter, _In_ const ENDPOINT_MINIPAIR* MiniportPair)
    : CUnknown(NULL),
      m_pAdapterCommon(UnknownAdapter),
      m_pPort(NULL),
      m_pFilterDescriptor(MiniportPair->TopoDescriptor)
{
    PAGED_CODE();

    if (m_pAdapterCommon != NULL)
    {
        m_pAdapterCommon->AddRef();
    }
}

CMiniportTopology::~CMiniportTopology()
{
    PAGED_CODE();

    if (m_pPort != NULL)
    {
        m_pPort->Release();
        m_pPort = NULL;
    }
    if (m_pAdapterCommon != NULL)
    {
        m_pAdapterCommon->Release();
        m_pAdapterCommon = NULL;
    }
}

STDMETHODIMP_(NTSTATUS)
CMiniportTopology::NonDelegatingQueryInterface(_In_ REFIID Interface, _COM_Outptr_ PVOID* Object)
{
    PAGED_CODE();

    if (Object == NULL)
    {
        return STATUS_INVALID_PARAMETER;
    }

    if (IsEqualGUID(Interface, IID_IUnknown))
    {
        *Object = PVOID(PUNKNOWN(PMINIPORTTOPOLOGY(this)));
    }
    else if (IsEqualGUID(Interface, IID_IMiniport))
    {
        *Object = PVOID(PMINIPORT(this));
    }
    else if (IsEqualGUID(Interface, IID_IMiniportTopology))
    {
        *Object = PVOID(PMINIPORTTOPOLOGY(this));
    }
    else
    {
        *Object = NULL;
        return STATUS_INVALID_PARAMETER;
    }

    PUNKNOWN(*Object)->AddRef();
    return STATUS_SUCCESS;
}

STDMETHODIMP_(NTSTATUS) CMiniportTopology::GetDescription(_Out_ PPCFILTER_DESCRIPTOR* Description)
{
    PAGED_CODE();

    if (Description == NULL)
    {
        return STATUS_INVALID_PARAMETER;
    }
    *Description = m_pFilterDescriptor;
    return STATUS_SUCCESS;
}

STDMETHODIMP_(NTSTATUS)
CMiniportTopology::DataRangeIntersection(_In_ ULONG PinId,
                                         _In_ PKSDATARANGE DataRange,
                                         _In_ PKSDATARANGE MatchingDataRange,
                                         _In_ ULONG OutputBufferLength,
                                         _Out_writes_bytes_to_opt_(OutputBufferLength, *ResultantFormatLength)
                                             PVOID ResultantFormat,
                                         _Out_ PULONG ResultantFormatLength)
{
    PAGED_CODE();

    UNREFERENCED_PARAMETER(PinId);
    UNREFERENCED_PARAMETER(DataRange);
    UNREFERENCED_PARAMETER(MatchingDataRange);
    UNREFERENCED_PARAMETER(OutputBufferLength);
    UNREFERENCED_PARAMETER(ResultantFormat);
    UNREFERENCED_PARAMETER(ResultantFormatLength);

    /* Bridge pins only: PortCls' default handler is correct. */
    return STATUS_NOT_IMPLEMENTED;
}

STDMETHODIMP_(NTSTATUS) CMiniportTopology::Init(_In_ PUNKNOWN UnknownAdapter,
                                                _In_ PRESOURCELIST ResourceList,
                                                _In_ PPORTTOPOLOGY Port)
{
    PAGED_CODE();

    UNREFERENCED_PARAMETER(UnknownAdapter);
    UNREFERENCED_PARAMETER(ResourceList);

    if (Port == NULL)
    {
        return STATUS_INVALID_PARAMETER;
    }
    if (m_pFilterDescriptor == NULL)
    {
        return STATUS_INVALID_DEVICE_STATE;
    }

    m_pPort = Port;
    m_pPort->AddRef();
    return STATUS_SUCCESS;
}

#pragma code_seg()
