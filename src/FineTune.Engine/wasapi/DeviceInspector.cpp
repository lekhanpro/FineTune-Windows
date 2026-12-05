// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
#include "DeviceInspector.h"

#include <algorithm>
#include <cstring>

#include "../src/Guids.h"
#include "../src/Log.h"
#include "PolicyConfig.h"

namespace ft {
namespace wasapi {

namespace {
std::vector<uint8_t> copyFormat(const WAVEFORMATEX* f) {
    std::vector<uint8_t> bytes;
    if (f == nullptr) return bytes;
    const size_t size = sizeof(WAVEFORMATEX) + (f->wFormatTag == WAVE_FORMAT_PCM ? 0 : f->cbSize);
    bytes.resize(std::max(size, sizeof(WAVEFORMATEX)));
    std::memcpy(bytes.data(), f, size);
    return bytes;
}
}  // namespace

FormatSummary DeviceInspector::summarize(const WAVEFORMATEX* f) {
    FormatSummary s;
    if (f == nullptr) return s;
    s.sampleRate = f->nSamplesPerSec;
    s.channels = f->nChannels;
    s.containerBits = f->wBitsPerSample;
    s.bitsPerSample = f->wBitsPerSample;
    s.isFloat = f->wFormatTag == WAVE_FORMAT_IEEE_FLOAT;
    if (f->wFormatTag == WAVE_FORMAT_EXTENSIBLE && f->cbSize >= sizeof(WAVEFORMATEXTENSIBLE) - sizeof(WAVEFORMATEX)) {
        const auto* ext = reinterpret_cast<const WAVEFORMATEXTENSIBLE*>(f);
        s.isFloat = IsEqualGUID(ext->SubFormat, guids::SUBTYPE_IEEE_FLOAT) != 0;
        if (ext->Samples.wValidBitsPerSample != 0) s.bitsPerSample = ext->Samples.wValidBitsPerSample;
    }
    s.valid = s.sampleRate > 0 && s.channels > 0;
    return s;
}

DWORD DeviceInspector::defaultChannelMask(uint16_t channels) {
    switch (channels) {
        case 1: return SPEAKER_FRONT_CENTER;
        case 2: return SPEAKER_FRONT_LEFT | SPEAKER_FRONT_RIGHT;
        case 3: return SPEAKER_FRONT_LEFT | SPEAKER_FRONT_RIGHT | SPEAKER_FRONT_CENTER;
        case 4: return SPEAKER_FRONT_LEFT | SPEAKER_FRONT_RIGHT | SPEAKER_BACK_LEFT | SPEAKER_BACK_RIGHT;
        case 5:
            return SPEAKER_FRONT_LEFT | SPEAKER_FRONT_RIGHT | SPEAKER_FRONT_CENTER | SPEAKER_BACK_LEFT |
                   SPEAKER_BACK_RIGHT;
        case 6:
            return SPEAKER_FRONT_LEFT | SPEAKER_FRONT_RIGHT | SPEAKER_FRONT_CENTER | SPEAKER_LOW_FREQUENCY |
                   SPEAKER_SIDE_LEFT | SPEAKER_SIDE_RIGHT;
        case 8:
            return SPEAKER_FRONT_LEFT | SPEAKER_FRONT_RIGHT | SPEAKER_FRONT_CENTER | SPEAKER_LOW_FREQUENCY |
                   SPEAKER_BACK_LEFT | SPEAKER_BACK_RIGHT | SPEAKER_SIDE_LEFT | SPEAKER_SIDE_RIGHT;
        default: return 0;
    }
}

WAVEFORMATEXTENSIBLE DeviceInspector::makeExtensible(uint32_t rate, uint16_t channels, uint16_t containerBits,
                                                     uint16_t validBits, bool isFloat) {
    WAVEFORMATEXTENSIBLE f;
    std::memset(&f, 0, sizeof(f));
    f.Format.wFormatTag = WAVE_FORMAT_EXTENSIBLE;
    f.Format.nChannels = channels;
    f.Format.nSamplesPerSec = rate;
    f.Format.wBitsPerSample = containerBits;
    f.Format.nBlockAlign = static_cast<WORD>(channels * containerBits / 8);
    f.Format.nAvgBytesPerSec = rate * f.Format.nBlockAlign;
    f.Format.cbSize = sizeof(WAVEFORMATEXTENSIBLE) - sizeof(WAVEFORMATEX);
    f.Samples.wValidBitsPerSample = validBits != 0 ? validBits : containerBits;
    f.dwChannelMask = defaultChannelMask(channels);
    f.SubFormat = isFloat ? guids::SUBTYPE_IEEE_FLOAT : guids::SUBTYPE_PCM;
    return f;
}

bool DeviceInspector::probeExclusiveFormat(IAudioClient* client, uint32_t rate, const FormatSummary& current,
                                           WAVEFORMATEXTENSIBLE* accepted) {
    if (client == nullptr || accepted == nullptr || !current.valid) return false;
    WAVEFORMATEXTENSIBLE probe =
        makeExtensible(rate, current.channels, current.containerBits, current.bitsPerSample, current.isFloat);
    if (client->IsFormatSupported(AUDCLNT_SHAREMODE_EXCLUSIVE, &probe.Format, nullptr) == S_OK) {
        *accepted = probe;
        return true;
    }
    // Many drivers only advertise their native container (e.g. 24-in-32 PCM).
    if (!current.isFloat && current.containerBits != 32) {
        WAVEFORMATEXTENSIBLE alt = makeExtensible(rate, current.channels, 32, current.bitsPerSample, false);
        if (client->IsFormatSupported(AUDCLNT_SHAREMODE_EXCLUSIVE, &alt.Format, nullptr) == S_OK) {
            *accepted = alt;
            return true;
        }
    }
    return false;
}

bool DeviceInspector::mixFormat(IMMDevice* device, std::vector<uint8_t>& bytes) {
    bytes.clear();
    if (device == nullptr) return false;
    ComPtr<IAudioClient> client;
    if (FAILED(device->Activate(guids::IID_AudioClient, CLSCTX_ALL, nullptr, client.putVoid())) || !client) return false;
    WAVEFORMATEX* mix = nullptr;
    if (FAILED(client->GetMixFormat(&mix)) || mix == nullptr) return false;
    bytes = copyFormat(mix);
    CoTaskMemFree(mix);
    return !bytes.empty();
}

bool DeviceInspector::deviceFormatProperty(IMMDevice* device, std::vector<uint8_t>& bytes) {
    bytes.clear();
    if (device == nullptr) return false;
    ComPtr<IPropertyStore> store;
    if (FAILED(device->OpenPropertyStore(STGM_READ, store.put())) || !store) return false;
    PropVariant v;
    if (SUCCEEDED(store->GetValue(guids::PKEY_AudioEngineDeviceFormat, &v)) && v.get().vt == VT_BLOB &&
        v.get().blob.pBlobData != nullptr && v.get().blob.cbSize >= sizeof(WAVEFORMATEX)) {
        bytes.assign(v.get().blob.pBlobData, v.get().blob.pBlobData + v.get().blob.cbSize);
        return true;
    }
    return false;
}

bool DeviceInspector::deviceFormat(IMMDevice* device, std::vector<uint8_t>& bytes) {
    if (deviceFormatProperty(device, bytes)) return true;
    return mixFormat(device, bytes);
}

bool DeviceInspector::isExclusiveInUse(IMMDevice* device) {
    if (device == nullptr) return false;
    ComPtr<IAudioClient> client;
    if (FAILED(device->Activate(guids::IID_AudioClient, CLSCTX_ALL, nullptr, client.putVoid())) || !client) return false;
    WAVEFORMATEX* mix = nullptr;
    HRESULT hr = client->GetMixFormat(&mix);
    if (hr == AUDCLNT_E_DEVICE_IN_USE) return true;
    if (FAILED(hr) || mix == nullptr) return false;
    // A shared-mode stream cannot be initialized while another client holds the endpoint
    // exclusively. The probe stream is never started and is released immediately.
    hr = client->Initialize(AUDCLNT_SHAREMODE_SHARED, AUDCLNT_STREAMFLAGS_NOPERSIST, 200000, 0, mix, nullptr);
    CoTaskMemFree(mix);
    return hr == AUDCLNT_E_DEVICE_IN_USE;
}

void DeviceInspector::inspect(IMMDevice* device, DeviceRecord& rec) {
    std::vector<uint8_t> bytes;
    if (rec.flow == FT_FLOW_CAPTURE) {
        // Capture endpoints: property store only. Activating/initializing an IAudioClient on
        // a microphone triggers the privacy consent check and the "microphone in use"
        // indicator, which a device listing must never do.
        if (!deviceFormatProperty(device, bytes)) return;
        const FormatSummary s = summarize(reinterpret_cast<const WAVEFORMATEX*>(bytes.data()));
        if (s.valid) {
            rec.sampleRate = s.sampleRate;
            rec.bitsPerSample = s.bitsPerSample;
            rec.channels = s.channels;
            rec.isFloat = s.isFloat;
        }
        rec.exclusiveInUse = false;
        return;
    }
    if (deviceFormat(device, bytes)) {
        const FormatSummary s = summarize(reinterpret_cast<const WAVEFORMATEX*>(bytes.data()));
        if (s.valid) {
            rec.sampleRate = s.sampleRate;
            rec.bitsPerSample = s.bitsPerSample;
            rec.channels = s.channels;
            rec.isFloat = s.isFloat;
        }
    }
    rec.exclusiveInUse = isExclusiveInUse(device);
}

std::vector<uint32_t> DeviceInspector::supportedSampleRates(IMMDevice* device) {
    std::vector<uint32_t> rates;
    std::vector<uint8_t> bytes;
    if (!deviceFormat(device, bytes)) return rates;
    const FormatSummary current = summarize(reinterpret_cast<const WAVEFORMATEX*>(bytes.data()));
    if (!current.valid) return rates;

    ComPtr<IAudioClient> client;
    if (SUCCEEDED(device->Activate(guids::IID_AudioClient, CLSCTX_ALL, nullptr, client.putVoid())) && client) {
        for (uint32_t rate : kCandidateRates) {
            WAVEFORMATEXTENSIBLE probe;
            if (probeExclusiveFormat(client.get(), rate, current, &probe)) rates.push_back(rate);
        }
    }
    if (std::find(rates.begin(), rates.end(), current.sampleRate) == rates.end()) rates.push_back(current.sampleRate);
    std::sort(rates.begin(), rates.end());
    return rates;
}

HRESULT DeviceInspector::setSampleRate(PolicyConfig& policy, IMMDevice* device, const std::wstring& uid, uint32_t rate) {
    if (device == nullptr || rate == 0) return E_INVALIDARG;
    std::vector<uint8_t> bytes;
    if (!deviceFormat(device, bytes)) return E_FAIL;
    const FormatSummary current = summarize(reinterpret_cast<const WAVEFORMATEX*>(bytes.data()));
    if (!current.valid) return E_FAIL;
    if (current.sampleRate == rate) return S_OK;

    // The exact format the driver accepted (native container may differ from the current one).
    WAVEFORMATEXTENSIBLE endpointFormat;
    {
        ComPtr<IAudioClient> client;
        const HRESULT hr = device->Activate(guids::IID_AudioClient, CLSCTX_ALL, nullptr, client.putVoid());
        if (FAILED(hr) || !client) return FAILED(hr) ? hr : E_FAIL;
        if (!probeExclusiveFormat(client.get(), rate, current, &endpointFormat)) return AUDCLNT_E_UNSUPPORTED_FORMAT;
    }
    WAVEFORMATEXTENSIBLE mix = makeExtensible(rate, current.channels, 32, 32, true);
    const HRESULT hr = policy.setDeviceFormat(uid, &endpointFormat.Format, &mix.Format);
    if (FAILED(hr)) {
        FT_LOGW(L"SetDeviceFormat(%u Hz) failed: 0x%08lx", rate, static_cast<unsigned long>(hr));
    }
    return hr;
}

}  // namespace wasapi
}  // namespace ft
