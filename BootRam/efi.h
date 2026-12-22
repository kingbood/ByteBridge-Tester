/* Minimal UEFI x64 table views. No Runtime Services, direct sector access,
   networking, persistent settings or OS loader calls. */
#ifndef BYTEBRIDGE_BOOT_EFI_H
#define BYTEBRIDGE_BOOT_EFI_H
#include "sweep.h"

typedef U64 Status;
typedef void *Event;
typedef struct { U64 signature; U32 revision, size, crc, reserved; } Header;
typedef struct { U16 scan, unicode; } Key;
typedef struct In In;
typedef struct Out Out;
typedef struct { U32 a; U16 b, c; U8 last[8]; } Guid;
typedef struct {
    U32 type, padding;
    U64 physical, virtualAddress, pages, attributes;
} Descriptor;
struct In {
    void *reset;
    Status (*read)(In *, Key *);
    Event keyReady;
};
struct Out {
    void *reset;
    Status (*print)(Out *, const U16 *);
};
typedef struct {
    Header header;
    void *tpl[2];
    Status (*allocate)(U32, U32, U64, U64 *);
    Status (*release)(U64, U64);
    Status (*map)(U64 *, Descriptor *, U64 *, U64 *, U32 *);
    void *pools[2];
    Status (*createEvent)(U32, U64, void *, void *, Event *);
    Status (*setTimer)(Event, U32, U64);
    Status (*wait)(U64, Event *, U64 *);
    void *signal;
    Status (*close)(Event);
    Status (*check)(Event);
    void *protocolSetup[3];
    Status (*handleProtocol)(void *, const Guid *, void **);
    void *rest[11];
    Status (*stall)(U64);
    Status (*watchdog)(U64, U64, U64, const U16 *);
} Boot;
typedef struct {
    Header header;
    void *vendor;
    U32 revision, padding;
    void *inHandle;
    In *input;
    void *outHandle;
    Out *output;
    void *errorHandle, *error, *runtime;
    Boot *boot;
} System;
#define FIELD(T, f, off) _Static_assert(__builtin_offsetof(T, f) == (off), "UEFI x64 ABI: " #f)
FIELD(System, input, 48);
FIELD(System, output, 64);
FIELD(System, boot, 96);
FIELD(Boot, allocate, 40);
FIELD(Boot, map, 56);
FIELD(Boot, createEvent, 80);
FIELD(Boot, wait, 96);
FIELD(Boot, check, 120);
FIELD(Boot, handleProtocol, 152);
FIELD(Boot, watchdog, 256);
FIELD(Descriptor, pages, 24);
_Static_assert(sizeof(Descriptor) == 40, "UEFI memory map minimum stride");
#define EFI_SYSTEM_SIGNATURE 0x5453595320494249ULL
#define EFI_BOOT_SIGNATURE 0x56524553544f4f42ULL
#define ERROR_FLAG (1ULL << 63)
#define EFI_INVALID_PARAMETER (ERROR_FLAG | 2)
#define EFI_NOT_READY (ERROR_FLAG | 6)
#define EFI_DEVICE_ERROR (ERROR_FLAG | 7)
#define EFI_OUT_OF_RESOURCES (ERROR_FLAG | 9)
#define EFI_NOT_FOUND (ERROR_FLAG | 14)
#define EFI_ABORTED (ERROR_FLAG | 21)
#define EFI_CONVENTIONAL_MEMORY 7
#define EFI_LOADER_DATA 2
#define EFI_ALLOCATE_ADDRESS 2
#define TIMER_EVENT 0x80000000U
#define TIMER_PERIODIC 1
#define TIMER_RELATIVE 2
#define SECOND 10000000ULL
#endif
