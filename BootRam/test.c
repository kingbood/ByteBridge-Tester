/* Native, unprivileged x64 test executable. The simulated services below
 * operate only on static buffers in this process, without firmware access. */
#include "boot.c"
#define CHECK(condition) do { if (!(condition)) return __LINE__; } while (0)
#define TEST_OK 7001U
static U64 partA[514], partB[514];
static int mode;
static enum RunResult inject(Run *r) {
    if (r->phase == RESTORE && !r->phasePages && mode == 1) {
        partA[1] ^= 1;
        partB[512] ^= 0x8000000000000001ULL;
    }
    if (r->phase == INVERT && r->phasePages == 1 && mode == 2) return STOPPED;
    if (r->phase == READ_BACK && r->pair == 3 && !r->phasePages && mode == 3)
        partA[10] ^= 4;
    return FINISHED;
}
static U32 algorithm(int test) {
    Run *r = &run;
    r->count = 2;
    r->owned = 2;
    r->completed = r->verifiedPages = 0;
    partA[0] = partA[513] = partB[0] = partB[513] = 1234;
    r->blocks[0] = (Region){(U64)&partA[1], 1};
    r->blocks[1] = (Region){(U64)&partB[1], 1};
    mode = test;
    enum RunResult code = sweep(r, inject);
    CHECK(partA[0] == 1234 && partA[513] == 1234 && partB[0] == 1234 && partB[513] == 1234);
    if (!test) {
        CHECK(code == FINISHED && r->completed == 12 && r->verifiedPages == 2);
        CHECK(partA[1] == pattern(5, (U64)&partA[1]));
        CHECK(partB[512] == pattern(5, (U64)&partB[512]));
    } else if (test == 1) {
        CHECK(code == MISMATCH && r->completed == 0 && r->verifiedPages == 2);
        CHECK(r->faultAddress == (U64)&partB[512]);
        CHECK((r->actual ^ r->expected) == 0x8000000000000001ULL);
        CHECK(r->expected == ~(U64)&partB[512]);
    } else if (test == 2) {
        CHECK(code == STOPPED && !r->completed && r->verifiedPages == 1);
    } else {
        CHECK(code == MISMATCH && r->completed == 6 && r->verifiedPages == 2);
        CHECK(r->faultAddress == (U64)&partA[10]);
    }
    return 0;
}

enum Sim { NO_CONFIRM, EARLY_ESC, BAD_MAP, CANNOT_ALLOCATE, PRESSURE, CANCEL_DURING_TEST,
           FAIL_WATCHDOG, FAIL_READ, GOOD_RUN };
static enum Sim scenario;
static U64 allocations, frees, polls, closed, prompts, mistakes, timed;
static _Alignas(4096) U64 usable[16 * MIB_BYTES / 8];
static U64 afterReserve = 128 * MIB_PAGES;
static int keyEvent, timerEvent;

static Status getMap(U64 *size, Descriptor *dst, U64 *key, U64 *next, U32 *version) {
    *next = 48;
    *version = 1;
    *key = 1;
    if (*size < 4 * *next) return EFI_OUT_OF_RESOURCES;
    *size = 4 * *next;
    U64 base = (U64)usable;
    Descriptor *a = (Descriptor *)((U8 *)dst + 48);
    Descriptor *b = (Descriptor *)((U8 *)dst + 96);
    Descriptor *c = (Descriptor *)((U8 *)dst + 144);
    *dst = (Descriptor){.type = 11, .physical = base - PAGE_BYTES, .pages = 1, .attributes = 8};
    *a = (Descriptor){.type = 7, .physical = base, .pages = 8 * MIB_PAGES, .attributes = 8};
    *b = (Descriptor){.type = 7, .physical = base + 8 * MIB_BYTES, .pages = 8 * MIB_PAGES, .attributes = 8};
    *c = (Descriptor){.type = 7, .physical = base + 16 * MIB_BYTES, .pages = afterReserve, .attributes = 8};
    if (allocations) {
        a->type = b->type = 2;
        if (scenario == PRESSURE) c->pages--;
    }
    if (scenario == BAD_MAP) *next = 16;
    return 0;
}
static Status alloc(U32 how, U32 kind, U64 count, U64 *addr) {
    if (scenario == CANNOT_ALLOCATE) return EFI_NOT_FOUND;
    if (how != 2 || kind != 2 || count != 8 * MIB_PAGES
        || *addr != (U64)usable + allocations * 8 * MIB_BYTES || allocations >= 2) {
        ++mistakes;
        return EFI_INVALID_PARAMETER;
    }
    ++allocations;
    return 0;
}
static Status freePages(U64 base, U64 count) {
    if (count != 8 * MIB_PAGES || frees >= allocations ||
        base != (U64)usable + (allocations - frees - 1) * 8 * MIB_BYTES) ++mistakes;
    ++frees;
    return 0;
}
static Status create(U32 type, U64 tpl, void *callback, void *ctx, Event *e) {
    if (type != TIMER_EVENT || tpl || callback || ctx) ++mistakes;
    *e = &timerEvent;
    return 0;
}
static Status set(Event e, U32 type, U64 ticks) {
    if (e != &timerEvent || !ticks || !type) ++mistakes;
    return 0;
}
static Status waitKey(U64 n, Event *events, U64 *selected) {
    if (n != 2 || events[0] != &timerEvent || events[1] != &keyEvent) ++mistakes;
    *selected = !prompts && scenario != NO_CONFIRM;
    ++prompts;
    return 0;
}
static Status check(Event e) {
    if (e != &timerEvent) ++mistakes;
    return ++timed % 30 ? EFI_NOT_READY : 0;
}
static Status closeTimer(Event e) {
    if (e != &timerEvent) ++mistakes;
    ++closed;
    return 0;
}
static Status readKey(In *in, Key *k) {
    if (in != sys->input) ++mistakes;
    k->scan = 0;
    k->unicode = 0;
    if (!prompts && scenario != NO_CONFIRM) return EFI_NOT_READY;
    if (!prompts && polls) return EFI_NOT_READY;
    ++polls;
    if (polls == 1) {
        k->unicode = scenario == EARLY_ESC ? 27 : 'T';
        return 0;
    }
    if (scenario == CANCEL_DURING_TEST && polls == 6) {
        k->scan = 0x17;
        return 0;
    }
    if (scenario == FAIL_READ && polls == 6) return EFI_DEVICE_ERROR;
    return EFI_NOT_READY;
}
static Status console(Out *out, const U16 *s) {
    if (out != sys->output || !s || !*s) ++mistakes;
    return 0;
}
static Status watchdog(U64 timeout, U64 code, U64 n, const U16 *s) {
    if (timeout != 300 || code <= 0xffff || n || s) ++mistakes;
    return scenario == FAIL_WATCHDOG ? EFI_DEVICE_ERROR : 0;
}
static U32 simulate(enum Sim test, Status expected, U64 owned) {
    scenario = test;
    run.count = run.completed = run.verifiedPages = run.owned = run.phasePages = run.phase = 0;
    outputError = 0;
    allocations = frees = polls = closed = prompts = mistakes = timed = 0;
    In input = {.read = readKey, .keyReady = &keyEvent};
    Out output = {.print = console};
    static Boot boot = {
        .header = {.signature = EFI_BOOT_SIGNATURE, .size = sizeof(Boot)},
        .allocate = alloc, .release = freePages, .map = getMap, .createEvent = create,
        .setTimer = set, .wait = waitKey, .check = check, .close = closeTimer, .watchdog = watchdog
    };
    static System machine = {
        .header = {.signature = EFI_SYSTEM_SIGNATURE, .size = sizeof(System)}, .boot = &boot
    };
    machine.input = &input;
    machine.output = &output;
    CHECK(EfiMain(0, &machine) == expected);
    CHECK(allocations == owned && frees == allocations && !run.count && closed == 1 && !mistakes);
    if (test == GOOD_RUN) {
        CHECK(run.available == 144 * MIB_PAGES && run.reserve == 128 * MIB_PAGES);
        CHECK(run.verifiedPages == 16 * MIB_PAGES && run.completed == 12);
    } else CHECK(!run.completed);
    return 0;
}
#define CASE(expr) do { U32 failure = (expr); if (failure) return failure; } while (0)
#include "report-test.h"
U32 SelfTest(void) {
    CHECK(targetPages(0) == 0 && targetPages(144 * MIB_PAGES - 1) == 0);
    CHECK(targetPages(144 * MIB_PAGES) == 16 * MIB_PAGES);
    CHECK(targetPages(1024 * MIB_PAGES) == 896 * MIB_PAGES);
    CHECK(targetPages(16384 * MIB_PAGES) == 14745 * MIB_PAGES);
    CHECK(targetPages(32ULL << 30) == MAX_BLOCKS * MAX_BLOCK);
    CHECK(pattern(0, 0) != pattern(0, 1ULL << 34));
    CHECK(pattern(3, 0) != pattern(3, 1ULL << 34));
    CHECK(pattern(4, 63 * 8) == 1ULL << 63);
    Descriptor reserved = {.type = 7, .physical = MIB_BYTES, .pages = 1, .attributes = 8};
    CHECK(eligible(&reserved));
    for (U32 flag = 0; flag < 64; ++flag) {
        if (flag == 12 || flag == 13 || flag == 15 || flag == 17 ||
            flag == 18 || flag == 20 || flag == 63) {
            reserved.attributes = 8 | (1ULL << flag);
            CHECK(!eligible(&reserved));
        }
    }
    reserved.attributes = 8;
    reserved.physical = 0;
    CHECK(!eligible(&reserved));
    reserved.physical = 1ULL << 47;
    CHECK(!eligible(&reserved));
    for (int i = 0; i < 4; ++i) CASE(algorithm(i));
    CASE(simulate(NO_CONFIRM, EFI_ABORTED, 0));
    CASE(simulate(EARLY_ESC, EFI_ABORTED, 0));
    CASE(simulate(BAD_MAP, EFI_DEVICE_ERROR, 0));
    CASE(simulate(CANNOT_ALLOCATE, EFI_OUT_OF_RESOURCES, 0));
    CASE(simulate(PRESSURE, EFI_OUT_OF_RESOURCES, 2));
    CASE(simulate(CANCEL_DURING_TEST, EFI_ABORTED, 2));
    CASE(simulate(FAIL_WATCHDOG, EFI_DEVICE_ERROR, 0));
    CASE(simulate(FAIL_READ, EFI_DEVICE_ERROR, 2));
    CASE(simulate(GOOD_RUN, 0, 2));
    CASE(reportTests());
    return TEST_OK;
}
