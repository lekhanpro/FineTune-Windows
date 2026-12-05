// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
/*
 * FineTuneSinkSetup - SinkSetup.cpp
 * Install / uninstall / enumerate the FineTune Audio Sink root device.
 */
#include "SinkSetup.h"
#include "ExitCodes.h"

#include <setupapi.h>
#include <newdev.h>
#include <cfgmgr32.h>

#include <algorithm>
#include <cwchar>
#include <cwctype>

namespace ftsetup
{
    const wchar_t kHardwareId[]        = L"ROOT\\FineTuneVirtualSink";
    const wchar_t kRootDeviceName[]    = L"FineTuneVirtualSink";
    const wchar_t kInfFileName[]       = L"FineTuneVirtualSink.inf";
    const wchar_t kCatalogFileName[]   = L"FineTuneVirtualSink.cat";
    const wchar_t kEndpointNameToken[] = L"FineTune Audio Sink";
    const wchar_t kInstanceIdToken[]   = L"ROOT\\FINETUNEVIRTUALSINK";

    namespace
    {
        /* RAII wrappers ---------------------------------------------------- */
        class DevInfoSet
        {
        public:
            explicit DevInfoSet(HDEVINFO h) : m_h(h) {}
            ~DevInfoSet()
            {
                if (m_h != INVALID_HANDLE_VALUE)
                {
                    SetupDiDestroyDeviceInfoList(m_h);
                }
            }
            DevInfoSet(const DevInfoSet&) = delete;
            DevInfoSet& operator=(const DevInfoSet&) = delete;
            HDEVINFO get() const { return m_h; }
            bool valid() const { return m_h != INVALID_HANDLE_VALUE; }
            void reset(HDEVINFO h)
            {
                if (m_h != INVALID_HANDLE_VALUE)
                {
                    SetupDiDestroyDeviceInfoList(m_h);
                }
                m_h = h;
            }
        private:
            HDEVINFO m_h;
        };

        class RegKey
        {
        public:
            explicit RegKey(HKEY h) : m_h(h) {}
            ~RegKey()
            {
                if (m_h != nullptr && m_h != INVALID_HANDLE_VALUE)
                {
                    RegCloseKey(m_h);
                }
            }
            RegKey(const RegKey&) = delete;
            RegKey& operator=(const RegKey&) = delete;
            HKEY get() const { return m_h; }
            bool valid() const { return m_h != nullptr && m_h != INVALID_HANDLE_VALUE; }
        private:
            HKEY m_h;
        };

        class InfFile
        {
        public:
            explicit InfFile(HINF h) : m_h(h) {}
            ~InfFile()
            {
                if (m_h != INVALID_HANDLE_VALUE)
                {
                    SetupCloseInfFile(m_h);
                }
            }
            InfFile(const InfFile&) = delete;
            InfFile& operator=(const InfFile&) = delete;
            HINF get() const { return m_h; }
            bool valid() const { return m_h != INVALID_HANDLE_VALUE; }
        private:
            HINF m_h;
        };

        /* Reads a REG_MULTI_SZ / REG_SZ device registry property. */
        bool GetDeviceStringProperty(HDEVINFO set, SP_DEVINFO_DATA* data, DWORD property,
                                     std::vector<wchar_t>* out)
        {
            DWORD type = 0;
            DWORD required = 0;
            out->assign(256, L'\0');
            for (int attempt = 0; attempt < 3; ++attempt)
            {
                if (SetupDiGetDeviceRegistryPropertyW(set, data, property, &type,
                                                      reinterpret_cast<PBYTE>(out->data()),
                                                      static_cast<DWORD>(out->size() * sizeof(wchar_t)),
                                                      &required))
                {
                    if (type != REG_MULTI_SZ && type != REG_SZ)
                    {
                        return false;
                    }
                    /* Guarantee double termination for multi-sz walking. */
                    out->push_back(L'\0');
                    out->push_back(L'\0');
                    return true;
                }
                if (GetLastError() != ERROR_INSUFFICIENT_BUFFER)
                {
                    return false;
                }
                out->assign(required / sizeof(wchar_t) + 2, L'\0');
            }
            return false;
        }

        bool HasSinkHardwareId(HDEVINFO set, SP_DEVINFO_DATA* data)
        {
            std::vector<wchar_t> ids;
            if (!GetDeviceStringProperty(set, data, SPDRP_HARDWAREID, &ids))
            {
                return false;
            }
            for (const wchar_t* p = ids.data(); *p != L'\0'; p += wcslen(p) + 1)
            {
                if (_wcsicmp(p, kHardwareId) == 0)
                {
                    return true;
                }
            }
            return false;
        }

        std::wstring GetInstanceId(HDEVINFO set, SP_DEVINFO_DATA* data)
        {
            wchar_t buffer[MAX_DEVICE_ID_LEN + 1] = {};
            DWORD required = 0;
            if (SetupDiGetDeviceInstanceIdW(set, data, buffer, MAX_DEVICE_ID_LEN + 1, &required))
            {
                return buffer;
            }
            return std::wstring();
        }

        std::wstring GetDriverInfName(HDEVINFO set, SP_DEVINFO_DATA* data)
        {
            HKEY raw = SetupDiOpenDevRegKey(set, data, DICS_FLAG_GLOBAL, 0, DIREG_DRV, KEY_READ);
            RegKey key(raw);
            if (!key.valid())
            {
                return std::wstring();
            }
            wchar_t value[MAX_PATH] = {};
            DWORD type = 0;
            DWORD size = sizeof(value) - sizeof(wchar_t);
            if (RegQueryValueExW(key.get(), L"InfPath", nullptr, &type,
                                 reinterpret_cast<LPBYTE>(value), &size) != ERROR_SUCCESS ||
                type != REG_SZ)
            {
                return std::wstring();
            }
            value[MAX_PATH - 1] = L'\0';
            return value;
        }

        void FillStatus(SP_DEVINFO_DATA* data, SinkDevice* device)
        {
            ULONG status = 0;
            ULONG problem = 0;
            const CONFIGRET cr = CM_Get_DevNode_Status(&status, &problem, data->DevInst, 0);
            device->present = (cr == CR_SUCCESS);
            device->started = device->present && (status & DN_STARTED) != 0;
            device->problemCode = (device->present && (status & DN_HAS_PROBLEM) != 0) ? problem : 0;
        }

        std::wstring FullPath(const std::wstring& path)
        {
            const DWORD needed = GetFullPathNameW(path.c_str(), 0, nullptr, nullptr);
            if (needed == 0)
            {
                return path;
            }
            std::wstring full(needed, L'\0');
            const DWORD written = GetFullPathNameW(path.c_str(), needed, &full[0], nullptr);
            if (written == 0 || written >= needed)
            {
                return path;
            }
            full.resize(written);
            return full;
        }

        bool FileExists(const std::wstring& path)
        {
            const DWORD attributes = GetFileAttributesW(path.c_str());
            return attributes != INVALID_FILE_ATTRIBUTES && (attributes & FILE_ATTRIBUTE_DIRECTORY) == 0;
        }

        /* Removes one devnode: DiUninstallDevice (also removes children), with
           DIF_REMOVE as fallback. */
        bool RemoveDevnode(HDEVINFO set, SP_DEVINFO_DATA* data, bool* reboot, DWORD* error)
        {
            BOOL needReboot = FALSE;
            if (DiUninstallDevice(nullptr, set, data, 0, &needReboot))
            {
                if (needReboot)
                {
                    *reboot = true;
                }
                return true;
            }
            *error = GetLastError();
            if (SetupDiCallClassInstaller(DIF_REMOVE, set, data))
            {
                SP_DEVINSTALL_PARAMS_W params = {};
                params.cbSize = sizeof(params);
                if (SetupDiGetDeviceInstallParamsW(set, data, &params) &&
                    (params.Flags & (DI_NEEDREBOOT | DI_NEEDRESTART)) != 0)
                {
                    *reboot = true;
                }
                *error = ERROR_SUCCESS;
                return true;
            }
            *error = GetLastError();
            return false;
        }
    } /* namespace */

    std::wstring FormatHex32(DWORD value)
    {
        static const wchar_t kDigits[] = L"0123456789ABCDEF";
        std::wstring text(L"0x00000000");
        for (int i = 0; i < 8; ++i)
        {
            text[9 - i] = kDigits[(value >> (i * 4)) & 0xF];
        }
        return text;
    }

    bool ContainsNoCase(const std::wstring& haystack, const wchar_t* needle)
    {
        if (needle == nullptr || *needle == L'\0')
        {
            return true;
        }
        std::wstring h(haystack);
        std::wstring n(needle);
        std::transform(h.begin(), h.end(), h.begin(), [](wchar_t c) { return static_cast<wchar_t>(towupper(c)); });
        std::transform(n.begin(), n.end(), n.begin(), [](wchar_t c) { return static_cast<wchar_t>(towupper(c)); });
        return h.find(n) != std::wstring::npos;
    }

    std::wstring FormatWin32Error(DWORD error)
    {
        wchar_t* text = nullptr;
        const DWORD length = FormatMessageW(FORMAT_MESSAGE_ALLOCATE_BUFFER | FORMAT_MESSAGE_FROM_SYSTEM |
                                                FORMAT_MESSAGE_IGNORE_INSERTS,
                                            nullptr, error, 0, reinterpret_cast<LPWSTR>(&text), 0, nullptr);
        std::wstring result = FormatHex32(error);
        if (length != 0 && text != nullptr)
        {
            std::wstring message(text, length);
            while (!message.empty() && (message.back() == L'\r' || message.back() == L'\n' || message.back() == L' '))
            {
                message.pop_back();
            }
            result += L" (" + message + L")";
        }
        if (text != nullptr)
        {
            LocalFree(text);
        }
        return result;
    }

    bool IsProcessElevated()
    {
        SID_IDENTIFIER_AUTHORITY ntAuthority = SECURITY_NT_AUTHORITY;
        PSID administrators = nullptr;
        if (!AllocateAndInitializeSid(&ntAuthority, 2, SECURITY_BUILTIN_DOMAIN_RID, DOMAIN_ALIAS_RID_ADMINS,
                                      0, 0, 0, 0, 0, 0, &administrators))
        {
            return false;
        }
        BOOL member = FALSE;
        if (!CheckTokenMembership(nullptr, administrators, &member))
        {
            member = FALSE;
        }
        FreeSid(administrators);
        return member != FALSE;
    }

    bool IsWow64()
    {
        BOOL wow64 = FALSE;
        if (!IsWow64Process(GetCurrentProcess(), &wow64))
        {
            return false;
        }
        return wow64 != FALSE;
    }

    std::vector<SinkDevice> FindSinkDevices(DWORD* win32Error)
    {
        std::vector<SinkDevice> result;
        if (win32Error != nullptr)
        {
            *win32Error = ERROR_SUCCESS;
        }

        /* Root-enumerated devices of every class, present or not. */
        DevInfoSet set(SetupDiGetClassDevsW(nullptr, L"ROOT", nullptr, DIGCF_ALLCLASSES));
        if (!set.valid())
        {
            if (win32Error != nullptr)
            {
                *win32Error = GetLastError();
            }
            return result;
        }

        SP_DEVINFO_DATA data = {};
        data.cbSize = sizeof(data);
        for (DWORD index = 0; SetupDiEnumDeviceInfo(set.get(), index, &data); ++index)
        {
            if (!HasSinkHardwareId(set.get(), &data))
            {
                continue;
            }
            SinkDevice device;
            device.instanceId = GetInstanceId(set.get(), &data);
            device.driverInf = GetDriverInfName(set.get(), &data);
            FillStatus(&data, &device);
            result.push_back(device);
        }
        return result;
    }

    std::vector<std::wstring> FindSinkDriverPackages()
    {
        std::vector<std::wstring> packages;

        wchar_t windowsDir[MAX_PATH] = {};
        const UINT length = GetWindowsDirectoryW(windowsDir, MAX_PATH);
        if (length == 0 || length >= MAX_PATH)
        {
            return packages;
        }
        const std::wstring infDir = std::wstring(windowsDir) + L"\\INF\\";

        WIN32_FIND_DATAW find = {};
        HANDLE search = FindFirstFileW((infDir + L"oem*.inf").c_str(), &find);
        if (search == INVALID_HANDLE_VALUE)
        {
            return packages;
        }
        do
        {
            if ((find.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) != 0)
            {
                continue;
            }
            const std::wstring path = infDir + find.cFileName;
            InfFile inf(SetupOpenInfFileW(path.c_str(), nullptr, INF_STYLE_WIN4, nullptr));
            if (!inf.valid())
            {
                continue;
            }

            bool ours = false;
            /* Plain and architecture-decorated CatalogFile keys. */
            static const wchar_t* const kCatalogKeys[] = {
                L"CatalogFile", L"CatalogFile.NT", L"CatalogFile.NTamd64", L"CatalogFile.NTarm64"
            };
            for (const wchar_t* key : kCatalogKeys)
            {
                INFCONTEXT context = {};
                if (!SetupFindFirstLineW(inf.get(), L"Version", key, &context))
                {
                    continue;
                }
                wchar_t catalog[MAX_PATH] = {};
                if (SetupGetStringFieldW(&context, 1, catalog, MAX_PATH, nullptr) &&
                    _wcsicmp(catalog, kCatalogFileName) == 0)
                {
                    ours = true;
                    break;
                }
            }
            if (ours)
            {
                packages.push_back(find.cFileName);
            }
        } while (FindNextFileW(search, &find));
        FindClose(search);
        return packages;
    }

    OperationResult Install(const std::wstring& infPathIn)
    {
        OperationResult result;

        if (IsWow64())
        {
            result.exitCode = FT_SETUP_E_WOW64;
            result.message = L"A 32-bit setup helper cannot install drivers on 64-bit Windows; use the x64/ARM64 build.";
            return result;
        }
        if (!IsProcessElevated())
        {
            result.exitCode = FT_SETUP_E_NOT_ELEVATED;
            result.message = L"Administrator rights are required to install the FineTune Audio Sink.";
            return result;
        }

        const std::wstring infPath = FullPath(infPathIn);
        if (!FileExists(infPath))
        {
            result.exitCode = FT_SETUP_E_INF_NOT_FOUND;
            result.win32Error = ERROR_FILE_NOT_FOUND;
            result.message = L"INF not found: " + infPath;
            return result;
        }

        GUID classGuid = {};
        wchar_t className[MAX_CLASS_NAME_LEN] = {};
        if (!SetupDiGetINFClassW(infPath.c_str(), &classGuid, className, MAX_CLASS_NAME_LEN, nullptr))
        {
            result.exitCode = FT_SETUP_E_INF_INVALID;
            result.win32Error = GetLastError();
            result.message = L"Cannot read the class of " + infPath + L": " + FormatWin32Error(result.win32Error);
            return result;
        }
        if (_wcsicmp(className, L"MEDIA") != 0)
        {
            result.exitCode = FT_SETUP_E_INF_INVALID;
            result.win32Error = ERROR_INVALID_CLASS;
            result.message = L"Unexpected device class '" + std::wstring(className) + L"' in " + infPath +
                             L" (expected MEDIA); is this the FineTune Audio Sink INF?";
            return result;
        }

        DWORD enumError = ERROR_SUCCESS;
        const std::vector<SinkDevice> existing = FindSinkDevices(&enumError);
        if (enumError != ERROR_SUCCESS)
        {
            /* Refuse to guess: creating a second devnode would duplicate the endpoint. */
            result.exitCode = FT_SETUP_E_UNEXPECTED;
            result.win32Error = enumError;
            result.message = L"Enumerating root devices failed: " + FormatWin32Error(enumError);
            return result;
        }

        /*
         * Create the ROOT devnode only when no *present* one exists (re-install =
         * driver update). UpdateDriverForPlugAndPlayDevices only touches present
         * devnodes, so a leftover phantom (registered but not present) must not
         * stop us from creating a live one - otherwise the update fails with
         * ERROR_NO_SUCH_DEVINST.
         */
        const bool anyPresent = std::any_of(existing.begin(), existing.end(),
                                            [](const SinkDevice& d) { return d.present; });

        DevInfoSet createdSet(INVALID_HANDLE_VALUE);
        SP_DEVINFO_DATA createdData = {};
        createdData.cbSize = sizeof(createdData);
        bool created = false;

        if (!anyPresent)
        {
            createdSet.reset(SetupDiCreateDeviceInfoList(&classGuid, nullptr));
            if (!createdSet.valid())
            {
                result.exitCode = FT_SETUP_E_DEVNODE;
                result.win32Error = GetLastError();
                result.message = L"SetupDiCreateDeviceInfoList failed: " + FormatWin32Error(result.win32Error);
                return result;
            }

            if (!SetupDiCreateDeviceInfoW(createdSet.get(), kRootDeviceName, &classGuid, nullptr, nullptr,
                                          DICD_GENERATE_ID, &createdData))
            {
                result.exitCode = FT_SETUP_E_DEVNODE;
                result.win32Error = GetLastError();
                result.message = L"SetupDiCreateDeviceInfo failed: " + FormatWin32Error(result.win32Error);
                return result;
            }

            /* REG_MULTI_SZ: "ROOT\FineTuneVirtualSink\0\0" */
            std::wstring hardwareIds(kHardwareId);
            hardwareIds.push_back(L'\0');
            hardwareIds.push_back(L'\0');
            if (!SetupDiSetDeviceRegistryPropertyW(createdSet.get(), &createdData, SPDRP_HARDWAREID,
                                                   reinterpret_cast<const BYTE*>(hardwareIds.data()),
                                                   static_cast<DWORD>(hardwareIds.size() * sizeof(wchar_t))))
            {
                result.exitCode = FT_SETUP_E_DEVNODE;
                result.win32Error = GetLastError();
                result.message = L"Setting the hardware ID failed: " + FormatWin32Error(result.win32Error);
                return result;
            }

            if (!SetupDiCallClassInstaller(DIF_REGISTERDEVICE, createdSet.get(), &createdData))
            {
                result.exitCode = FT_SETUP_E_DEVNODE;
                result.win32Error = GetLastError();
                result.message = L"DIF_REGISTERDEVICE failed: " + FormatWin32Error(result.win32Error);
                return result;
            }

            created = true;
        }

        BOOL reboot = FALSE;
        if (!UpdateDriverForPlugAndPlayDevicesW(nullptr, kHardwareId, infPath.c_str(), INSTALLFLAG_FORCE, &reboot))
        {
            result.exitCode = FT_SETUP_E_DRIVER_INSTALL;
            result.win32Error = GetLastError();
            result.message = L"UpdateDriverForPlugAndPlayDevices failed: " + FormatWin32Error(result.win32Error);
            if (result.win32Error == ERROR_FILE_NOT_FOUND || result.win32Error == ERROR_PATH_NOT_FOUND)
            {
                result.message += L" - make sure FineTuneVirtualSink.sys and .cat sit next to the INF.";
            }
            else
            {
                result.message += L" - if the package is test-signed, enable test signing "
                                  L"(bcdedit /set testsigning on) and reboot.";
            }

            if (created)
            {
                bool ignoredReboot = false;
                DWORD ignoredError = ERROR_SUCCESS;
                RemoveDevnode(createdSet.get(), &createdData, &ignoredReboot, &ignoredError);
            }
            return result;
        }

        result.rebootRequired = (reboot != FALSE);
        result.exitCode = result.rebootRequired ? FT_SETUP_OK_REBOOT_REQUIRED : FT_SETUP_OK;
        result.message = created ? L"FineTune Audio Sink installed." : L"FineTune Audio Sink driver updated.";
        if (result.rebootRequired)
        {
            result.message += L" A reboot is required to finish.";
        }
        return result;
    }

    OperationResult Uninstall()
    {
        OperationResult result;

        if (IsWow64())
        {
            result.exitCode = FT_SETUP_E_WOW64;
            result.message = L"A 32-bit setup helper cannot uninstall drivers on 64-bit Windows; use the x64/ARM64 build.";
            return result;
        }
        if (!IsProcessElevated())
        {
            result.exitCode = FT_SETUP_E_NOT_ELEVATED;
            result.message = L"Administrator rights are required to uninstall the FineTune Audio Sink.";
            return result;
        }

        std::vector<std::wstring> packages;
        bool reboot = false;
        bool failed = false;
        DWORD firstError = ERROR_SUCCESS;
        size_t removedDevices = 0;

        /* 1. Remove every ROOT\FineTuneVirtualSink devnode. */
        {
            DevInfoSet set(SetupDiGetClassDevsW(nullptr, L"ROOT", nullptr, DIGCF_ALLCLASSES));
            if (!set.valid())
            {
                result.exitCode = FT_SETUP_E_UNINSTALL;
                result.win32Error = GetLastError();
                result.message = L"SetupDiGetClassDevs failed: " + FormatWin32Error(result.win32Error);
                return result;
            }

            /* Collect first, remove afterwards: never mutate devnodes while
               SetupDiEnumDeviceInfo is still walking the set by index. */
            std::vector<SP_DEVINFO_DATA> matches;
            SP_DEVINFO_DATA enumData = {};
            enumData.cbSize = sizeof(enumData);
            for (DWORD index = 0; SetupDiEnumDeviceInfo(set.get(), index, &enumData); ++index)
            {
                if (HasSinkHardwareId(set.get(), &enumData))
                {
                    matches.push_back(enumData);
                }
            }

            for (SP_DEVINFO_DATA& data : matches)
            {
                const std::wstring inf = GetDriverInfName(set.get(), &data);
                if (!inf.empty() &&
                    std::find_if(packages.begin(), packages.end(),
                                 [&inf](const std::wstring& p) { return _wcsicmp(p.c_str(), inf.c_str()) == 0; }) ==
                        packages.end())
                {
                    packages.push_back(inf);
                }

                DWORD error = ERROR_SUCCESS;
                if (RemoveDevnode(set.get(), &data, &reboot, &error))
                {
                    ++removedDevices;
                }
                else
                {
                    failed = true;
                    if (firstError == ERROR_SUCCESS)
                    {
                        firstError = error;
                    }
                }
            }
        }

        /* 2. Collect stale packages (devnode already gone, package still staged). */
        for (const std::wstring& staged : FindSinkDriverPackages())
        {
            if (std::find_if(packages.begin(), packages.end(),
                             [&staged](const std::wstring& p) { return _wcsicmp(p.c_str(), staged.c_str()) == 0; }) ==
                packages.end())
            {
                packages.push_back(staged);
            }
        }

        /* 3. Remove the driver packages from the driver store. */
        size_t removedPackages = 0;
        for (const std::wstring& package : packages)
        {
            if (SetupUninstallOEMInfW(package.c_str(), SUOI_FORCEDELETE, nullptr))
            {
                ++removedPackages;
            }
            else
            {
                const DWORD error = GetLastError();
                if (error != ERROR_FILE_NOT_FOUND)
                {
                    failed = true;
                    if (firstError == ERROR_SUCCESS)
                    {
                        firstError = error;
                    }
                }
            }
        }

        result.rebootRequired = reboot;
        if (failed)
        {
            result.exitCode = FT_SETUP_E_UNINSTALL;
            result.win32Error = firstError;
            result.message = L"Uninstall incomplete: " + FormatWin32Error(firstError);
            return result;
        }

        result.message = L"Removed " + std::to_wstring(removedDevices) + L" device(s) and " +
                         std::to_wstring(removedPackages) + L" driver package(s).";
        if (removedDevices == 0 && removedPackages == 0)
        {
            result.message = L"FineTune Audio Sink was not installed; nothing to remove.";
        }
        result.exitCode = reboot ? FT_SETUP_OK_REBOOT_REQUIRED : FT_SETUP_OK;
        return result;
    }
}
