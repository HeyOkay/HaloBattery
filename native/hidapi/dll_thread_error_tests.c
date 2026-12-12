/* End-to-end per-thread global-error regressions against the BUILT hidapi.dll.
 * Loads the candidate DLL by explicit path and calls only hid_version, hid_init,
 * hid_open_path on paths that do not exist below this test's own output directory,
 * and hid_error(NULL). No HID device is enumerated or opened; no device I/O.
 * Usage: dll_thread_error_tests.exe <absolute hidapi.dll> <absolute scratch directory> */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <process.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <wchar.h>
#define CHECK(x) do { if (!(x)) { fprintf(stderr, "FAIL %s:%d: %s\n", __FILE__, __LINE__, #x); fflush(stderr); exit(1); } } while (0)
#define THREADS 16
#define ITERATIONS 300
#define EXITING_THREADS 512

typedef int (__cdecl *init_fn)(void);
typedef void *(__cdecl *open_path_fn)(const char *);
typedef const wchar_t *(__cdecl *error_fn)(void *);
typedef const void *(__cdecl *version_fn)(void);
static init_fn hid_init_;
static open_path_fn hid_open_path_;
static error_fn hid_error_;
static version_fn hid_version_;
static char missing_file[MAX_PATH * 2], missing_directory[MAX_PATH * 2];
static HANDLE go;
static volatile LONG ready;
static int passed;

static void expect_open_failure(int kind) {
    /* Missing file -> ERROR_FILE_NOT_FOUND; missing parent directory -> ERROR_PATH_NOT_FOUND. */
    CHECK(hid_open_path_(kind ? missing_directory : missing_file) == NULL);
    const wchar_t *text = hid_error_(NULL);
    CHECK(text != NULL);
    CHECK(wcsncmp(text, kind ? L"open_device: (0x00000003) " : L"open_device: (0x00000002) ", 26) == 0);
}

static unsigned __stdcall hammer(void *argument) {
    int index = (int)(INT_PTR)argument;
    InterlockedIncrement(&ready);
    CHECK(WaitForSingleObject(go, 10000) == WAIT_OBJECT_0);
    for (int i = 0; i < ITERATIONS; i++) {
        expect_open_failure((index + i) & 1);
        CHECK(hid_init_() == 0);
        CHECK(wcscmp(hid_error_(NULL), L"Success") == 0);
        expect_open_failure(index & 1);
        expect_open_failure(index & 1); /* Replaces this thread's own previous string. */
    }
    return 0;
}

static void run(unsigned (__stdcall *body)(void *), int count) {
    HANDLE *threads = (HANDLE *)calloc((size_t)count, sizeof(HANDLE)); CHECK(threads != NULL);
    ready = 0;
    go = CreateEventW(NULL, TRUE, FALSE, NULL); CHECK(go != NULL);
    for (int i = 0; i < count; i++) {
        threads[i] = (HANDLE)_beginthreadex(NULL, 64 * 1024, body, (void *)(INT_PTR)i, 0, NULL);
        CHECK(threads[i] != NULL);
    }
    while (ready < count) Sleep(1);
    CHECK(SetEvent(go));
    for (int i = 0; i < count; i++) {
        DWORD code = 99;
        CHECK(WaitForSingleObject(threads[i], 120000) == WAIT_OBJECT_0);
        CHECK(GetExitCodeThread(threads[i], &code) && code == 0);
        CHECK(CloseHandle(threads[i]));
    }
    CHECK(CloseHandle(go)); free(threads);
}

static unsigned __stdcall version_only(void *argument) {
    (void)argument; InterlockedIncrement(&ready);
    CHECK(WaitForSingleObject(go, 10000) == WAIT_OBJECT_0);
    CHECK(hid_version_() != NULL);
    return 0;
}
static unsigned __stdcall error_then_exit(void *argument) {
    (void)argument; InterlockedIncrement(&ready);
    CHECK(WaitForSingleObject(go, 10000) == WAIT_OBJECT_0);
    expect_open_failure(0); /* Leaves a heap string in this thread's slot, then exits. */
    return 0;
}
static SIZE_T allocated(void) {
    HEAP_SUMMARY summary; memset(&summary, 0, sizeof(summary)); summary.cb = sizeof(summary);
    CHECK(HeapSummary(GetProcessHeap(), 0, &summary));
    return summary.cbAllocated;
}
static SIZE_T growth(unsigned (__stdcall *body)(void *)) {
    SIZE_T best = (SIZE_T)-1;
    for (int round = 0; round < 3; round++) { /* Minimum of three rounds filters heap noise. */
        SIZE_T before = allocated();
        run(body, EXITING_THREADS);
        SIZE_T after = allocated();
        SIZE_T delta = after > before ? after - before : 0;
        if (delta < best) best = delta;
    }
    return best;
}

int main(int argc, char **argv) {
    CHECK(argc == 3);
    HMODULE dll = LoadLibraryExA(argv[1], NULL, LOAD_WITH_ALTERED_SEARCH_PATH); CHECK(dll != NULL);
    hid_init_ = (init_fn)(void *)GetProcAddress(dll, "hid_init");
    hid_open_path_ = (open_path_fn)(void *)GetProcAddress(dll, "hid_open_path");
    hid_error_ = (error_fn)(void *)GetProcAddress(dll, "hid_error");
    hid_version_ = (version_fn)(void *)GetProcAddress(dll, "hid_version");
    CHECK(hid_init_ && hid_open_path_ && hid_error_ && hid_version_);
    CHECK(snprintf(missing_file, sizeof(missing_file), "%s\\missing-hid-interface", argv[2]) > 0);
    CHECK(snprintf(missing_directory, sizeof(missing_directory), "%s\\missing-directory\\missing-hid-interface", argv[2]) > 0);
    CHECK(GetFileAttributesA(missing_file) == INVALID_FILE_ATTRIBUTES);
    CHECK(GetFileAttributesA(missing_directory) == INVALID_FILE_ATTRIBUTES);

    /* 1. Concurrent hid_open_path failures + hid_init resets + hid_error(NULL): each
     * thread always reads its own error text and the process survives. */
    expect_open_failure(0); /* Warm-up: hid_init resolves hid.dll/cfgmgr32.dll once. */
    run(hammer, THREADS);
    CHECK(HeapValidate(GetProcessHeap(), 0, NULL));
    passed++;

    /* 2. Thread-exit cleanup: threads that exit with an error string must not leak
     * it. Compare against threads that touch the DLL but set no error. */
    SIZE_T baseline = growth(version_only);
    SIZE_T with_errors = growth(error_then_exit);
    SIZE_T leaked = with_errors > baseline ? with_errors - baseline : 0;
    if (leaked >= 16 * 1024) fprintf(stderr, "thread-exit leak: baseline=%zu with_errors=%zu bytes\n", baseline, with_errors);
    /* A leak is >= 512 * ~150 bytes (~75 KiB); allow 16 KiB of unrelated noise. */
    CHECK(leaked < 16 * 1024);
    CHECK(HeapValidate(GetProcessHeap(), 0, NULL));
    passed++;

    CHECK(FreeLibrary(dll));
    printf("{\"passed\":%d,\"failed\":0,\"hardware\":false,\"threads\":%d,\"iterations\":%d,\"exiting_threads\":%d}\n",
        passed, THREADS, ITERATIONS, EXITING_THREADS);
    return 0;
}
