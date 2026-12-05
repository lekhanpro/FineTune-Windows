// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
/*
 * FineTuneSinkSetup - command-line installer for the FineTune Audio Sink.
 *
 *   FineTuneSinkSetup install   [--inf <path>] [--wait <ms>]
 *   FineTuneSinkSetup uninstall
 *   FineTuneSinkSetup status
 *
 * Output is "key=value" lines on stdout (machine-readable) plus a human
 * readable "message=" line. Exit codes: see ExitCodes.h / README.md.
 *
 */
#include "SinkSetup.h"
#include "ExitCodes.h"

#include <cstdio>
#include <cwchar>
#include <cstdlib>
#include <string>

namespace
{
    void PrintUsage()
    {
        fwprintf(stderr,
                 L"FineTune Audio Sink setup helper\n"
                 L"\n"
                 L"Usage:\n"
                 L"  FineTuneSinkSetup install   [--inf <path>] [--wait <ms>]\n"
                 L"      Creates ROOT\\FineTuneVirtualSink (if missing) and installs the driver.\n"
                 L"      --inf   path to FineTuneVirtualSink.inf (default: next to this exe)\n"
                 L"      --wait  wait up to <ms> for the audio endpoint to appear (default 8000, 0 = no wait)\n"
                 L"  FineTuneSinkSetup uninstall\n"
                 L"      Removes the device node(s) and the driver package(s) from the driver store.\n"
                 L"  FineTuneSinkSetup status\n"
                 L"      Reports installation / endpoint state.\n"
                 L"\n"
                 L"Exit codes: 0 ok, 1 usage, 2 not elevated, 3 INF not found, 4 devnode error,\n"
                 L"            5 driver install error, 6 uninstall error, 7 not installed,\n"
                 L"            8 installed but not running, 9 WOW64, 10 no endpoint, 11 bad INF,\n"
                 L"            12 unexpected, 3010 ok but reboot required.\n");
    }

    std::wstring DefaultInfPath()
    {
        wchar_t module[MAX_PATH] = {};
        const DWORD length = GetModuleFileNameW(nullptr, module, MAX_PATH);
        if (length == 0 || length >= MAX_PATH)
        {
            return ftsetup::kInfFileName;
        }
        std::wstring path(module, length);
        const size_t slash = path.find_last_of(L"\\/");
        if (slash == std::wstring::npos)
        {
            return ftsetup::kInfFileName;
        }
        return path.substr(0, slash + 1) + ftsetup::kInfFileName;
    }

    void PrintKeyValue(const wchar_t* key, const std::wstring& value)
    {
        wprintf(L"%ls=%ls\n", key, value.c_str());
    }

    void PrintResult(const ftsetup::OperationResult& result)
    {
        PrintKeyValue(L"exitCode", std::to_wstring(result.exitCode));
        PrintKeyValue(L"win32Error", ftsetup::FormatHex32(result.win32Error));
        PrintKeyValue(L"rebootRequired", result.rebootRequired ? L"true" : L"false");
        PrintKeyValue(L"message", result.message);
    }

    bool WaitForEndpoint(DWORD timeoutMs, ftsetup::SinkEndpoint* endpoint)
    {
        const ULONGLONG start = GetTickCount64();
        for (;;)
        {
            if (ftsetup::FindActiveSinkEndpoint(endpoint))
            {
                return true;
            }
            if (GetTickCount64() - start >= timeoutMs)
            {
                return false;
            }
            Sleep(250);
        }
    }

    int RunStatus()
    {
        DWORD error = ERROR_SUCCESS;
        const std::vector<ftsetup::SinkDevice> devices = ftsetup::FindSinkDevices(&error);
        if (error != ERROR_SUCCESS)
        {
            PrintKeyValue(L"state", L"error");
            PrintKeyValue(L"message", L"Device enumeration failed: " + ftsetup::FormatWin32Error(error));
            return FT_SETUP_E_UNEXPECTED;
        }
        if (devices.empty())
        {
            PrintKeyValue(L"state", L"not-installed");
            PrintKeyValue(L"message", L"FineTune Audio Sink is not installed.");
            return FT_SETUP_NOT_INSTALLED;
        }

        /* Prefer a started node if several exist. */
        const ftsetup::SinkDevice* chosen = &devices.front();
        for (const ftsetup::SinkDevice& device : devices)
        {
            if (device.started)
            {
                chosen = &device;
                break;
            }
        }

        PrintKeyValue(L"instanceId", chosen->instanceId);
        PrintKeyValue(L"driverInf", chosen->driverInf);
        PrintKeyValue(L"present", chosen->present ? L"true" : L"false");
        PrintKeyValue(L"started", chosen->started ? L"true" : L"false");
        PrintKeyValue(L"problemCode", std::to_wstring(chosen->problemCode));
        PrintKeyValue(L"deviceCount", std::to_wstring(devices.size()));

        if (!chosen->started)
        {
            PrintKeyValue(L"state", L"stopped");
            std::wstring message = L"Device node exists but the driver is not running";
            if (chosen->problemCode == 52)
            {
                message += L" (CM_PROB_UNSIGNED_DRIVER: enable test signing or install a signed package)";
            }
            else if (chosen->problemCode == 28)
            {
                message += L" (CM_PROB_FAILED_INSTALL: no driver installed)";
            }
            message += L".";
            PrintKeyValue(L"message", message);
            return FT_SETUP_NOT_RUNNING;
        }

        ftsetup::SinkEndpoint endpoint;
        if (!ftsetup::FindActiveSinkEndpoint(&endpoint))
        {
            PrintKeyValue(L"state", L"no-endpoint");
            PrintKeyValue(L"message", L"Driver is running but no active FineTune Audio Sink endpoint was found "
                                      L"(it may be disabled in Sound settings).");
            return FT_SETUP_NO_ENDPOINT;
        }

        PrintKeyValue(L"endpointId", endpoint.endpointId);
        PrintKeyValue(L"endpointName", endpoint.friendlyName);
        PrintKeyValue(L"state", L"running");
        PrintKeyValue(L"message", L"FineTune Audio Sink is installed and active.");
        return FT_SETUP_OK;
    }

    int RunInstall(const std::wstring& infPath, DWORD waitMs)
    {
        const ftsetup::OperationResult result = ftsetup::Install(infPath);
        PrintResult(result);
        if (result.exitCode != FT_SETUP_OK)
        {
            return result.exitCode;
        }

        if (waitMs != 0)
        {
            ftsetup::SinkEndpoint endpoint;
            if (WaitForEndpoint(waitMs, &endpoint))
            {
                PrintKeyValue(L"endpointId", endpoint.endpointId);
                PrintKeyValue(L"endpointName", endpoint.friendlyName);
            }
            else
            {
                /* Driver is installed; the endpoint builder may simply be slow. */
                PrintKeyValue(L"endpointId", L"");
                PrintKeyValue(L"warning", L"Endpoint did not appear within the wait period; run 'status' later.");
            }
        }
        return result.exitCode;
    }

    int RunUninstall()
    {
        const ftsetup::OperationResult result = ftsetup::Uninstall();
        PrintResult(result);
        return result.exitCode;
    }
}

int wmain(int argc, wchar_t* argv[])
{
    if (argc < 2)
    {
        PrintUsage();
        return FT_SETUP_E_USAGE;
    }

    const std::wstring command(argv[1]);

    if (_wcsicmp(command.c_str(), L"status") == 0)
    {
        if (argc != 2)
        {
            PrintUsage();
            return FT_SETUP_E_USAGE;
        }
        return RunStatus();
    }

    if (_wcsicmp(command.c_str(), L"uninstall") == 0)
    {
        if (argc != 2)
        {
            PrintUsage();
            return FT_SETUP_E_USAGE;
        }
        return RunUninstall();
    }

    if (_wcsicmp(command.c_str(), L"install") == 0)
    {
        std::wstring infPath = DefaultInfPath();
        DWORD waitMs = 8000;
        for (int i = 2; i < argc; ++i)
        {
            if (_wcsicmp(argv[i], L"--inf") == 0 && i + 1 < argc)
            {
                infPath = argv[++i];
            }
            else if (_wcsicmp(argv[i], L"--wait") == 0 && i + 1 < argc)
            {
                wchar_t* end = nullptr;
                const unsigned long value = wcstoul(argv[++i], &end, 10);
                if (end == nullptr || *end != L'\0' || value > 600000UL)
                {
                    PrintUsage();
                    return FT_SETUP_E_USAGE;
                }
                waitMs = static_cast<DWORD>(value);
            }
            else
            {
                PrintUsage();
                return FT_SETUP_E_USAGE;
            }
        }
        return RunInstall(infPath, waitMs);
    }

    if (_wcsicmp(command.c_str(), L"--help") == 0 || _wcsicmp(command.c_str(), L"-h") == 0 ||
        _wcsicmp(command.c_str(), L"/?") == 0)
    {
        PrintUsage();
        return FT_SETUP_OK;
    }

    PrintUsage();
    return FT_SETUP_E_USAGE;
}
