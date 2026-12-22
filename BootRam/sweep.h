/* ByteBridge Boot RAM. No OS, runtime library or allocation in this file. */
#ifndef BYTEBRIDGE_BOOT_SWEEP_H
#define BYTEBRIDGE_BOOT_SWEEP_H

typedef unsigned long long U64;
typedef unsigned int U32;
typedef unsigned short U16;
typedef unsigned char U8;
_Static_assert(sizeof(void *) == 8 && sizeof(U64) == 8 && sizeof(U32) == 4, "x64 only");
#define PAGE_BYTES 4096ULL
#define MIB_BYTES (256 * PAGE_BYTES)
#define MIB_PAGES 256ULL
#define MIN_PAGES (16 * MIB_PAGES)
#define CHUNK_BYTES MIB_BYTES
#define MAX_BLOCK (256 * MIB_PAGES)
#define MAX_BLOCKS 4096
#define PAIRS 6
#define PATTERNS (2 * PAIRS)
#define STEPS 4

enum RunResult { FINISHED, STOPPED, MISMATCH, SERVICE_ERROR, NO_MEMORY };
enum Phase { FILL, INVERT, RESTORE, READ_BACK };
typedef struct {
    U64 address, pages;
} Region;
typedef struct {
    Region blocks[MAX_BLOCKS];
    U64 count, available, reserve, target, owned;
    U64 pair, phase, phasePages, completed, verifiedPages;
    U64 faultAddress, expected, actual;
} Run;

/* Leave 10% or 128 MiB (whichever is larger), never round up the allocation. */
static U64 reservePages(U64 freePages) {
    U64 tenPercent = freePages / 10 + !!(freePages % 10);
    return tenPercent < 128 * MIB_PAGES ? 128 * MIB_PAGES : tenPercent;
}
static U64 targetPages(U64 freePages) {
    U64 spare = reservePages(freePages);
    if (freePages <= spare || freePages - spare < MIN_PAGES) return 0;
    U64 pages = freePages - spare;
    if (pages > MAX_BLOCKS * MAX_BLOCK) pages = MAX_BLOCKS * MAX_BLOCK;
    return pages - pages % MIB_PAGES;
}
static U64 pattern(U64 pair, U64 physical) {
    U64 w = physical / 8;
    switch (pair) {
    case 0: return physical;
    case 1: return 0;
    case 2: return 0xaaaaaaaaaaaaaaaaULL;
    case 3:
        w ^= w >> 30; w *= 0xbf58476d1ce4e5b9ULL;
        w ^= w >> 27; w *= 0x94d049bb133111ebULL;
        return w ^ (w >> 31);
    case 4: return 1ULL << (w & 63);
    default: return (w & 1) ? 0x0000ffff0000ffffULL : 0xffff0000ffff0000ULL;
    }
}

/* Polling is outside the inner loop. No speculative first-error credits.
   Every full-region write precedes its verification across all regions so an
   alias between two different page allocations can be detected. */
typedef enum RunResult (*Poll)(Run *);
static enum RunResult sweep(Run *r, Poll poll) {
    if (!r->count || !r->owned) return NO_MEMORY;
    for (r->pair = 0; r->pair < PAIRS; ++r->pair) {
        for (r->phase = FILL; r->phase <= READ_BACK; ++r->phase) {
            U64 reverse = r->phase == RESTORE;
            r->phasePages = 0;
            for (U64 i = 0; i < r->count; ++i) {
                Region b = r->blocks[reverse ? r->count - 1 - i : i];
                U64 left = b.pages;
                while (left) {
                    enum RunResult result = poll(r);
                    if (result != FINISHED) return result;
                    U64 pages = left < CHUNK_BYTES / PAGE_BYTES ? left : CHUNK_BYTES / PAGE_BYTES;
                    U64 start = (reverse ? left - pages : b.pages - left) * PAGE_BYTES;
                    U64 base = b.address + start;
                    volatile U64 *data = (volatile U64 *)base;
                    U64 words = pages * (PAGE_BYTES / sizeof(U64));
                    for (U64 j = 0; j < words; ++j) {
                        U64 index = reverse ? words - j - 1 : j;
                        U64 address = base + index * sizeof(U64);
                        U64 a = pattern(r->pair, address);
                        if (r->phase == FILL) {
                            data[index] = a;
                        } else {
                            U64 expected = reverse ? ~a : a;
                            U64 actual = data[index];
                            if (actual != expected) {
                                r->faultAddress = address;
                                r->expected = expected;
                                r->actual = actual;
                                return MISMATCH;
                            }
                            if (r->phase != READ_BACK) data[index] = ~expected;
                        }
                    }
                    left -= pages;
                    r->phasePages += pages;
                    /* Unique bytes with at least one successful comparison.
                       Partial pieces and all subsequent passes earn no credit. */
                    if (r->pair == 0 && r->phase == INVERT)
                        r->verifiedPages = r->phasePages;
                }
            }
        }
        r->completed += 2;
    }
    return FINISHED;
}
#endif
