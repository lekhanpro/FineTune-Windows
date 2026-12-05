// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
/*
 * FineTuneSinkSetup - EndpointProbe.cpp
 * Reference implementation of the endpoint-detection rule in SinkDetection.md:
 *   an active render endpoint is the FineTune Audio Sink when
 *     (a) PKEY_Device_FriendlyName contains "FineTune Audio Sink" (case-insensitive), OR
 *     (b) the instance ID of the PnP devnode that owns the endpoint's KS
 *         topology filter contains "ROOT\FINETUNEVIRTUALSINK" (case-insensitive).
 */
#include "SinkSetup.h"

#include <objbase.h>
#include <mmdeviceapi.h>
#include <devicetopology.h>

#include <algorithm>
#include <cwctype>

namespace ftsetup
{
    namespace
    {
        /*
         * PKEY_Device_FriendlyName ({a45c254e-df1c-4efd-8020-67d146a850e0}, 14),
         * defined locally so this TU does not depend on the INITGUID /
         * <propkeydef.h> include-order trick (and does not instantiate every
         * GUID in <windows.h>/<objbase.h>). IIDs/CLSIDs below use __uuidof.
         */
        const PROPERTYKEY kPkeyDeviceFriendlyName = {
            { 0xa45c254e, 0xdf1c, 0x4efd, { 0x80, 0x20, 0x67, 0xd1, 0x46, 0xa8, 0x50, 0xe0 } }, 14
        };

        template <typename T>
        class ComRef
        {
        public:
            ComRef() = default;
            ~ComRef() { reset(); }
            ComRef(const ComRef&) = delete;
            ComRef& operator=(const ComRef&) = delete;
            T** put() { reset(); return &m_p; }
            void** put_void() { reset(); return reinterpret_cast<void**>(&m_p); }
            T* operator->() const { return m_p; }
            T* get() const { return m_p; }
            explicit operator bool() const { return m_p != nullptr; }
            void reset()
            {
                if (m_p != nullptr)
                {
                    m_p->Release();
                    m_p = nullptr;
                }
            }
        private:
            T* m_p = nullptr;
        };

        class ComApartment
        {
        public:
            ComApartment() : m_hr(CoInitializeEx(nullptr, COINIT_MULTITHREADED)) {}
            ~ComApartment()
            {
                if (SUCCEEDED(m_hr))
                {
                    CoUninitialize();
                }
            }
            /* RPC_E_CHANGED_MODE means COM is already initialised (STA) - usable. */
            bool usable() const { return SUCCEEDED(m_hr) || m_hr == RPC_E_CHANGED_MODE; }
        private:
            HRESULT m_hr;
        };

        std::wstring ReadStringProperty(IPropertyStore* store, const PROPERTYKEY& key)
        {
            PROPVARIANT value;
            PropVariantInit(&value);
            std::wstring result;
            if (SUCCEEDED(store->GetValue(key, &value)) && value.vt == VT_LPWSTR && value.pwszVal != nullptr)
            {
                result = value.pwszVal;
            }
            PropVariantClear(&value);
            return result;
        }

        /* Device-topology IDs embed the KS device-interface path, in which the
           instance ID separators appear as '#' (".../root#finetunevirtualsink#0000#{guid}/...").
           Replacing '#' with a backslash makes the instance-ID token match. */
        std::wstring NormaliseDeviceId(const std::wstring& id)
        {
            std::wstring normalised(id);
            std::replace(normalised.begin(), normalised.end(), L'#', static_cast<wchar_t>(0x5C) /* backslash */);
            return normalised;
        }

        /* Rule (b): walk endpoint -> connector -> connected KS topology filter id. */
        bool OwnerInstanceMatches(IMMDevice* device)
        {
            ComRef<IDeviceTopology> topology;
            if (FAILED(device->Activate(__uuidof(IDeviceTopology), CLSCTX_ALL, nullptr, topology.put_void())) ||
                !topology)
            {
                return false;
            }

            UINT connectorCount = 0;
            if (FAILED(topology->GetConnectorCount(&connectorCount)) || connectorCount == 0)
            {
                return false;
            }

            ComRef<IConnector> connector;
            if (FAILED(topology->GetConnector(0, connector.put())) || !connector)
            {
                return false;
            }

            LPWSTR connectedId = nullptr;
            if (FAILED(connector->GetDeviceIdConnectedTo(&connectedId)) || connectedId == nullptr)
            {
                return false;
            }
            const bool match = ContainsNoCase(NormaliseDeviceId(connectedId), kInstanceIdToken);
            CoTaskMemFree(connectedId);
            return match;
        }
    } /* namespace */

    bool FindActiveSinkEndpoint(SinkEndpoint* endpoint)
    {
        ComApartment apartment;
        if (!apartment.usable())
        {
            return false;
        }

        ComRef<IMMDeviceEnumerator> enumerator;
        if (FAILED(CoCreateInstance(__uuidof(MMDeviceEnumerator), nullptr, CLSCTX_ALL,
                                    __uuidof(IMMDeviceEnumerator), enumerator.put_void())) ||
            !enumerator)
        {
            return false;
        }

        ComRef<IMMDeviceCollection> collection;
        if (FAILED(enumerator->EnumAudioEndpoints(eRender, DEVICE_STATE_ACTIVE, collection.put())) || !collection)
        {
            return false;
        }

        UINT count = 0;
        if (FAILED(collection->GetCount(&count)))
        {
            return false;
        }

        for (UINT i = 0; i < count; ++i)
        {
            ComRef<IMMDevice> device;
            if (FAILED(collection->Item(i, device.put())) || !device)
            {
                continue;
            }

            ComRef<IPropertyStore> store;
            std::wstring friendlyName;
            if (SUCCEEDED(device->OpenPropertyStore(STGM_READ, store.put())) && store)
            {
                friendlyName = ReadStringProperty(store.get(), kPkeyDeviceFriendlyName);
            }

            const bool match = ContainsNoCase(friendlyName, kEndpointNameToken) || OwnerInstanceMatches(device.get());
            if (!match)
            {
                continue;
            }

            if (endpoint != nullptr)
            {
                LPWSTR id = nullptr;
                if (SUCCEEDED(device->GetId(&id)) && id != nullptr)
                {
                    endpoint->endpointId = id;
                    CoTaskMemFree(id);
                }
                endpoint->friendlyName = friendlyName;
            }
            return true;
        }
        return false;
    }
}
