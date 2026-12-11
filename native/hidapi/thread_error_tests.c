/* Hardware-free per-thread global-error regressions. Generated HIDAPI snippets and
 * this harness use LICENSE-bsd.txt. The production error/initialisation bodies are
 * extracted from the patched windows/hid.c; library loading is faked, so no HID
 * library, device handle or protocol I/O is used. Built with the debug CRT heap
 * (_CRTDBG_CHECK_ALWAYS_DF), which validates the whole heap on every allocation and
 * free, and with a leak check proving that thread-exit cleanup frees every string. */
#define _CRT_SECURE_NO_WARNINGS
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <process.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <wchar.h>
#include <crtdbg.h>
#define HID_API_EXPORT
#define HID_API_CALL
struct hid_device_info;
typedef struct hid_device_ hid_device;
static int fake_lookup_functions(void);
static void fake_free_library_handles(void);
static void fake_free(void *);
#define lookup_functions fake_lookup_functions
#define free_library_handles fake_free_library_handles
#define free fake_free
#ifndef PRODUCTION_INCLUDE
#define PRODUCTION_INCLUDE "production-thread-error.inc"
#endif
#include PRODUCTION_INCLUDE
#undef lookup_functions
#undef free_library_handles
#undef free
#define CHECK(x) do { if (!(x)) { fprintf(stderr, "FAIL %s:%d: %s\n", __FILE__, __LINE__, #x); fflush(stderr); exit(1); } } while (0)
#define THREADS 8
#define HAMMER_ITERATIONS 400

static volatile LONG lookups, library_frees, lookup_should_fail, frees_total;
static __declspec(thread) void *last_freed_here;
static int passed;
static const DWORD codes[THREADS] = { ERROR_FILE_NOT_FOUND, ERROR_PATH_NOT_FOUND, ERROR_ACCESS_DENIED,
    ERROR_INVALID_HANDLE, ERROR_NOT_ENOUGH_MEMORY, ERROR_INVALID_DATA, ERROR_GEN_FAILURE, ERROR_DEVICE_NOT_CONNECTED };

static int fake_lookup_functions(void) {
    InterlockedIncrement(&lookups);
    Sleep(20); /* Widen the first-use window so unserialised initialisation would overlap. */
    if (lookup_should_fail) { SetLastError(ERROR_MOD_NOT_FOUND); return -1; }
    return 0;
}
static void fake_free_library_handles(void) { InterlockedIncrement(&library_frees); }
static void fake_free(void *pointer) {
    if (pointer) { InterlockedIncrement(&frees_total); last_freed_here = pointer; }
    free(pointer);
}

/* What the Windows loader does for a DLL when a thread exits. The patched DllMain
 * is not linked into this test executable's entry point, so threads call it. */
static void thread_exit_hook(void) {
#ifndef BASELINE_THREAD_EXPECT_FAILURE
    CHECK(DllMain(NULL, DLL_THREAD_DETACH, NULL) == TRUE);
#else
    register_global_error(NULL);
#endif
}

static void own_text(wchar_t *buffer, size_t count, int index) { swprintf(buffer, count, L"thread %d private error", index); }
static void expect_winapi(const wchar_t *op, DWORD code) {
    wchar_t prefix[64];
    const wchar_t *text = hid_error(NULL);
    swprintf(prefix, 64, L"%ls: (0x%08X) ", op, code);
    CHECK(wcsncmp(text, prefix, wcslen(prefix)) == 0);
    CHECK(wcslen(text) > wcslen(prefix)); /* FormatMessage text follows; no CR/LF tail. */
    CHECK(text[wcslen(text) - 1] != L'\n' && text[wcslen(text) - 1] != L'\r');
}

/* 1. Writers take turns; every thread then reads concurrently. With one shared
 * pointer (upstream) every reader sees the LAST writer's text and this fails with
 * exit 1. Writes are ordered so the upstream control fails deterministically on the
 * assertion rather than by heap corruption. */
static HANDLE turns[THREADS + 1], all_written;
static unsigned __stdcall ordered_writer(void *argument) {
    int index = (int)(INT_PTR)argument;
    wchar_t mine[64];
    own_text(mine, 64, index);
    CHECK(WaitForSingleObject(turns[index], 5000) == WAIT_OBJECT_0);
    register_global_error(mine);
    CHECK(SetEvent(turns[index + 1]));
    CHECK(WaitForSingleObject(all_written, 5000) == WAIT_OBJECT_0);
    CHECK(wcscmp(hid_error(NULL), mine) == 0); /* Each thread sees its own error text. */
    SetLastError(codes[index]);
    register_global_winapi_error(L"ordered");
    expect_winapi(L"ordered", codes[index]);
    thread_exit_hook();
    CHECK(wcscmp(hid_error(NULL), L"Success") == 0);
    return 0;
}
static void run_threads(unsigned (__stdcall *body)(void *)) {
    HANDLE threads[THREADS];
    for (int i = 0; i < THREADS; i++) {
        threads[i] = (HANDLE)_beginthreadex(NULL, 0, body, (void *)(INT_PTR)i, 0, NULL);
        CHECK(threads[i] != NULL);
    }
    CHECK(WaitForMultipleObjects(THREADS, threads, TRUE, 60000) == WAIT_OBJECT_0);
    for (int i = 0; i < THREADS; i++) {
        DWORD code = 99;
        CHECK(GetExitCodeThread(threads[i], &code) && code == 0);
        CHECK(CloseHandle(threads[i]));
    }
}
static void test_ordered_writes_then_concurrent_reads(void) {
    for (int i = 0; i <= THREADS; i++) { turns[i] = CreateEventW(NULL, TRUE, FALSE, NULL); CHECK(turns[i] != NULL); }
    all_written = CreateEventW(NULL, TRUE, FALSE, NULL); CHECK(all_written != NULL);
    HANDLE threads[THREADS];
    for (int i = 0; i < THREADS; i++) {
        threads[i] = (HANDLE)_beginthreadex(NULL, 0, ordered_writer, (void *)(INT_PTR)i, 0, NULL);
        CHECK(threads[i] != NULL);
    }
    CHECK(SetEvent(turns[0]));
    CHECK(WaitForSingleObject(turns[THREADS], 5000) == WAIT_OBJECT_0);
    CHECK(SetEvent(all_written));
    CHECK(WaitForMultipleObjects(THREADS, threads, TRUE, 10000) == WAIT_OBJECT_0);
    for (int i = 0; i < THREADS; i++) CHECK(CloseHandle(threads[i]));
    for (int i = 0; i <= THREADS; i++) CHECK(CloseHandle(turns[i]));
    CHECK(CloseHandle(all_written));
    passed++;
}

#ifndef BASELINE_THREAD_EXPECT_FAILURE
/* 2. Every thread hammers the global-error writers/readers at once, including
 * hid_init's reset (what every hid_enumerate/hid_open_path does on entry). */
static volatile LONG hammer_ready;
static HANDLE hammer_go;
static unsigned __stdcall hammer(void *argument) {
    int index = (int)(INT_PTR)argument;
    wchar_t mine[64];
    own_text(mine, 64, index);
    InterlockedIncrement(&hammer_ready);
    CHECK(WaitForSingleObject(hammer_go, 5000) == WAIT_OBJECT_0);
    for (int i = 0; i < HAMMER_ITERATIONS; i++) {
        register_global_error(mine);
        CHECK(wcscmp(hid_error(NULL), mine) == 0);
        SetLastError(codes[(index + i) % THREADS]);
        register_global_winapi_error(L"open_device");
        expect_winapi(L"open_device", codes[(index + i) % THREADS]);
        CHECK(hid_init() == 0);
        CHECK(wcscmp(hid_error(NULL), L"Success") == 0);
        register_global_error(mine);
        register_global_error(NULL);
        CHECK(wcscmp(hid_error(NULL), L"Success") == 0);
        register_global_error(mine);
    }
    CHECK(wcscmp(hid_error(NULL), mine) == 0);
    thread_exit_hook();
    return 0;
}
static void test_concurrent_hammer(void) {
    hammer_ready = 0;
    hammer_go = CreateEventW(NULL, TRUE, FALSE, NULL); CHECK(hammer_go != NULL);
    HANDLE threads[THREADS];
    for (int i = 0; i < THREADS; i++) {
        threads[i] = (HANDLE)_beginthreadex(NULL, 0, hammer, (void *)(INT_PTR)i, 0, NULL);
        CHECK(threads[i] != NULL);
    }
    while (hammer_ready < THREADS) Sleep(1);
    CHECK(SetEvent(hammer_go));
    CHECK(WaitForMultipleObjects(THREADS, threads, TRUE, 120000) == WAIT_OBJECT_0);
    for (int i = 0; i < THREADS; i++) {
        DWORD code = 99;
        CHECK(GetExitCodeThread(threads[i], &code) && code == 0);
        CHECK(CloseHandle(threads[i]));
    }
    CHECK(CloseHandle(hammer_go));
    passed++;
}

/* 3. Concurrent first use resolves the libraries exactly once. */
static HANDLE init_go;
static volatile LONG init_ready, init_failures;
static unsigned __stdcall first_init(void *argument) {
    (void)argument;
    InterlockedIncrement(&init_ready);
    CHECK(WaitForSingleObject(init_go, 5000) == WAIT_OBJECT_0);
    if (hid_init() != 0) InterlockedIncrement(&init_failures);
    CHECK(wcscmp(hid_error(NULL), L"Success") == 0);
    thread_exit_hook();
    return 0;
}
static void test_concurrent_first_initialisation(void) {
    CHECK(hid_exit() == 0); /* Fresh state; the hammer already initialised once. */
    CHECK(hidapi_initialized == FALSE);
    lookups = 0; init_ready = 0; init_failures = 0;
    init_go = CreateEventW(NULL, TRUE, FALSE, NULL); CHECK(init_go != NULL);
    HANDLE threads[THREADS];
    for (int i = 0; i < THREADS; i++) {
        threads[i] = (HANDLE)_beginthreadex(NULL, 0, first_init, NULL, 0, NULL);
        CHECK(threads[i] != NULL);
    }
    while (init_ready < THREADS) Sleep(1);
    CHECK(SetEvent(init_go));
    CHECK(WaitForMultipleObjects(THREADS, threads, TRUE, 10000) == WAIT_OBJECT_0);
    for (int i = 0; i < THREADS; i++) CHECK(CloseHandle(threads[i]));
    CHECK(CloseHandle(init_go));
    CHECK(lookups == 1); CHECK(init_failures == 0); CHECK(hidapi_initialized == TRUE);
    LONG before = library_frees;
    CHECK(hid_exit() == 0); CHECK(library_frees == before + 1); CHECK(hidapi_initialized == FALSE);
    passed++;
}

/* 4. A failed initialisation reports on the failing thread only. */
static unsigned __stdcall failing_init(void *argument) {
    (void)argument;
    CHECK(hid_init() == -1);
    expect_winapi(L"resolve DLL functions", ERROR_MOD_NOT_FOUND);
    thread_exit_hook();
    return 0;
}
static void test_failed_initialisation_is_thread_local(void) {
    register_global_error(L"main thread text");
    lookup_should_fail = 1;
    HANDLE thread = (HANDLE)_beginthreadex(NULL, 0, failing_init, NULL, 0, NULL); CHECK(thread != NULL);
    CHECK(WaitForSingleObject(thread, 5000) == WAIT_OBJECT_0); CHECK(CloseHandle(thread));
    lookup_should_fail = 0;
    CHECK(hidapi_initialized == FALSE);
    CHECK(wcscmp(hid_error(NULL), L"main thread text") == 0);
    CHECK(hid_init() == 0); CHECK(wcscmp(hid_error(NULL), L"Success") == 0);
    passed++;
}

/* 5. The thread-exit hook frees exactly the exiting thread's string. */
static void *worker_string;
static unsigned __stdcall exiting_worker(void *argument) {
    (void)argument;
    register_global_error(L"worker text");
    worker_string = (void *)hid_error(NULL);
    last_freed_here = NULL;
    CHECK(DllMain(NULL, DLL_THREAD_ATTACH, NULL) == TRUE);
    CHECK(DllMain(NULL, DLL_PROCESS_ATTACH, NULL) == TRUE);
    CHECK(DllMain(NULL, DLL_PROCESS_DETACH, (LPVOID)1) == TRUE); /* Process termination: no free. */
    CHECK(last_freed_here == NULL); CHECK(hid_error(NULL) == worker_string);
    CHECK(DllMain(NULL, DLL_THREAD_DETACH, NULL) == TRUE);
    CHECK(last_freed_here == worker_string);
    CHECK(wcscmp(hid_error(NULL), L"Success") == 0);
    return 0;
}
static void test_thread_exit_hook_frees_only_the_exiting_thread(void) {
    register_global_error(L"main keeps this");
    const wchar_t *main_string = hid_error(NULL);
    LONG before = frees_total;
    HANDLE thread = (HANDLE)_beginthreadex(NULL, 0, exiting_worker, NULL, 0, NULL); CHECK(thread != NULL);
    CHECK(WaitForSingleObject(thread, 5000) == WAIT_OBJECT_0);
    DWORD code = 99; CHECK(GetExitCodeThread(thread, &code) && code == 0); CHECK(CloseHandle(thread));
    CHECK(frees_total == before + 1);
    CHECK(hid_error(NULL) == main_string); CHECK(wcscmp(main_string, L"main keeps this") == 0);
    /* FreeLibrary (DLL_PROCESS_DETACH with reserved == NULL) frees the unloading thread's string. */
    last_freed_here = NULL;
    CHECK(DllMain(NULL, DLL_PROCESS_DETACH, NULL) == TRUE);
    CHECK(last_freed_here == main_string); CHECK(wcscmp(hid_error(NULL), L"Success") == 0);
    /* A thread that never set an error frees nothing. */
    last_freed_here = NULL; before = frees_total;
    CHECK(DllMain(NULL, DLL_THREAD_DETACH, NULL) == TRUE);
    CHECK(frees_total == before && last_freed_here == NULL);
    passed++;
}
#endif

int main(void) {
    _CrtSetDbgFlag(_CRTDBG_ALLOC_MEM_DF | _CRTDBG_CHECK_ALWAYS_DF);
    _CrtSetReportMode(_CRT_ERROR, _CRTDBG_MODE_FILE); _CrtSetReportFile(_CRT_ERROR, _CRTDBG_FILE_STDERR);
    _CrtSetReportMode(_CRT_ASSERT, _CRTDBG_MODE_FILE); _CrtSetReportFile(_CRT_ASSERT, _CRTDBG_FILE_STDERR);
    _CrtSetReportMode(_CRT_WARN, _CRTDBG_MODE_FILE); _CrtSetReportFile(_CRT_WARN, _CRTDBG_FILE_STDERR);
#if defined(BASELINE_THREAD_EXPECT_FAILURE)
    test_ordered_writes_then_concurrent_reads();
    return 99; /* Original shared pointer must fail the own-text assertion with exit 1. */
#else
    _CrtMemState start, end, difference;
    _CrtMemCheckpoint(&start);
    test_ordered_writes_then_concurrent_reads();
    test_concurrent_hammer();
    test_concurrent_first_initialisation();
    test_failed_initialisation_is_thread_local();
    test_thread_exit_hook_frees_only_the_exiting_thread();
    CHECK(_CrtCheckMemory());
    _CrtMemCheckpoint(&end);
    /* Every thread's string was released by the exit hook; nothing leaked. */
    CHECK(!_CrtMemDifference(&difference, &start, &end) || difference.lCounts[_NORMAL_BLOCK] == 0);
    printf("{\"passed\":%d,\"failed\":0,\"hardware\":false,\"production_bodies_extracted\":true,\"debug_heap_checked\":true}\n", passed);
    return 0;
#endif
}
