/* In-memory fake filesystem. No Windows, disk or firmware handles. */
#define VERIFY(condition) do { if (!(condition)) return 1000U + __LINE__; } while (0)
static int sameReport(const Report *report, const char *json) {
    U64 i = 0;
    for (; i < report->size; ++i) if (!json[i] || json[i] != report->bytes[i]) return 0;
    return !json[i];
}
static U32 testEncoding(void) {
    Report report;
    Run *r = &run;
    r->available = 36864;
    r->owned = r->target = r->verifiedPages = 4096;
    r->completed = 12;
    r->count = 0;
    VERIFY(encode(&report, r, FINISHED));
    VERIFY(sameReport(&report,
        "{\"schema\":\"bytebridge.bootram.v1\",\"state\":\"completed\",\"pageBytes\":4096,"
        "\"availablePages\":36864,\"targetPages\":4096,\"allocatedPages\":4096,"
        "\"verifiedPages\":4096,\"fullPages\":4096,\"patternsCompleted\":12,"
        "\"patternsTotal\":12,\"errors\":0}\n"));
    VERIFY(!encode(&report, r, SERVICE_ERROR) && !encode(&report, r, NO_MEMORY));
    VERIFY(!encode(&report, r, STOPPED) && !encode(&report, r, MISMATCH));
    r->completed = 0;
    r->verifiedPages = 123;
    VERIFY(encode(&report, r, STOPPED));
    VERIFY(sameReport(&report,
        "{\"schema\":\"bytebridge.bootram.v1\",\"state\":\"cancelled\",\"pageBytes\":4096,"
        "\"availablePages\":36864,\"targetPages\":4096,\"allocatedPages\":4096,"
        "\"verifiedPages\":123,\"fullPages\":0,\"patternsCompleted\":0,"
        "\"patternsTotal\":12,\"errors\":0}\n"));
    r->faultAddress = 0x123456788ULL;
    r->expected = ~0ULL;
    r->actual = 0xD;
    VERIFY(encode(&report, r, MISMATCH));
    VERIFY(sameReport(&report,
        "{\"schema\":\"bytebridge.bootram.v1\",\"state\":\"mismatch\",\"pageBytes\":4096,"
        "\"availablePages\":36864,\"targetPages\":4096,\"allocatedPages\":4096,"
        "\"verifiedPages\":123,\"fullPages\":0,\"patternsCompleted\":0,"
        "\"patternsTotal\":12,\"errors\":1,\"faultAddress\":\"0x0000000123456788\","
        "\"expected\":\"0xFFFFFFFFFFFFFFFF\",\"actual\":\"0x000000000000000D\"}\n"));
    r->faultAddress++;
    VERIFY(!encode(&report, r, MISMATCH));
    r->completed = 2;
    VERIFY(!encode(&report, r, STOPPED));
    r->verifiedPages = 4096;
    r->completed = 1;
    VERIFY(!encode(&report, r, STOPPED));
    r->completed = 12;
    r->count = 1;
    VERIFY(!encode(&report, r, FINISHED));
    r->count = 0;
    r->target++;
    VERIFY(!encode(&report, r, FINISHED));
    r->target--;
    return 0;
}

enum Failure { SUCCESS, DENIED, ALL_USED, CONFLICT, SHORT_WRITE, FLUSH_ERROR, BAD_CONTENT,
               CLOSE_ERROR, SWAP, STALE_KEY, DROP_MEDIA, NO_FS };
static enum Failure failure;
static int medium, app, pending, stale;
static const char *keys;
static U32 fsCalls, opened, probed, created, writes, reads, rootCloses, fileCloses;
static U64 fileSize, cursor;
static char storage[REPORT_SIZE];
static File rootDir, outputFile;
static FileSystem fileSystem;
static LoadedImage loaded = {.device = &medium};
static Media media;
static BlockView block = {.media = &media};

static Status getProtocol(void *handle, const Guid *id, void **out) {
    if (handle == &app && id == &loadedId) *out = &loaded;
    else if (handle == &medium && id == &blockId) *out = &block;
    else if (handle == &medium && id == &fsId) {
        ++fsCalls;
        if (failure == NO_FS) return EFI_NOT_FOUND;
        *out = &fileSystem;
    } else {
        ++mistakes;
        return EFI_NOT_FOUND;
    }
    return 0;
}
static Status openRoot(FileSystem *f, File **out) {
    if (f != &fileSystem) ++mistakes;
    ++opened;
    *out = &rootDir;
    return 0;
}
static Status openMock(File *root, File **out, const U16 *name, U64 access, U64 attributes) {
    if (root != &rootDir || attributes || (access != 1 && access != FILE_CREATE)) ++mistakes;
    if (access == 1) ++probed;
    U16 expected[15];
    makeName(expected, probed);
    for (U32 i = 0; i < 15; ++i) if (name[i] != expected[i]) ++mistakes;
    if (access == 1 && failure == DENIED) return EFI_DEVICE_ERROR;
    if (access == 1 && failure != ALL_USED && probed > 1) {
        if (failure == DROP_MEDIA) media.present = 0;
        return EFI_NOT_FOUND;
    }
    if (access == FILE_CREATE) {
        if (probed != 2 || failure == ALL_USED) ++mistakes;
        ++created;
        fileSize = failure == CONFLICT ? 10 : 0;
        cursor = 0;
    }
    *out = &outputFile;
    return 0;
}
static Status mockClose(File *f) {
    if (f == &rootDir) ++rootCloses;
    else if (f == &outputFile) ++fileCloses;
    else ++mistakes;
    return failure == CLOSE_ERROR && f == &outputFile && created ? EFI_DEVICE_ERROR : 0;
}
static Status seekMock(File *f, U64 pos) {
    if (f != &outputFile || (pos && pos != ~0ULL) || (!pos && !writes)) ++mistakes;
    cursor = pos ? fileSize : 0;
    return 0;
}
static Status tellMock(File *f, U64 *pos) {
    if (f != &outputFile) ++mistakes;
    *pos = cursor;
    return 0;
}
static Status writeMock(File *f, U64 *n, const void *buf) {
    if (f != &outputFile || !created || cursor || fileSize || *n >= REPORT_SIZE || !*n) {
        ++mistakes;
        return EFI_DEVICE_ERROR;
    }
    ++writes;
    if (failure == SHORT_WRITE) --*n;
    for (U64 i = 0; i < *n; ++i) storage[i] = ((const char *)buf)[i];
    cursor = fileSize = *n;
    return 0;
}
static Status readMock(File *f, U64 *n, void *buf) {
    if (!writes || f != &outputFile || cursor || *n != fileSize || *n >= REPORT_SIZE) {
        ++mistakes;
        return EFI_DEVICE_ERROR;
    }
    ++reads;
    for (U64 i = 0; i < *n; ++i) ((char *)buf)[i] = storage[i];
    if (failure == BAD_CONTENT) ((char *)buf)[0] ^= 1;
    return 0;
}
static Status mockFlush(File *f) {
    if (f != &outputFile || !writes) ++mistakes;
    return failure == FLUSH_ERROR ? EFI_DEVICE_ERROR : 0;
}
static Status waitSave(U64 count, Event *events, U64 *selected) {
    if (count != 2 || events[0] != &timerEvent || events[1] != &keyEvent) ++mistakes;
    *selected = pending = !!*keys;
    return 0;
}
static Status readSave(In *in, Key *k) {
    if (in != sys->input) ++mistakes;
    k->scan = 0;
    if (pending) {
        pending = 0;
        k->unicode = (U8)*keys++;
        if (failure == STALE_KEY) stale = 1;
        return 0;
    }
    if (!stale) return EFI_NOT_READY;
    stale = 0;
    k->unicode = 'Y';
    return 0;
}
static Boot mock = {.handleProtocol = getProtocol, .setTimer = set, .wait = waitSave};
static void resetMedia(enum Failure mode) {
    failure = mode;
    media = (Media){.id = 91, .present = 1, .removable = 1};
    mistakes = fsCalls = opened = probed = created = writes = reads = rootCloses = fileCloses = 0;
    stale = pending = 0;
    fileSystem.root = openRoot;
    rootDir.open = openMock;
    rootDir.close = outputFile.close = mockClose;
    outputFile.write = writeMock;
    outputFile.read = readMock;
    outputFile.getPosition = tellMock;
    outputFile.setPosition = seekMock;
    outputFile.flush = mockFlush;
}
static U32 testConsent(const char *input, enum Failure mode, int approved) {
    Origin origin;
    static In keyboard = {.read = readSave, .keyReady = &keyEvent};
    static Out screen = {.print = console};
    static System machine = {.input = &keyboard, .output = &screen, .boot = &mock};
    sys = &machine;
    bs = &mock;
    timer = &timerEvent;
    keys = input;
    resetMedia(mode);
    VERIFY(originOf(bs, &app, &origin) && !fsCalls && !opened);
    if (mode == SWAP) ++media.id;
    VERIFY(offer(&app, &origin, &run, FINISHED) != EFI_DEVICE_ERROR && !mistakes);
    VERIFY(fsCalls == (U32)approved && opened == fsCalls && created == fsCalls);
    VERIFY(writes == fsCalls && reads == writes && rootCloses == writes);
    return 0;
}
static U32 testSave(enum Failure mode) {
    Origin origin;
    Destination dest;
    Report report;
    U16 name[15];
    resetMedia(mode);
    VERIFY(originOf(&mock, &app, &origin));
    VERIFY(destination(&mock, &app, &origin, &dest));
    VERIFY(encode(&report, &run, FINISHED));
    VERIFY(save(&dest, &report, name) == (mode == SUCCESS));
    VERIFY(!mistakes && opened == 1 && rootCloses == 1);
    if (mode == ALL_USED) {
        VERIFY(probed == NAME_LIMIT && fileCloses == NAME_LIMIT && !created && !writes);
    } else if (mode == DENIED || mode == DROP_MEDIA) {
        VERIFY(!created && !writes);
    } else {
        VERIFY(probed == 2 && created == 1 && fileCloses == 2);
        VERIFY(writes == (mode != CONFLICT));
        if (mode == SUCCESS) {
            for (U32 i = 0; i < 15; ++i) VERIFY(name[i] == (U8)"BBRAM0002.JSON"[i]);
            VERIFY(reads == 1 && fileSize == report.size);
            for (U64 i = 0; i < fileSize; ++i) VERIFY(storage[i] == report.bytes[i]);
        }
    }
    return 0;
}
static U32 reportTests(void) {
    Origin origin;
    Destination dest;
    CASE(testEncoding());
    resetMedia(NO_FS);
    VERIFY(!originOf(&mock, 0, &origin));
    media.removable = 0;
    VERIFY(!originOf(&mock, &app, &origin));
    media.removable = 1;
    media.readOnly = 1;
    VERIFY(!originOf(&mock, &app, &origin));
    media.readOnly = 0;
    media.present = 0;
    VERIFY(!originOf(&mock, &app, &origin));
    media.present = 1;
    VERIFY(originOf(&mock, &app, &origin) && !fsCalls);
    VERIFY(!destination(&mock, &app, &origin, &dest) && !opened && !writes);
    CASE(testConsent("", SUCCESS, 0));
    CASE(testConsent("\r", SUCCESS, 0));
    CASE(testConsent("Y", SUCCESS, 0));
    CASE(testConsent("S", STALE_KEY, 0));
    CASE(testConsent("S\r", SUCCESS, 0));
    CASE(testConsent("S\x1B", SUCCESS, 0));
    CASE(testConsent("SY", SWAP, 0));
    CASE(testConsent("sy", SUCCESS, 1));
    CASE(testSave(SUCCESS));
    CASE(testSave(DENIED));
    CASE(testSave(ALL_USED));
    CASE(testSave(CONFLICT));
    CASE(testSave(SHORT_WRITE));
    CASE(testSave(FLUSH_ERROR));
    CASE(testSave(BAD_CONTENT));
    CASE(testSave(CLOSE_ERROR));
    CASE(testSave(DROP_MEDIA));
    return 0;
}
