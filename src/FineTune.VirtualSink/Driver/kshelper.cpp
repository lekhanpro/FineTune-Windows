// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
/*
 * FineTune Audio Sink - kshelper.cpp
 */
#include "definitions.h"
#include "kshelper.h"

static const ULONG g_FtSampleRates[] = { 44100, 48000, 96000, 192000 };

/* Channel counts we expose, best first (used by the intersection handler). */
static const ULONG g_FtChannelCounts[] = { 8, 6, 4, 2 };

static ULONG FtPopCount(_In_ ULONG Value)
{
    ULONG count = 0;
    while (Value != 0)
    {
        Value &= (Value - 1);
        ++count;
    }
    return count;
}

BOOLEAN FtIsSupportedSampleRate(_In_ ULONG Rate)
{
    for (ULONG i = 0; i < SIZEOF_ARRAY(g_FtSampleRates); ++i)
    {
        if (g_FtSampleRates[i] == Rate)
        {
            return TRUE;
        }
    }
    return FALSE;
}

ULONG FtDefaultChannelMask(_In_ ULONG Channels)
{
    switch (Channels)
    {
    case 2:  return KSAUDIO_SPEAKER_STEREO;
    case 4:  return KSAUDIO_SPEAKER_QUAD;
    case 6:  return KSAUDIO_SPEAKER_5POINT1;
    case 8:  return KSAUDIO_SPEAKER_7POINT1_SURROUND;
    default: return 0;
    }
}

PWAVEFORMATEX FtGetWaveFormatEx(_In_ PKSDATAFORMAT DataFormat, _In_ ULONG FormatBufferSize)
{
    if (DataFormat == NULL || FormatBufferSize < sizeof(KSDATAFORMAT))
    {
        return NULL;
    }
    if (DataFormat->FormatSize > FormatBufferSize)
    {
        return NULL;
    }
    if (!IsEqualGUID(DataFormat->MajorFormat, KSDATAFORMAT_TYPE_AUDIO) ||
        !IsEqualGUID(DataFormat->Specifier, KSDATAFORMAT_SPECIFIER_WAVEFORMATEX))
    {
        return NULL;
    }
    if (DataFormat->FormatSize < sizeof(KSDATAFORMAT) + sizeof(WAVEFORMATEX))
    {
        return NULL;
    }

    PWAVEFORMATEX wfx = reinterpret_cast<PWAVEFORMATEX>(DataFormat + 1);

    if (wfx->wFormatTag == FT_WAVE_FORMAT_EXTENSIBLE)
    {
        if (DataFormat->FormatSize < sizeof(KSDATAFORMAT) + sizeof(WAVEFORMATEXTENSIBLE) ||
            wfx->cbSize < (sizeof(WAVEFORMATEXTENSIBLE) - sizeof(WAVEFORMATEX)))
        {
            return NULL;
        }
    }
    return wfx;
}

static BOOLEAN FtIsValidPcmDepth(_In_ ULONG ContainerBits, _In_ ULONG ValidBits)
{
    switch (ContainerBits)
    {
    case 16: return (ValidBits == 16) ? TRUE : FALSE;
    case 24: return (ValidBits == 24) ? TRUE : FALSE;
    case 32: return (ValidBits == 24 || ValidBits == 32) ? TRUE : FALSE;
    default: return FALSE;
    }
}

BOOLEAN FtIsFormatSupported(_In_ PKSDATAFORMAT DataFormat,
                            _In_ ULONG FormatBufferSize,
                            _In_ ULONG MaxChannels)
{
    PWAVEFORMATEX wfx = FtGetWaveFormatEx(DataFormat, FormatBufferSize);
    if (wfx == NULL)
    {
        return FALSE;
    }

    const ULONG channels      = wfx->nChannels;
    const ULONG rate          = wfx->nSamplesPerSec;
    const ULONG containerBits = wfx->wBitsPerSample;
    ULONG       validBits     = containerBits;
    BOOLEAN     isFloat       = FALSE;

    if (!FtIsSupportedSampleRate(rate))
    {
        return FALSE;
    }
    if (channels < FT_MIN_CHANNELS || channels > MaxChannels || channels > FT_MAX_CHANNELS)
    {
        return FALSE;
    }

    switch (wfx->wFormatTag)
    {
    case FT_WAVE_FORMAT_PCM:
        /* Plain WAVEFORMATEX is only unambiguous for stereo. */
        if (channels != 2 || !IsEqualGUID(DataFormat->SubFormat, KSDATAFORMAT_SUBTYPE_PCM))
        {
            return FALSE;
        }
        break;

    case FT_WAVE_FORMAT_IEEE_FLOAT:
        if (channels != 2 || !IsEqualGUID(DataFormat->SubFormat, KSDATAFORMAT_SUBTYPE_IEEE_FLOAT))
        {
            return FALSE;
        }
        isFloat = TRUE;
        break;

    case FT_WAVE_FORMAT_EXTENSIBLE:
    {
        PWAVEFORMATEXTENSIBLE wfext = reinterpret_cast<PWAVEFORMATEXTENSIBLE>(wfx);
        if (channels != 2 && channels != 4 && channels != 6 && channels != 8)
        {
            return FALSE;
        }
        if (wfext->dwChannelMask != 0 && FtPopCount(wfext->dwChannelMask) != channels)
        {
            return FALSE;
        }
        if (IsEqualGUID(wfext->SubFormat, KSDATAFORMAT_SUBTYPE_IEEE_FLOAT))
        {
            isFloat = TRUE;
        }
        else if (!IsEqualGUID(wfext->SubFormat, KSDATAFORMAT_SUBTYPE_PCM))
        {
            return FALSE;
        }
        if (!IsEqualGUID(DataFormat->SubFormat, wfext->SubFormat))
        {
            return FALSE;
        }
        validBits = wfext->Samples.wValidBitsPerSample;
        if (validBits == 0)
        {
            validBits = containerBits;
        }
        break;
    }

    default:
        return FALSE;
    }

    if (isFloat)
    {
        if (containerBits != 32 || validBits != 32)
        {
            return FALSE;
        }
    }
    else if (!FtIsValidPcmDepth(containerBits, validBits))
    {
        return FALSE;
    }

    const ULONG blockAlign = channels * (containerBits / 8);
    if (wfx->nBlockAlign != blockAlign)
    {
        return FALSE;
    }
    if (wfx->nAvgBytesPerSec != blockAlign * rate)
    {
        return FALSE;
    }
    return TRUE;
}

static BOOLEAN FtIsWildcardOr(_In_ REFGUID Value, _In_ REFGUID Wildcard, _In_ REFGUID Expected)
{
    return (IsEqualGUID(Value, Wildcard) || IsEqualGUID(Value, Expected)) ? TRUE : FALSE;
}

NTSTATUS FtWaveDataRangeIntersection(_In_ PKSDATARANGE ClientDataRange,
                                     _In_ PKSDATARANGE MyDataRange,
                                     _In_ ULONG OutputBufferLength,
                                     _Out_writes_bytes_to_opt_(OutputBufferLength, *ResultantFormatLength)
                                         PVOID ResultantFormat,
                                     _Out_ PULONG ResultantFormatLength,
                                     _In_ ULONG MaxChannels)
{
    if (ClientDataRange == NULL || MyDataRange == NULL || ResultantFormatLength == NULL)
    {
        return STATUS_INVALID_PARAMETER;
    }
    *ResultantFormatLength = 0;

    /* Only our audio/WAVEFORMATEX ranges are handled here. */
    if (MyDataRange->FormatSize < sizeof(KSDATARANGE_AUDIO) ||
        !IsEqualGUID(MyDataRange->MajorFormat, KSDATAFORMAT_TYPE_AUDIO) ||
        !IsEqualGUID(MyDataRange->Specifier, KSDATAFORMAT_SPECIFIER_WAVEFORMATEX))
    {
        return STATUS_NOT_IMPLEMENTED;
    }

    if (!FtIsWildcardOr(ClientDataRange->MajorFormat, KSDATAFORMAT_TYPE_WILDCARD, KSDATAFORMAT_TYPE_AUDIO) ||
        !FtIsWildcardOr(ClientDataRange->SubFormat, KSDATAFORMAT_SUBTYPE_WILDCARD, MyDataRange->SubFormat) ||
        !FtIsWildcardOr(ClientDataRange->Specifier, KSDATAFORMAT_SPECIFIER_WILDCARD, KSDATAFORMAT_SPECIFIER_WAVEFORMATEX))
    {
        return STATUS_NO_MATCH;
    }

    const KSDATARANGE_AUDIO* mine = reinterpret_cast<const KSDATARANGE_AUDIO*>(MyDataRange);
    const BOOLEAN isFloat = IsEqualGUID(MyDataRange->SubFormat, KSDATAFORMAT_SUBTYPE_IEEE_FLOAT) ? TRUE : FALSE;

    ULONG maxChannels = mine->MaximumChannels;
    ULONG minBits     = mine->MinimumBitsPerSample;
    ULONG maxBits     = mine->MaximumBitsPerSample;
    ULONG minRate     = mine->MinimumSampleFrequency;
    ULONG maxRate     = mine->MaximumSampleFrequency;

    if (maxChannels > MaxChannels)
    {
        maxChannels = MaxChannels;
    }

    /* Narrow by the client's audio range when one was supplied. */
    if (IsEqualGUID(ClientDataRange->Specifier, KSDATAFORMAT_SPECIFIER_WAVEFORMATEX) &&
        ClientDataRange->FormatSize >= sizeof(KSDATARANGE_AUDIO))
    {
        const KSDATARANGE_AUDIO* client = reinterpret_cast<const KSDATARANGE_AUDIO*>(ClientDataRange);
        if (client->MaximumChannels < maxChannels)          maxChannels = client->MaximumChannels;
        if (client->MinimumBitsPerSample > minBits)         minBits = client->MinimumBitsPerSample;
        if (client->MaximumBitsPerSample < maxBits)         maxBits = client->MaximumBitsPerSample;
        if (client->MinimumSampleFrequency > minRate)       minRate = client->MinimumSampleFrequency;
        if (client->MaximumSampleFrequency < maxRate)       maxRate = client->MaximumSampleFrequency;
    }

    /* Channels: highest standard layout inside the range. */
    ULONG channels = 0;
    for (ULONG i = 0; i < SIZEOF_ARRAY(g_FtChannelCounts); ++i)
    {
        if (g_FtChannelCounts[i] <= maxChannels)
        {
            channels = g_FtChannelCounts[i];
            break;
        }
    }
    if (channels == 0)
    {
        return STATUS_NO_MATCH;
    }

    /* Rate: 48 kHz when possible (engine default), else highest supported. */
    ULONG rate = 0;
    if (FT_DEFAULT_SAMPLE_RATE >= minRate && FT_DEFAULT_SAMPLE_RATE <= maxRate)
    {
        rate = FT_DEFAULT_SAMPLE_RATE;
    }
    else
    {
        for (ULONG i = SIZEOF_ARRAY(g_FtSampleRates); i > 0; --i)
        {
            const ULONG candidate = g_FtSampleRates[i - 1];
            if (candidate >= minRate && candidate <= maxRate)
            {
                rate = candidate;
                break;
            }
        }
    }
    if (rate == 0)
    {
        return STATUS_NO_MATCH;
    }

    /* Bit depth. */
    ULONG bits = 0;
    if (isFloat)
    {
        if (minBits <= 32 && maxBits >= 32)
        {
            bits = 32;
        }
    }
    else
    {
        static const ULONG pcmDepths[] = { 32, 24, 16 };
        for (ULONG i = 0; i < SIZEOF_ARRAY(pcmDepths); ++i)
        {
            if (pcmDepths[i] >= minBits && pcmDepths[i] <= maxBits)
            {
                bits = pcmDepths[i];
                break;
            }
        }
    }
    if (bits == 0)
    {
        return STATUS_NO_MATCH;
    }

    const ULONG required = sizeof(FT_KSDATAFORMAT_WFEXT);

    if (OutputBufferLength == 0)
    {
        *ResultantFormatLength = required;
        return STATUS_BUFFER_OVERFLOW;
    }
    if (OutputBufferLength < required || ResultantFormat == NULL)
    {
        return STATUS_BUFFER_TOO_SMALL;
    }

    PFT_KSDATAFORMAT_WFEXT result = static_cast<PFT_KSDATAFORMAT_WFEXT>(ResultantFormat);
    RtlZeroMemory(result, required);

    const ULONG blockAlign = channels * (bits / 8);

    result->DataFormat.FormatSize  = required;
    result->DataFormat.Flags       = 0;
    result->DataFormat.SampleSize  = blockAlign;
    result->DataFormat.Reserved    = 0;
    result->DataFormat.MajorFormat = KSDATAFORMAT_TYPE_AUDIO;
    result->DataFormat.SubFormat   = isFloat ? KSDATAFORMAT_SUBTYPE_IEEE_FLOAT : KSDATAFORMAT_SUBTYPE_PCM;
    result->DataFormat.Specifier   = KSDATAFORMAT_SPECIFIER_WAVEFORMATEX;

    WAVEFORMATEXTENSIBLE* wfext = &result->WaveFormatExt;
    wfext->Format.wFormatTag      = FT_WAVE_FORMAT_EXTENSIBLE;
    wfext->Format.nChannels       = static_cast<WORD>(channels);
    wfext->Format.nSamplesPerSec  = rate;
    wfext->Format.nBlockAlign     = static_cast<WORD>(blockAlign);
    wfext->Format.nAvgBytesPerSec = blockAlign * rate;
    wfext->Format.wBitsPerSample  = static_cast<WORD>(bits);
    wfext->Format.cbSize          = static_cast<WORD>(sizeof(WAVEFORMATEXTENSIBLE) - sizeof(WAVEFORMATEX));
    wfext->Samples.wValidBitsPerSample = static_cast<WORD>(bits);
    wfext->dwChannelMask          = FtDefaultChannelMask(channels);
    wfext->SubFormat              = result->DataFormat.SubFormat;

    *ResultantFormatLength = required;
    return STATUS_SUCCESS;
}

NTSTATUS FtPropertyHandlerBasicSupport(_In_ PPCPROPERTY_REQUEST PropertyRequest,
                                       _In_ ULONG AccessFlags)
{
    if (PropertyRequest->ValueSize >= sizeof(KSPROPERTY_DESCRIPTION))
    {
        PKSPROPERTY_DESCRIPTION desc = static_cast<PKSPROPERTY_DESCRIPTION>(PropertyRequest->Value);
        RtlZeroMemory(desc, sizeof(KSPROPERTY_DESCRIPTION));
        desc->AccessFlags      = AccessFlags;
        desc->DescriptionSize  = sizeof(KSPROPERTY_DESCRIPTION);
        desc->MembersListCount = 0;
        desc->Reserved         = 0;
        PropertyRequest->ValueSize = sizeof(KSPROPERTY_DESCRIPTION);
        return STATUS_SUCCESS;
    }
    if (PropertyRequest->ValueSize >= sizeof(ULONG))
    {
        *static_cast<PULONG>(PropertyRequest->Value) = AccessFlags;
        PropertyRequest->ValueSize = sizeof(ULONG);
        return STATUS_SUCCESS;
    }
    PropertyRequest->ValueSize = 0;
    return STATUS_BUFFER_TOO_SMALL;
}

ULONGLONG FtTicksToFrames(_In_ ULONGLONG Ticks, _In_ ULONGLONG Frequency, _In_ ULONG SampleRate)
{
    if (Frequency == 0)
    {
        return 0;
    }
    /* Split into whole seconds + remainder so Ticks * SampleRate never overflows. */
    const ULONGLONG seconds   = Ticks / Frequency;
    const ULONGLONG remainder = Ticks % Frequency;
    return (seconds * SampleRate) + ((remainder * SampleRate) / Frequency);
}
