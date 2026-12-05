// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
/*
 * FineTune Audio Sink - mintopo.h
 *
 * CMiniportTopology: minimal topology miniport (bridge in -> speaker out,
 * no nodes). It exists because the audio endpoint builder needs a topology
 * filter to terminate the endpoint and to read its connector category.
 */
#pragma once

#include "endpoints.h"

class CMiniportTopology : public IMiniportTopology, public CUnknown
{
public:
    DECLARE_STD_UNKNOWN();

    CMiniportTopology(_In_ PUNKNOWN UnknownAdapter, _In_ const ENDPOINT_MINIPAIR* MiniportPair);
    ~CMiniportTopology();

    /* IMiniport */
    STDMETHODIMP_(NTSTATUS) GetDescription(_Out_ PPCFILTER_DESCRIPTOR* Description);
    STDMETHODIMP_(NTSTATUS) DataRangeIntersection(_In_ ULONG PinId,
                                                  _In_ PKSDATARANGE DataRange,
                                                  _In_ PKSDATARANGE MatchingDataRange,
                                                  _In_ ULONG OutputBufferLength,
                                                  _Out_writes_bytes_to_opt_(OutputBufferLength, *ResultantFormatLength)
                                                      PVOID ResultantFormat,
                                                  _Out_ PULONG ResultantFormatLength);

    /* IMiniportTopology */
    STDMETHODIMP_(NTSTATUS) Init(_In_ PUNKNOWN UnknownAdapter,
                                 _In_ PRESOURCELIST ResourceList,
                                 _In_ PPORTTOPOLOGY Port);

private:
    PUNKNOWN             m_pAdapterCommon;
    PPORTTOPOLOGY        m_pPort;
    PCFILTER_DESCRIPTOR* m_pFilterDescriptor;
};

NTSTATUS CreateMiniportTopology(_Out_ PUNKNOWN* Unknown,
                                _In_ PUNKNOWN UnknownAdapter,
                                _In_ const ENDPOINT_MINIPAIR* MiniportPair);
