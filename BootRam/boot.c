/* ByteBridge Boot RAM | x64 UEFI application
 * File access is optional and requires two keys after the test.
 * The application returns to its caller, including on mismatch or Escape.
 */
#include "report.h"
static Run run;
static System *sys;
static Boot *bs;
static Event timer;
static U64 mapStorage[131072]; /* 1 MiB, part of the firmware-loaded image. */
static U64 mapSize, stride;
static int outputError;
static U16 line[128];
static U32 length;
static const char *const phases[] = {"write", "check + invert", "reverse check", "final check"};

static void put(U16 c) {
    if (length < sizeof line / sizeof *line - 1) line[length++] = c;
    else outputError = 1;
}
static void text(const char *s) {
    while (*s) put((U8)*s++);
}
static void number(U64 n, U32 radix) {
    char digits[24];
    U32 used = 0;
    do { digits[used++] = "0123456789ABCDEF"[n % radix]; n /= radix; } while (n);
    while (used) put(digits[--used]);
}
static void print(const char *s) {
    text(s);
    line[length] = 0;
    if (sys->output->print(sys->output, line)) outputError = 1;
    length = 0;
}
static void sizeLine(const char *label, U64 pages) {
    text(label); number(pages / MIB_PAGES, 10); text(" MiB   (");
    number(pages, 10); print(" pages)\r\n");
}
static int escape(Key k) { return k.scan == 0x17 || k.unicode == 27; }

/* A buffered key from the launcher must not confirm a test. Reject a stuck
   keyboard rather than waiting indefinitely for the input queue to empty. */
static Status drainInput(void) {
    for (U32 i = 0; i < 32; ++i) {
        Key k;
        Status status = sys->input->read(sys->input, &k);
        if (status == EFI_NOT_READY) return 0;
        if (status) return EFI_DEVICE_ERROR;
        if (escape(k)) return EFI_ABORTED;
    }
    return EFI_ABORTED;
}

/* Timeout is relative to each prompt. Ignore other keys without extending it. */
enum Prompt { WAIT_EXIT, WAIT_START, WAIT_SAVE, WAIT_CONFIRM };
static Status prompt(enum Prompt mode) {
    Event events[] = {timer, sys->input->keyReady};
    if (bs->setTimer(timer, TIMER_RELATIVE, 30 * SECOND)) return EFI_DEVICE_ERROR;
    for (;;) {
        U64 selected = 0;
        if (bs->wait(2, events, &selected)) return EFI_DEVICE_ERROR;
        if (selected == 0) return EFI_ABORTED;
        if (selected != 1) return EFI_DEVICE_ERROR;
        Key k = {0, 0};
        Status status = sys->input->read(sys->input, &k);
        if (status == EFI_NOT_READY) continue;
        if (status) return EFI_DEVICE_ERROR;
        if (escape(k)) return EFI_ABORTED;
        if (mode == WAIT_START && (k.unicode == 'T' || k.unicode == 't')) return 0;
        if (mode == WAIT_SAVE && (k.unicode == 'S' || k.unicode == 's')) return 0;
        if (mode == WAIT_CONFIRM && (k.unicode == 'Y' || k.unicode == 'y')) return 0;
        if (mode != WAIT_START && k.unicode == 13) return mode == WAIT_EXIT ? 0 : EFI_ABORTED;
    }
}

/* Do not disable the boot watchdog. Renew its ordinary five-minute timeout
 * while this long-running application is making progress. No NVRAM writes. */
static Status heartbeat(void) {
    return bs->watchdog(300, 0x10000ULL, 0, (const U16 *)0);
}
static enum RunResult poll(Run *r) {
    Key k;
    Status input = sys->input->read(sys->input, &k);
    if (!input && escape(k)) return STOPPED;
    if (input && input != EFI_NOT_READY) return SERVICE_ERROR;
    Status tick = bs->check(timer);
    if (tick == EFI_NOT_READY) return FINISHED;
    if (tick || heartbeat()) return SERVICE_ERROR;
    text("\r");
    if (r->phase == STEPS) {
        text("Allocating   "); number(r->owned / MIB_PAGES, 10); text(" MiB");
    } else {
        text("Pair "); number(r->pair + 1, 10); text("/6   ");
        text(phases[r->phase]); text("   ");
        number(100 * r->phasePages / r->owned, 10); text("%");
    }
    print("   |   Esc to stop               ");
    return outputError ? SERVICE_ERROR : FINISHED;
}

static Descriptor *descriptor(U64 offset) {
    return (Descriptor *)((U8 *)mapStorage + offset);
}
/* Only write-back conventional pages in the low canonical address range.
 * Avoid page zero, legacy low memory, persistent and special-purpose RAM,
 * and ranges with read/write protection or runtime ownership. */
static int eligible(const Descriptor *d) {
    const U64 reject = (1ULL << 63) | 0x100000 | 0x40000 | 0x20000 | 0x8000 | 0x2000 | 0x1000;
    return d->type == EFI_CONVENTIONAL_MEMORY && (d->attributes & 8)
        && !(d->attributes & reject) && d->physical >= MIB_BYTES
        && d->physical < (1ULL << 47) && !(d->physical % PAGE_BYTES)
        && d->pages && d->pages <= ((1ULL << 47) - d->physical) / PAGE_BYTES;
}
static Status inventory(U64 *pages) {
    U64 key = 0;
    U32 version = 0;
    mapSize = sizeof mapStorage;
    if (bs->map(&mapSize, (Descriptor *)mapStorage, &key, &stride, &version)
        || version != 1 || stride < sizeof(Descriptor) || stride % 8
        || mapSize > sizeof mapStorage || mapSize % stride) return EFI_DEVICE_ERROR;
    *pages = 0;
    for (U64 i = 0; i < mapSize; i += stride) {
        const Descriptor *d = descriptor(i);
        if (eligible(d)) {
            if (d->pages > ((1ULL << 47) / PAGE_BYTES) - *pages) return EFI_DEVICE_ERROR;
            *pages += d->pages;
        }
    }
    return 0;
}
static enum RunResult acquire(Run *r) {
    if (inventory(&r->available)) return SERVICE_ERROR;
    r->target = targetPages(r->available);
    r->reserve = reservePages(r->available);
    if (!r->target) return NO_MEMORY;
    r->phase = STEPS;
    for (U64 i = 0; i < mapSize && r->owned < r->target && r->count < MAX_BLOCKS; i += stride) {
        const Descriptor *d = descriptor(i);
        if (!eligible(d)) continue;
        U64 left = d->pages;
        while (left && r->owned < r->target && r->count < MAX_BLOCKS) {
            enum RunResult stop = poll(r);
            if (stop != FINISHED) return stop;
            U64 pages = r->target - r->owned;
            if (pages > MAX_BLOCK) pages = MAX_BLOCK;
            if (pages > left) pages = left;
            U64 requested = d->physical + (left - pages) * PAGE_BYTES;
            U64 allocated = requested;
            /* The snapshot is advisory. Never touch memory obtained only
               from the map, nor continue if firmware returns a different range. */
            Status code = bs->allocate(EFI_ALLOCATE_ADDRESS, EFI_LOADER_DATA, pages, &allocated);
            left -= pages;
            if (code == EFI_NOT_FOUND || code == EFI_OUT_OF_RESOURCES) continue;
            if (code) return SERVICE_ERROR;
            r->blocks[r->count++] = (Region){allocated, pages};
            if (allocated != requested) return SERVICE_ERROR;
            r->owned += pages;
        }
    }
    U64 remaining = 0;
    if (inventory(&remaining)) return SERVICE_ERROR;
    if (remaining < r->reserve || r->owned < MIN_PAGES) return NO_MEMORY;
    return FINISHED;
}
static int release(Run *r) {
    int error = 0;
    while (r->count) {
        Region b = r->blocks[--r->count];
        if (bs->release(b.address, b.pages)) error = 1;
    }
    return error;
}

static Status show(Run *r, enum RunResult outcome) {
    Status status = EFI_DEVICE_ERROR;
    print("\r\n\r\nBYTEBRIDGE  /  BOOT RAM                                     x64 UEFI\r\n");
    if (outcome == FINISHED && r->completed == PATTERNS && r->verifiedPages == r->owned && r->owned) {
        print("No mismatch detected in the tested region.\r\n");
        status = 0;
    } else if (outcome == MISMATCH) {
        print("DATA MISMATCH. Stopped at the first incorrect 64-bit word.\r\n");
        text("Address  0x"); number(r->faultAddress, 16); text("   Pair "); number(r->pair + 1, 10);
        text("   "); print(phases[r->phase]);
        text("\r\nExpected 0x"); number(r->expected, 16);
        text("   Actual 0x"); number(r->actual, 16); print("\r\n");
    } else if (outcome == STOPPED) {
        print("Cancelled. Results are partial.\r\n");
        status = EFI_ABORTED;
    } else if (outcome == NO_MEMORY) {
        print("Insufficient eligible memory or reserve. Test not completed.\r\n");
        status = EFI_OUT_OF_RESOURCES;
    } else {
        print("UEFI service error. Test not completed.\r\n");
    }
    sizeLine("Eligible free RAM        ", r->available);
    sizeLine("Allocation goal          ", r->target);
    sizeLine("Allocated for test       ", r->owned);
    sizeLine("Compared at least once   ", r->verifiedPages);
    sizeLine("All 12 patterns finished ", r->completed == PATTERNS ? r->verifiedPages : 0);
    text("Completed patterns       "); number(r->completed, 10); print("/12\r\n");
    if (r->available) {
        U64 perMille = r->verifiedPages * 1000 / r->available;
        text("Compared / eligible      "); number(perMille / 10, 10); text(".");
        number(perMille % 10, 10); print("%\r\n");
    }
    print("MiB rounded down. Firmware-reserved pages are outside this result.\r\n");
    print("Local result only. No DIMM diagnosis or signed marketplace passport.\r\n");
    return status;
}

static Status offer(void *image, const Origin *origin, const Run *r, enum RunResult result) {
    Report report;
    if (origin && encode(&report, r, result)) {
        Status status = drainInput();
        if (status) return status;
        print("S to save a JSON report. Enter/Esc or 30 seconds exits without saving.\r\n");
        if (outputError) return EFI_DEVICE_ERROR;
        status = prompt(WAIT_SAVE);
        if (status) return status;
        status = drainInput();
        if (status) return status;
        print("Y writes one new file to the ROOT of the REMOVABLE BOOT VOLUME.\r\n");
        print("Keep it connected. Enter/Esc or 30 seconds cancels saving.\r\n");
        if (outputError) return EFI_DEVICE_ERROR;
        status = prompt(WAIT_CONFIRM);
        if (status) return status;

        Destination dest;
        U16 name[15];
        if (!destination(bs, image, origin, &dest)) {
            print("No matching writable boot volume. Nothing saved.\r\n");
        } else if (save(&dest, &report, name)) {
            text("Saved and read back: \\");
            for (U32 i = 0; i < 14; ++i) put(name[i]);
            print("\r\n");
        } else {
            print("Save not verified. A partial file may remain. Photograph the result.\r\n");
        }
    } else {
        print("Export unavailable. Photograph the screen to keep this result.\r\n");
    }
    print("Enter/Esc to return. Automatic return after 30 seconds.\r\n");
    return outputError ? EFI_DEVICE_ERROR : prompt(WAIT_EXIT);
}

Status EfiMain(void *image, System *system) {
    if (!system || system->header.signature != EFI_SYSTEM_SIGNATURE
        || system->header.size < sizeof(System) || !system->input || !system->output
        || !system->input->read || !system->input->keyReady || !system->output->print)
        return EFI_INVALID_PARAMETER;
    sys = system;
    bs = system->boot;
    if (!bs || bs->header.signature != EFI_BOOT_SIGNATURE || bs->header.size < sizeof(Boot)
        || !bs->map || !bs->allocate || !bs->release || !bs->watchdog
        || !bs->createEvent || !bs->setTimer || !bs->wait || !bs->close || !bs->check)
        return EFI_INVALID_PARAMETER;
    if (bs->createEvent(TIMER_EVENT, 0, 0, 0, &timer)) return EFI_DEVICE_ERROR;

    Status status = drainInput();
    if (status) {
        bs->close(timer);
        return status;
    }
    print("\r\nBYTEBRIDGE  /  BOOT RAM                                    x64 UEFI\r\n");
    print("Offline memory test. Optional JSON export only after S and Y.\r\n");
    print("12 patterns, 64-bit comparison. Reserve: 10% or 128 MiB minimum.\r\n");
    print("No temperature sensors. Stay with the computer. Esc cancels the test.\r\n");
    print("Press T to begin within 30 seconds. Esc returns immediately.\r\n");
    status = outputError ? EFI_DEVICE_ERROR : prompt(WAIT_START);
    if (!status) {
        Origin origin;
        int canExport = originOf(bs, image, &origin);
        enum RunResult outcome = SERVICE_ERROR;
        if (!heartbeat() && !bs->setTimer(timer, TIMER_PERIODIC, SECOND)) {
            outcome = acquire(&run);
            if (outcome == FINISHED) {
                sizeLine("\r\nTesting                  ", run.owned);
                if (run.owned < run.target) print("Partial allocation. Only acquired pages will be tested.\r\n");
                if (!outputError) outcome = sweep(&run, poll);
                else outcome = SERVICE_ERROR;
            }
        }
        int releaseError = release(&run);
        status = show(&run, outcome);
        if (releaseError) {
            print("UEFI could not release every allocation.\r\n");
            status = EFI_DEVICE_ERROR;
        }
        if (!outputError && offer(image, canExport && !releaseError ? &origin : 0,
                                  &run, outcome) == EFI_DEVICE_ERROR) status = EFI_DEVICE_ERROR;
    }
    if (bs->close(timer) || outputError) status = EFI_DEVICE_ERROR;
    return status;
}
