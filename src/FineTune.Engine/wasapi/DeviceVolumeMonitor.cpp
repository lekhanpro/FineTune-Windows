// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
#include "DeviceVolumeMonitor.h"

#include <algorithm>
#include <cmath>
#include <set>

#include "../ddc/DdcController.h"
#include "../dsp/VolumeMapping.h"
#include "../src/Guids.h"
#include "../src/Log.h"
#include "DeviceEnumerator.h"

namespace ft {
namespace wasapi {

class DeviceVolumeMonitor::VolumeCallback final : public IAudioEndpointVolumeCallback {
public:
    VolumeCallback(std::shared_ptr<CallbackLink<DeviceVolumeMonitor>> link, std::wstring uid, const GUID& context)
        : link_(std::move(link)), uid_(std::move(uid)), context_(context) {}

    ULONG STDMETHODCALLTYPE AddRef() override { return InterlockedIncrement(&refs_); }
    ULONG STDMETHODCALLTYPE Release() override {
        const ULONG r = InterlockedDecrement(&refs_);
        if (r == 0) delete this;
        return r;
    }
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID riid, void** out) override {
        if (out == nullptr) return E_POINTER;
        if (IsEqualIID(riid, guids::IID_Unknown) || IsEqualIID(riid, guids::IID_AudioEndpointVolumeCallback)) {
            *out = static_cast<IAudioEndpointVolumeCallback*>(this);
            AddRef();
            return S_OK;
        }
        *out = nullptr;
        return E_NOINTERFACE;
    }
    HRESULT STDMETHODCALLTYPE OnNotify(PAUDIO_VOLUME_NOTIFICATION_DATA data) override {
        if (data == nullptr) return S_OK;
        if (IsEqualGUID(data->guidEventContext, context_)) return S_OK;  // echo of our own write
        const std::wstring uid = uid_;
        link_->with([&uid](DeviceVolumeMonitor& m) {
            if (m.poster_) m.poster_(uid);
        });
        return S_OK;
    }

private:
    ~VolumeCallback() = default;
    volatile LONG refs_ = 1;
    std::shared_ptr<CallbackLink<DeviceVolumeMonitor>> link_;
    std::wstring uid_;
    GUID context_;
};

DeviceVolumeMonitor::DeviceVolumeMonitor(DeviceEnumerator& devices, ddc::DdcController& ddc, ChangePoster onExternalChange)
    : devices_(devices), ddc_(ddc), poster_(std::move(onExternalChange)), link_(CallbackLink<DeviceVolumeMonitor>::create(this)) {
    if (FAILED(CoCreateGuid(&context_))) context_ = guids::IID_AudioEndpointVolumeCallback;
}

DeviceVolumeMonitor::~DeviceVolumeMonitor() {
    link_->detach();
    clear();
}

void DeviceVolumeMonitor::clear() {
    for (auto& kv : entries_) detach(*kv.second);
    entries_.clear();
}

DeviceVolumeMonitor::Entry* DeviceVolumeMonitor::find(const std::wstring& uid) {
    auto it = entries_.find(uid);
    return it == entries_.end() ? nullptr : it->second.get();
}

DeviceVolumeMonitor::Entry& DeviceVolumeMonitor::ensure(const std::wstring& uid) {
    auto it = entries_.find(uid);
    if (it != entries_.end()) return *it->second;
    auto e = std::make_unique<Entry>();
    e->uid = uid;
    Entry& ref = *e;
    entries_[uid] = std::move(e);
    return ref;
}

void DeviceVolumeMonitor::attach(Entry& e) {
    if (e.endpoint) return;
    ComPtr<IMMDevice> device = devices_.device(e.uid);
    if (!device) return;
    if (SUCCEEDED(device->Activate(guids::IID_AudioEndpointVolume, CLSCTX_ALL, nullptr, e.endpoint.putVoid())) &&
        e.endpoint) {
        float minDb = 0.0f, maxDb = 0.0f, incDb = 0.0f;
        UINT channels = 0;
        e.hardwareCapable = SUCCEEDED(e.endpoint->GetChannelCount(&channels)) && channels > 0 &&
                            SUCCEEDED(e.endpoint->GetVolumeRange(&minDb, &maxDb, &incDb)) && maxDb > minDb;
        UINT step = 0, stepCount = 0;
        if (SUCCEEDED(e.endpoint->GetVolumeStepInfo(&step, &stepCount)) && stepCount > 1) {
            e.stepSize = 1.0f / static_cast<float>(stepCount - 1);
        }
        e.callback.attach(new VolumeCallback(link_, e.uid, context_));
        if (FAILED(e.endpoint->RegisterControlChangeNotify(e.callback.get()))) e.callback.reset();
    }
    device->Activate(guids::IID_AudioMeterInformation, CLSCTX_ALL, nullptr, e.meter.putVoid());
}

void DeviceVolumeMonitor::detach(Entry& e) {
    if (e.endpoint && e.callback) e.endpoint->UnregisterControlChangeNotify(e.callback.get());
    e.callback.reset();
    e.endpoint.reset();
    e.meter.reset();
}

void DeviceVolumeMonitor::sync(const std::vector<DeviceRecord>& devices) {
    std::set<std::wstring> wanted;
    for (const auto& rec : devices) {
        wanted.insert(rec.uid);
        Entry& e = ensure(rec.uid);
        if (e.name != rec.name || e.transport != rec.transport) e.ddcChecked = false;
        e.name = rec.name;
        e.transport = rec.transport;
        e.flow = rec.flow;
        attach(e);
    }
    // Detach COM objects of departed devices but keep software-tier state and overrides
    // (they come back with the same endpoint id when re-plugged).
    for (auto& kv : entries_) {
        if (wanted.count(kv.first) == 0) detach(*kv.second);
    }
}

bool DeviceVolumeMonitor::resolveDdc(Entry& e) {
    if (e.flow != FT_FLOW_RENDER) return false;
    if (e.transport != FT_TRANSPORT_HDMI && e.transport != FT_TRANSPORT_DISPLAYPORT) return false;
    if (!e.ddcChecked) {
        // Single-monitor fallback only when this is the only display-audio endpoint.
        int displayEndpoints = 0;
        for (const auto& kv : entries_) {
            const Entry& other = *kv.second;
            if (other.endpoint && other.flow == FT_FLOW_RENDER &&
                (other.transport == FT_TRANSPORT_HDMI || other.transport == FT_TRANSPORT_DISPLAYPORT)) {
                ++displayEndpoints;
            }
        }
        e.ddcMatched = ddc_.matchEndpoint(e.name, displayEndpoints == 1, &e.ddcKey);
        e.ddcChecked = true;
    }
    return e.ddcMatched;
}

void DeviceVolumeMonitor::invalidateDdcMatches() {
    for (auto& kv : entries_) kv.second->ddcChecked = false;
}

int32_t DeviceVolumeMonitor::autoTier(const DeviceRecord& rec) {
    Entry& e = ensure(rec.uid);
    e.name = rec.name;
    e.transport = rec.transport;
    e.flow = rec.flow;
    attach(e);
    if (resolveDdc(e)) return FT_VOLTIER_DDC;
    if (e.hardwareCapable) return FT_VOLTIER_HARDWARE;
    return FT_VOLTIER_SOFTWARE;
}

int32_t DeviceVolumeMonitor::tierOf(Entry& e) {
    if (e.overrideTier == FT_VOLTIER_SOFTWARE) return FT_VOLTIER_SOFTWARE;
    if (e.overrideTier == FT_VOLTIER_DDC && resolveDdc(e)) return FT_VOLTIER_DDC;
    if (e.overrideTier == FT_VOLTIER_HARDWARE && e.hardwareCapable) return FT_VOLTIER_HARDWARE;
    if (resolveDdc(e)) return FT_VOLTIER_DDC;
    if (e.hardwareCapable) return FT_VOLTIER_HARDWARE;
    return FT_VOLTIER_SOFTWARE;
}

int32_t DeviceVolumeMonitor::effectiveTier(const std::wstring& uid) {
    Entry* e = find(uid);
    if (e == nullptr) {
        DeviceRecord rec;
        if (!devices_.describe(uid, rec, false)) return FT_VOLTIER_HARDWARE;
        e = &ensure(uid);
        e->name = rec.name;
        e->transport = rec.transport;
        e->flow = rec.flow;
        attach(*e);
    }
    return tierOf(*e);
}

void DeviceVolumeMonitor::parkEndpointAtFull(Entry& e) {
    if (!e.endpoint) return;
    e.endpoint->SetMasterVolumeLevelScalar(1.0f, &context_);
    e.endpoint->SetMute(FALSE, &context_);
}

FT_RESULT DeviceVolumeMonitor::setTierOverride(const std::wstring& uid, int32_t tier) {
    if (tier < -1 || tier > FT_VOLTIER_SOFTWARE) return FT_E_INVALIDARG;
    effectiveTier(uid);  // materialize the entry
    Entry* e = find(uid);
    if (e == nullptr) return FT_E_NOT_FOUND;
    const int32_t before = tierOf(*e);
    e->overrideTier = tier;
    const int32_t after = tierOf(*e);
    if (after == FT_VOLTIER_SOFTWARE && before != FT_VOLTIER_SOFTWARE) {
        // Carry the current hardware level over so the switch is not a jump, then park the
        // Windows endpoint at 100% (software tier owns attenuation).
        float v = 1.0f;
        BOOL m = FALSE;
        if (e->endpoint && SUCCEEDED(e->endpoint->GetMasterVolumeLevelScalar(&v))) {
            e->endpoint->GetMute(&m);
            e->swVolume = std::min(1.0f, std::max(0.0f, v));
            e->swMuted = m != FALSE;
            e->swSaved = e->swVolume;
        }
        parkEndpointAtFull(*e);
    }
    return FT_OK;
}

FT_RESULT DeviceVolumeMonitor::getVolume(const std::wstring& uid, float* volume01, int32_t* muted) {
    if (volume01 == nullptr || muted == nullptr) return FT_E_INVALIDARG;
    effectiveTier(uid);
    Entry* e = find(uid);
    if (e == nullptr) return FT_E_NOT_FOUND;
    switch (tierOf(*e)) {
        case FT_VOLTIER_SOFTWARE:
            *volume01 = e->swVolume;
            *muted = e->swMuted ? 1 : 0;
            return FT_OK;
        case FT_VOLTIER_DDC: {
            float v = 0.0f;
            bool m = false;
            if (!ddc_.getVolume(e->ddcKey, &v, &m)) return FT_E_FAIL;
            *volume01 = v;
            *muted = m ? 1 : 0;
            return FT_OK;
        }
        default: {
            if (!e->endpoint) return FT_E_NOT_FOUND;
            float v = 0.0f;
            BOOL m = FALSE;
            HRESULT hr = e->endpoint->GetMasterVolumeLevelScalar(&v);
            if (SUCCEEDED(hr)) hr = e->endpoint->GetMute(&m);
            if (FAILED(hr)) return hrToFt(hr);
            // Quantization guard: report the requested value while the device sits on the
            // nearest hardware step to it.
            const float tolerance = std::max(e->stepSize, 0.005f) + 1e-4f;
            if (e->hasRequest && std::fabs(v - e->lastRequested) <= tolerance) v = e->lastRequested;
            *volume01 = v;
            *muted = m != FALSE ? 1 : 0;
            return FT_OK;
        }
    }
}

FT_RESULT DeviceVolumeMonitor::setVolume(const std::wstring& uid, float volume01) {
    if (!std::isfinite(volume01)) return FT_E_INVALIDARG;
    volume01 = std::min(1.0f, std::max(0.0f, volume01));
    effectiveTier(uid);
    Entry* e = find(uid);
    if (e == nullptr) return FT_E_NOT_FOUND;
    switch (tierOf(*e)) {
        case FT_VOLTIER_SOFTWARE:
            if (e->swMuted) {
                e->swSaved = volume01;
            } else {
                e->swVolume = volume01;
            }
            return FT_OK;
        case FT_VOLTIER_DDC: return ddc_.setVolume(e->ddcKey, volume01) ? FT_OK : FT_E_FAIL;
        default: {
            if (!e->endpoint) return FT_E_NOT_FOUND;
            // Identity mapping: the endpoint scalar is already audio-tapered by Windows.
            const HRESULT hr = e->endpoint->SetMasterVolumeLevelScalar(volume01, &context_);
            if (FAILED(hr)) return hrToFt(hr);
            e->hasRequest = true;
            e->lastRequested = volume01;
            return FT_OK;
        }
    }
}

FT_RESULT DeviceVolumeMonitor::setMute(const std::wstring& uid, bool muted) {
    effectiveTier(uid);
    Entry* e = find(uid);
    if (e == nullptr) return FT_E_NOT_FOUND;
    switch (tierOf(*e)) {
        case FT_VOLTIER_SOFTWARE:
            if (muted && !e->swMuted) {
                e->swSaved = e->swVolume;
                e->swMuted = true;
            } else if (!muted && e->swMuted) {
                e->swMuted = false;
                e->swVolume = e->swSaved;
            }
            return FT_OK;
        case FT_VOLTIER_DDC: return ddc_.setMute(e->ddcKey, muted) ? FT_OK : FT_E_FAIL;
        default:
            if (!e->endpoint) return FT_E_NOT_FOUND;
            return hrToFt(e->endpoint->SetMute(muted ? TRUE : FALSE, &context_));
    }
}

float DeviceVolumeMonitor::softwareGain(const std::wstring& uid) {
    Entry* e = find(uid);
    if (e == nullptr || tierOf(*e) != FT_VOLTIER_SOFTWARE) return 1.0f;
    if (e->swMuted) return 0.0f;
    return static_cast<float>(dsp::VolumeMapping::sliderToGain(e->swVolume));
}

float DeviceVolumeMonitor::loudnessVolume(const std::wstring& uid) {
    float v = 1.0f;
    int32_t m = 0;
    if (getVolume(uid, &v, &m) != FT_OK) return 1.0f;
    return m != 0 ? 0.0f : v;
}

void DeviceVolumeMonitor::noteExternalChange(const std::wstring& uid) {
    Entry* e = find(uid);
    if (e != nullptr) e->hasRequest = false;
}

float DeviceVolumeMonitor::peak(const std::wstring& uid) {
    Entry* e = find(uid);
    if (e == nullptr || !e->meter) return 0.0f;
    float p = 0.0f;
    if (FAILED(e->meter->GetPeakValue(&p)) || !std::isfinite(p)) return 0.0f;
    return std::min(1.0f, std::max(0.0f, p));
}

}  // namespace wasapi
}  // namespace ft
