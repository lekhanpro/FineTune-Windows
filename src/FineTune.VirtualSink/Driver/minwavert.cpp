// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
/*
 * FineTune Audio Sink - minwavert.cpp
 *
 * WaveRT miniport. Exposes one render streaming pin; every stream it creates
 * is a CMiniportWaveRTStream that discards audio and advances its position
 * from KeQueryPerformanceCounter.
 */
#include "definitions.h"
#include "endpoints.h"
#include "kshelper.h"
#include "minwavert.h"
#include "minwavertstream.h"

#pragma code_seg("PAGE")

NTSTATUS CreateMiniportWaveRT(_Out_ PUNKNOWN* Unknown,
                              _In_ PUNKNOWN UnknownAdapter,
                              _In_ const ENDPOINT_MINIPAIR* MiniportPair)
{
    PAGED_CODE();

    if (Unknown == NULL || MiniportPair == NULL)
    {
        return STATUS_INVALID_PARAMETER;
    }
    *Unknown = NULL;

    CMiniportWaveRT* miniport =
        new (POOL_FLAG_NON_PAGED, FT_POOLTAG) CMiniportWaveRT(UnknownAdapter, MiniportPair);
    if (miniport == NULL)
    {
        return STATUS_INSUFFICIENT_RESOURCES;
    }

    *Unknown = PUNKNOWN(PMINIPORTWAVERT(miniport));
    (*Unknown)->AddRef();
    return STATUS_SUCCESS;
}

CMiniportWaveRT::CMiniportWaveRT(_In_ PUNKNOWN UnknownAdapter, _In_ const ENDPOINT_MINIPAIR* MiniportPair)
    : CUnknown(NULL),
      m_pAdapterCommon(UnknownAdapter),
      m_pPort(NULL),
      m_pFilterDescriptor(MiniportPair->WaveDescriptor),
      m_ulMaxChannels(MiniportPair->MaxChannels),
      m_lMaxStreams(static_cast<LONG>(MiniportPair->MaxStreams)),
      m_lActiveStreams(0)
{
    PAGED_CODE();

    if (m_pAdapterCommon != NULL)
    {
        m_pAdapterCommon->AddRef();
    }
    if (m_ulMaxChannels < FT_MIN_CHANNELS || m_ulMaxChannels > FT_MAX_CHANNELS)
    {
        m_ulMaxChannels = FT_MAX_CHANNELS;
    }
    if (m_lMaxStreams <= 0)
    {
        m_lMaxStreams = FT_MAX_RENDER_STREAMS;
    }
}

CMiniportWaveRT::~CMiniportWaveRT()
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
CMiniportWaveRT::NonDelegatingQueryInterface(_In_ REFIID Interface, _COM_Outptr_ PVOID* Object)
{
    PAGED_CODE();

    if (Object == NULL)
    {
        return STATUS_INVALID_PARAMETER;
    }

    if (IsEqualGUID(Interface, IID_IUnknown))
    {
        *Object = PVOID(PUNKNOWN(PMINIPORTWAVERT(this)));
    }
    else if (IsEqualGUID(Interface, IID_IMiniport))
    {
        *Object = PVOID(PMINIPORT(this));
    }
    else if (IsEqualGUID(Interface, IID_IMiniportWaveRT))
    {
        *Object = PVOID(PMINIPORTWAVERT(this));
    }
    else
    {
        *Object = NULL;
        return STATUS_INVALID_PARAMETER;
    }

    PUNKNOWN(*Object)->AddRef();
    return STATUS_SUCCESS;
}

STDMETHODIMP_(NTSTATUS) CMiniportWaveRT::GetDescription(_Out_ PPCFILTER_DESCRIPTOR* Description)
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
CMiniportWaveRT::DataRangeIntersection(_In_ ULONG PinId,
                                       _In_ PKSDATARANGE DataRange,
                                       _In_ PKSDATARANGE MatchingDataRange,
                                       _In_ ULONG OutputBufferLength,
                                       _Out_writes_bytes_to_opt_(OutputBufferLength, *ResultantFormatLength)
                                           PVOID ResultantFormat,
                                       _Out_ PULONG ResultantFormatLength)
{
    PAGED_CODE();

    if (PinId != FT_WAVE_PIN_SINK_SYSTEM)
    {
        /* Bridge pin: let PortCls run its default handler. */
        return STATUS_NOT_IMPLEMENTED;
    }

    return FtWaveDataRangeIntersection(DataRange,
                                       MatchingDataRange,
                                       OutputBufferLength,
                                       ResultantFormat,
                                       ResultantFormatLength,
                                       m_ulMaxChannels);
}

STDMETHODIMP_(NTSTATUS) CMiniportWaveRT::Init(_In_ PUNKNOWN UnknownAdapter,
                                              _In_ PRESOURCELIST ResourceList,
                                              _In_ PPORTWAVERT Port)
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

    FT_LOG("FineTuneSink: WaveRT miniport initialised (max %lu ch)\n", m_ulMaxChannels);
    return STATUS_SUCCESS;
}

STDMETHODIMP_(NTSTATUS) CMiniportWaveRT::GetDeviceDescription(_Out_ PDEVICE_DESCRIPTION DeviceDescription)
{
    PAGED_CODE();

    if (DeviceDescription == NULL)
    {
        return STATUS_INVALID_PARAMETER;
    }

    /* No real DMA hardware: describe a generic 32-bit scatter/gather master
       (same values as SysVAD). The buffer is only ever touched by the CPU. */
    RtlZeroMemory(DeviceDescription, sizeof(DEVICE_DESCRIPTION));
    DeviceDescription->Master            = TRUE;
    DeviceDescription->ScatterGather     = TRUE;
    DeviceDescription->Dma32BitAddresses = TRUE;
    DeviceDescription->InterfaceType     = PCIBus;
    DeviceDescription->MaximumLength     = 0xFFFFFFFF;
    return STATUS_SUCCESS;
}

STDMETHODIMP_(NTSTATUS) CMiniportWaveRT::NewStream(_Out_ PMINIPORTWAVERTSTREAM* Stream,
                                                   _In_ PPORTWAVERTSTREAM PortStream,
                                                   _In_ ULONG Pin,
                                                   _In_ BOOLEAN Capture,
                                                   _In_ PKSDATAFORMAT DataFormat)
{
    PAGED_CODE();

    NTSTATUS               ntStatus;
    CMiniportWaveRTStream* stream = NULL;
    BOOLEAN                slotTaken = FALSE;

    if (Stream == NULL || PortStream == NULL || DataFormat == NULL)
    {
        return STATUS_INVALID_PARAMETER;
    }
    *Stream = NULL;

    if (Pin != FT_WAVE_PIN_SINK_SYSTEM || Capture)
    {
        return STATUS_INVALID_PARAMETER;
    }

    if (!FtIsFormatSupported(DataFormat, DataFormat->FormatSize, m_ulMaxChannels))
    {
        FT_ERR("FineTuneSink: NewStream rejected unsupported format\n");
        return STATUS_NO_MATCH;
    }

    if (!AcquireStreamSlot())
    {
        return STATUS_INSUFFICIENT_RESOURCES;
    }
    slotTaken = TRUE;

    stream = new (POOL_FLAG_NON_PAGED, FT_POOLTAG) CMiniportWaveRTStream(NULL);
    if (stream == NULL)
    {
        ntStatus = STATUS_INSUFFICIENT_RESOURCES;
        goto Exit;
    }
    stream->AddRef();   /* local reference */

    ntStatus = stream->Init(this, PortStream, DataFormat);
    if (!NT_SUCCESS(ntStatus))
    {
        goto Exit;
    }

    /* From here the stream owns the slot and returns it in its destructor. */
    slotTaken = FALSE;

    *Stream = PMINIPORTWAVERTSTREAM(stream);
    (*Stream)->AddRef();

Exit:
    if (stream != NULL)
    {
        stream->Release();
    }
    if (slotTaken)
    {
        ReleaseStreamSlot();
    }
    return ntStatus;
}

NTSTATUS CMiniportWaveRT::PropertyHandlerProposedFormat(_In_ PPCPROPERTY_REQUEST PropertyRequest)
{
    PAGED_CODE();

    if (PropertyRequest->InstanceSize < (sizeof(KSP_PIN) - RTL_SIZEOF_THROUGH_FIELD(KSP_PIN, Property)))
    {
        return STATUS_INVALID_PARAMETER;
    }
    PKSP_PIN kspPin = CONTAINING_RECORD(PropertyRequest->Instance, KSP_PIN, PinId);

    if (PropertyRequest->Verb & KSPROPERTY_TYPE_BASICSUPPORT)
    {
        return FtPropertyHandlerBasicSupport(PropertyRequest,
                                             KSPROPERTY_TYPE_SET | KSPROPERTY_TYPE_BASICSUPPORT);
    }

    if (PropertyRequest->Verb & KSPROPERTY_TYPE_SET)
    {
        if (kspPin->PinId != FT_WAVE_PIN_SINK_SYSTEM)
        {
            return STATUS_NOT_SUPPORTED;
        }
        if (PropertyRequest->Value == NULL || PropertyRequest->ValueSize < sizeof(KSDATAFORMAT))
        {
            return STATUS_BUFFER_TOO_SMALL;
        }

        PKSDATAFORMAT format = static_cast<PKSDATAFORMAT>(PropertyRequest->Value);
        return FtIsFormatSupported(format, PropertyRequest->ValueSize, m_ulMaxChannels)
                   ? STATUS_SUCCESS
                   : STATUS_NO_MATCH;
    }

    return STATUS_INVALID_DEVICE_REQUEST;
}

NTSTATUS PropertyHandler_WaveFilter(_In_ PPCPROPERTY_REQUEST PropertyRequest)
{
    PAGED_CODE();

    if (PropertyRequest == NULL || PropertyRequest->MajorTarget == NULL ||
        PropertyRequest->PropertyItem == NULL)
    {
        return STATUS_INVALID_PARAMETER;
    }

    /* MajorTarget is the miniport's IMiniportWaveRT (== its IUnknown). */
    CMiniportWaveRT* miniport =
        static_cast<CMiniportWaveRT*>(reinterpret_cast<IMiniportWaveRT*>(PropertyRequest->MajorTarget));

    NTSTATUS ntStatus = STATUS_INVALID_DEVICE_REQUEST;

    miniport->AddRef();
    if (IsEqualGUID(*PropertyRequest->PropertyItem->Set, KSPROPSETID_Pin) &&
        PropertyRequest->PropertyItem->Id == KSPROPERTY_PIN_PROPOSEDATAFORMAT)
    {
        ntStatus = miniport->PropertyHandlerProposedFormat(PropertyRequest);
    }
    miniport->Release();

    return ntStatus;
}

#pragma code_seg()

/* Non-paged: may be called from a stream destructor at any IRQL <= DISPATCH. */
BOOLEAN CMiniportWaveRT::AcquireStreamSlot()
{
    LONG current = InterlockedIncrement(&m_lActiveStreams);
    if (current > m_lMaxStreams)
    {
        InterlockedDecrement(&m_lActiveStreams);
        return FALSE;
    }
    return TRUE;
}

VOID CMiniportWaveRT::ReleaseStreamSlot()
{
    LONG current = InterlockedDecrement(&m_lActiveStreams);
    if (current < 0)
    {
        /* Should never happen; keep the counter sane. */
        InterlockedIncrement(&m_lActiveStreams);
    }
}
