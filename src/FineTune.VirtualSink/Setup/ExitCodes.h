// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
/*
 * FineTuneSinkSetup - process exit codes (stable contract, consumed by the
 * FineTune app / engine and the installer).
 */
#pragma once

enum FtSetupExitCode : int
{
    FT_SETUP_OK                  = 0,     /* success / status: endpoint active        */
    FT_SETUP_E_USAGE             = 1,     /* bad command line                         */
    FT_SETUP_E_NOT_ELEVATED      = 2,     /* install/uninstall need administrator     */
    FT_SETUP_E_INF_NOT_FOUND     = 3,     /* INF path does not exist                  */
    FT_SETUP_E_DEVNODE           = 4,     /* creating/registering ROOT devnode failed */
    FT_SETUP_E_DRIVER_INSTALL    = 5,     /* UpdateDriverForPlugAndPlayDevices failed */
    FT_SETUP_E_UNINSTALL         = 6,     /* removing devnode / driver package failed */
    FT_SETUP_NOT_INSTALLED       = 7,     /* status: no ROOT\FineTuneVirtualSink node */
    FT_SETUP_NOT_RUNNING         = 8,     /* status: devnode present but not started  */
    FT_SETUP_E_WOW64             = 9,     /* 32-bit build on 64-bit Windows           */
    FT_SETUP_NO_ENDPOINT         = 10,    /* status: started, but no active endpoint  */
    FT_SETUP_E_INF_INVALID       = 11,    /* INF unreadable / wrong class             */
    FT_SETUP_E_UNEXPECTED        = 12,    /* any other failure                        */
    FT_SETUP_OK_REBOOT_REQUIRED  = 3010   /* success, reboot required (ERROR_SUCCESS_REBOOT_REQUIRED) */
};
