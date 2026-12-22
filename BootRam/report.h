/* UEFI x64 table views, limited to protocols on the loaded image's device.
 * No global volume enumeration, raw block methods, delete, rename or truncate. */
#ifndef BYTEBRIDGE_BOOT_REPORT_H
#define BYTEBRIDGE_BOOT_REPORT_H
#include "efi.h"

typedef struct { U32 revision, pad; void *parent, *system, *device; } LoadedImage;
typedef struct { U32 id; U8 removable, present, logical, readOnly; } Media;
typedef struct { U64 revision; volatile Media *media; } BlockView;
typedef struct File File;
struct File {
    U64 revision;
    Status (*open)(File *, File **, const U16 *, U64, U64);
    Status (*close)(File *);
    void *unavailable;
    Status (*read)(File *, U64 *, void *);
    Status (*write)(File *, U64 *, const void *);
    Status (*getPosition)(File *, U64 *);
    Status (*setPosition)(File *, U64);
    void *info, *updateInfo;
    Status (*flush)(File *);
};
typedef struct FileSystem FileSystem;
struct FileSystem { U64 revision; Status (*root)(FileSystem *, File **); };
FIELD(LoadedImage, device, 24);
FIELD(BlockView, media, 8);
FIELD(Media, readOnly, 7);
FIELD(FileSystem, root, 8);
FIELD(File, write, 40);
FIELD(File, flush, 80);
_Static_assert(sizeof(Guid) == 16, "UEFI GUID size");

static const Guid loadedId = {0x5b1b31a1, 0x9562, 0x11d2, {0x8e,0x3f,0x00,0xa0,0xc9,0x69,0x72,0x3b}};
static const Guid blockId = {0x964e5b21, 0x6459, 0x11d2, {0x8e,0x39,0x00,0xa0,0xc9,0x69,0x72,0x3b}};
static const Guid fsId = {0x964e5b22, 0x6459, 0x11d2, {0x8e,0x39,0x00,0xa0,0xc9,0x69,0x72,0x3b}};

#define REPORT_SIZE 512
#define NAME_LIMIT 128
#define FILE_CREATE 0x8000000000000003ULL
typedef struct { char bytes[REPORT_SIZE]; U64 size; } Report;
typedef struct { void *device; BlockView *volume; U32 mediaId; } Origin;
typedef struct { Origin origin; FileSystem *fs; } Destination;

static void append(Report *report, const char *s) {
    while (*s && report->size < REPORT_SIZE) report->bytes[report->size++] = *s++;
}
static void field(Report *report, const char *name, U64 value, int hex) {
    append(report, ",\"");
    append(report, name);
    append(report, "\":");
    U32 used = 0, radix = hex ? 16 : 10;
    char digits[24];
    do { digits[used++] = "0123456789ABCDEF"[value % radix]; value /= radix; } while (value);
    if (hex) {
        append(report, "\"0x");
        while (used < 16) digits[used++] = '0';
    }
    while (used && report->size < REPORT_SIZE) report->bytes[report->size++] = digits[--used];
    if (hex) append(report, "\"");
}

static int encode(Report *report, const Run *r, enum RunResult result) {
    report->size = 0;
    if (r->count || r->available > (1ULL << 47) / PAGE_BYTES || r->target != targetPages(r->available)
        || r->owned > r->target || r->owned < MIN_PAGES || r->verifiedPages > r->owned
        || r->completed > PATTERNS || r->completed % 2 || (r->completed && r->verifiedPages != r->owned))
        return 0;
    const char *state;
    if (result == FINISHED && r->completed == PATTERNS) state = "completed";
    else if (result == STOPPED && r->completed < PATTERNS) state = "cancelled";
    else if (result == MISMATCH && r->completed < PATTERNS && r->expected != r->actual
             && r->faultAddress >= MIB_BYTES && r->faultAddress < (1ULL << 47)
             && !(r->faultAddress % 8)) state = "mismatch";
    else return 0;

    append(report, "{\"schema\":\"bytebridge.bootram.v1\",\"state\":\"");
    append(report, state);
    append(report, "\"");
    field(report, "pageBytes", PAGE_BYTES, 0);
    field(report, "availablePages", r->available, 0);
    field(report, "targetPages", r->target, 0);
    field(report, "allocatedPages", r->owned, 0);
    field(report, "verifiedPages", r->verifiedPages, 0);
    field(report, "fullPages", result == FINISHED ? r->owned : 0, 0);
    field(report, "patternsCompleted", r->completed, 0);
    field(report, "patternsTotal", PATTERNS, 0);
    field(report, "errors", result == MISMATCH, 0);
    if (result == MISMATCH) {
        field(report, "faultAddress", r->faultAddress, 1);
        field(report, "expected", r->expected, 1);
        field(report, "actual", r->actual, 1);
    }
    append(report, "}\n");
    return report->size < REPORT_SIZE;
}

static int writable(const Origin *origin) {
    const volatile Media *m = origin->volume->media;
    return m && m->id == origin->mediaId && m->removable == 1 && m->present == 1 && m->readOnly == 0;
}

/* Capture identity before the sweep, using only existing in-memory protocol
   metadata. Never open a volume or invoke block methods in this function. */
static int originOf(Boot *services, void *image, Origin *origin) {
    void *owner = 0, *block = 0;
    if (!image || !services->handleProtocol ||
        services->handleProtocol(image, &loadedId, &owner) || !owner) return 0;
    origin->device = ((LoadedImage *)owner)->device;
    if (!origin->device || services->handleProtocol(origin->device, &blockId, &block) || !block) return 0;
    origin->volume = block;
    if (!origin->volume->media) return 0;
    origin->mediaId = origin->volume->media->id;
    return writable(origin);
}

/* Only after S and Y. Look up fresh interfaces after the long test. Do not
   dereference old handles or try a substitute volume if anything changed. */
static int destination(Boot *services, void *image, const Origin *initial, Destination *dest) {
    void *fs = 0;
    if (!originOf(services, image, &dest->origin)
        || dest->origin.device != initial->device || dest->origin.volume != initial->volume
        || dest->origin.mediaId != initial->mediaId
        || services->handleProtocol(dest->origin.device, &fsId, &fs) || !fs) return 0;
    dest->fs = fs;
    return dest->fs->root != 0;
}

static void makeName(U16 *name, U32 slot) {
    const char *pattern = "BBRAM0000.JSON";
    for (U32 i = 0; i < 15; ++i) name[i] = (U8)pattern[i];
    for (int i = 8; i >= 5; --i) { name[i] += (U16)(slot % 10); slot /= 10; }
}
static int closeFile(File *f) { return f && f->close && f->close(f) == 0; }

/* UEFI does not expose an exclusive-create flag. Only consider a name after
   EFI_NOT_FOUND, then verify EOF again on the returned handle. Never seek
   to zero before a write, and never retry a partial write. */
static int writeNew(const Destination *dest, File *file, const Report *report) {
    U64 position = ~0ULL, bytes = report->size;
    char copy[REPORT_SIZE];
    if (!file || !file->close || !file->read || !file->write || !file->getPosition
        || !file->setPosition || !file->flush || !writable(&dest->origin)) return 0;
    if (file->setPosition(file, ~0ULL) || file->getPosition(file, &position) || position) return 0;
    if (!writable(&dest->origin) || file->write(file, &bytes, report->bytes) || bytes != report->size
        || file->flush(file) || !writable(&dest->origin)) return 0;
    if (file->setPosition(file, ~0ULL) || file->getPosition(file, &position) || position != report->size
        || file->setPosition(file, 0) || file->read(file, &bytes, copy) || bytes != report->size)
        return 0;
    for (U64 i = 0; i < bytes; ++i) if (copy[i] != report->bytes[i]) return 0;
    return writable(&dest->origin);
}
static int save(const Destination *dest, const Report *report, U16 *name) {
    File *root = 0;
    if (!report->size || report->size >= REPORT_SIZE || !writable(&dest->origin)
        || dest->fs->root(dest->fs, &root) || !root) return 0;
    int success = 0;
    if (root->open && root->close) for (U32 i = 1; i <= NAME_LIMIT; ++i) {
        File *file = 0;
        makeName(name, i);
        if (!writable(&dest->origin)) break;
        Status status = root->open(root, &file, name, 1, 0);
        if (!status) {
            if (!closeFile(file)) break;
            continue;
        }
        if (status != EFI_NOT_FOUND || file || !writable(&dest->origin)) break;
        if (root->open(root, &file, name, FILE_CREATE, 0)) break;
        success = writeNew(dest, file, report);
        if (!closeFile(file)) success = 0;
        break;
    }
    return closeFile(root) && success;
}
#endif
