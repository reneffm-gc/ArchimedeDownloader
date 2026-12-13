// SPDX-License-Identifier: GPL-3.0-or-later
//
// Copyright (C) 2026 René Bretz
//
// Memory layout definitions derived from libdivecomputer (src/cressi_edy.c):
// Copyright (C) Jef Driesen and libdivecomputer contributors
// Original source licensed under LGPL-2.1-or-later (https://www.libdivecomputer.org/)

namespace ArchiLog.Protocol;

public sealed record CressiEdyMemoryLayout(
    int MemSize,
    int RbProfileBegin,
    int RbProfileEnd,
    int RbLogbookOffset,
    int RbLogbookSize,
    int RbLogbookBegin,
    int RbLogbookEnd,
    int Config)
{
    public static readonly CressiEdyMemoryLayout CressiEdy = new(
        MemSize: 0x8000,
        RbProfileBegin: 0x3FE0,
        RbProfileEnd: 0x7F80,
        RbLogbookOffset: 0x7F80,
        RbLogbookSize: 2,
        RbLogbookBegin: 0,
        RbLogbookEnd: 60,
        Config: 0x7C);

    public static readonly CressiEdyMemoryLayout TusaIq700 = new(
        MemSize: 0x2000,
        RbProfileBegin: 0x0000,
        RbProfileEnd: 0x1F60,
        RbLogbookOffset: 0x1F80,
        RbLogbookSize: 1,
        RbLogbookBegin: 0,
        RbLogbookEnd: 60,
        Config: 0x3C);
}
