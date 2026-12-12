/* Hardware-free Win32 ownership regressions. Generated HIDAPI snippets and
 * this harness use LICENSE-bsd.txt. No device handle or protocol I/O is used. */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <process.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <stdint.h>
#define HID_API_EXPORT
#define HID_API_CALL
struct hid_device_info;
typedef struct hid_device_ hid_device;
static void register_winapi_error(hid_device *, const WCHAR *);
static void register_string_error(hid_device *, const WCHAR *);
static void hid_free_enumeration(struct hid_device_info *);
static BOOL fake_WriteFile(HANDLE, const void *, DWORD, LPDWORD, LPOVERLAPPED);
static DWORD fake_WaitForSingleObject(HANDLE, DWORD);
static BOOL fake_GetOverlappedResult(HANDLE, LPOVERLAPPED, LPDWORD, BOOL);
static BOOL fake_CancelIoEx(HANDLE, LPOVERLAPPED);
static BOOL fake_CancelIo(HANDLE);
static BOOL fake_ResetEvent(HANDLE);
static BOOL fake_CloseHandle(HANDLE);
static void fake_free(void *);
#define WriteFile fake_WriteFile
#define WaitForSingleObject fake_WaitForSingleObject
#define GetOverlappedResult fake_GetOverlappedResult
#define CancelIoEx fake_CancelIoEx
#define CancelIo fake_CancelIo
#define ResetEvent fake_ResetEvent
#define CloseHandle fake_CloseHandle
#define free fake_free
#ifndef PRODUCTION_INCLUDE
#define PRODUCTION_INCLUDE "production-lifetime.inc"
#endif
#include PRODUCTION_INCLUDE
#undef WriteFile
#undef WaitForSingleObject
#undef GetOverlappedResult
#undef CancelIoEx
#undef CancelIo
#undef ResetEvent
#undef CloseHandle
#undef free
#define CHECK(x) do { if (!(x)) { fprintf(stderr, "FAIL %s:%d: %s\n", __FILE__, __LINE__, #x); exit(1); } } while (0)
#define PENDING_STATUS ((ULONG_PTR)0x103)
enum TestMode { Immediate, ImmediateFail, Partial, Delayed, TimeoutSuccess, TimeoutAborted, WaitFailed, CancelRace, CancelFails, Unplug };
static enum TestMode mode;
static hid_device *active;
static volatile LONG pending_read, pending_write, frees, closes, cancellations, drains, resets, waits, cross_thread_cancel;
static DWORD issuer, reported_error;
static int passed;
static HANDLE drain_entered, drain_release;
static BOOL hold_drain;
static void complete_io(LPOVERLAPPED ol) {
    if (ol == &active->ol) InterlockedExchange(&pending_read, 0);
    else { CHECK(ol == &active->write_ol); InterlockedExchange(&pending_write, 0); }
    ol->Internal = 0;
}
static void setup(enum TestMode selected) {
    mode = selected;
    pending_read = pending_write = frees = closes = cancellations = drains = resets = waits = cross_thread_cancel = 0;
    reported_error = ERROR_SUCCESS; issuer = GetCurrentThreadId(); hold_drain = FALSE;
    active = (hid_device *)calloc(1, sizeof(*active)); CHECK(active != NULL);
    active->device_handle = (HANDLE)(uintptr_t)30;
    active->ol.hEvent = (HANDLE)(uintptr_t)10;
    active->write_ol.hEvent = (HANDLE)(uintptr_t)20;
    active->input_report_length = active->output_report_length = 64;
    active->read_buf = (char *)malloc(64); CHECK(active->read_buf != NULL);
    active->write_timeout_ms = 1000;
}
static BOOL fake_ResetEvent(HANDLE event) { CHECK(event == active->write_ol.hEvent); InterlockedIncrement(&resets); return TRUE; }
static BOOL fake_WriteFile(HANDLE file, const void *data, DWORD size, LPDWORD bytes, LPOVERLAPPED ol) {
    CHECK(file == active->device_handle); CHECK(data != NULL); CHECK(size >= 64); CHECK(ol == &active->write_ol);
    CHECK(pending_write == 0);
#ifndef BASELINE_EXPECT_FAILURE
    CHECK(resets > 0);
#endif
    if (mode == ImmediateFail) { SetLastError(ERROR_DEVICE_NOT_CONNECTED); return FALSE; }
    if (mode == Immediate) { *bytes = size; return TRUE; }
    InterlockedExchange(&pending_write, 1); ol->Internal = PENDING_STATUS;
    SetLastError(ERROR_IO_PENDING); return FALSE;
}
static DWORD fake_WaitForSingleObject(HANDLE event, DWORD timeout) {
    CHECK(event == active->write_ol.hEvent); CHECK(timeout == active->write_timeout_ms); InterlockedIncrement(&waits);
    if (mode == Delayed || mode == Partial || mode == Unplug) { complete_io(&active->write_ol); return WAIT_OBJECT_0; }
    if (mode == WaitFailed) { SetLastError(ERROR_INVALID_HANDLE); return WAIT_FAILED; }
    return WAIT_TIMEOUT;
}
static BOOL fake_CancelIoEx(HANDLE file, LPOVERLAPPED ol) {
    CHECK(file == active->device_handle); CHECK(ol == &active->ol || ol == &active->write_ol);
    InterlockedIncrement(&cancellations);
    if (GetCurrentThreadId() != issuer) InterlockedIncrement(&cross_thread_cancel);
    /* The cancellation request deliberately does NOT complete the I/O. */
    if (mode == CancelRace) { complete_io(ol); SetLastError(ERROR_NOT_FOUND); return FALSE; }
    if (mode == CancelFails) { SetLastError(ERROR_NOT_SUPPORTED); return FALSE; }
    return TRUE;
}
static BOOL fake_CancelIo(HANDLE file) {
    CHECK(file == active->device_handle);
    if (GetCurrentThreadId() == issuer) { InterlockedExchange(&pending_read, 0); InterlockedExchange(&pending_write, 0); }
    return TRUE;
}
static BOOL fake_GetOverlappedResult(HANDLE file, LPOVERLAPPED ol, LPDWORD bytes, BOOL wait) {
    CHECK(file == active->device_handle);
    if (wait) {
        InterlockedIncrement(&drains);
        if (hold_drain) { CHECK(SetEvent(drain_entered)); CHECK(WaitForSingleObject(drain_release, 2000) == WAIT_OBJECT_0); }
        complete_io(ol);
    } else CHECK(pending_write == 0);
    *bytes = mode == Partial ? 7 : 64;
    if (mode == TimeoutAborted) { SetLastError(ERROR_OPERATION_ABORTED); return FALSE; }
    if (mode == Unplug) { SetLastError(ERROR_DEVICE_NOT_CONNECTED); return FALSE; }
    return TRUE;
}
static BOOL fake_CloseHandle(HANDLE handle) {
    CHECK(handle == active->ol.hEvent || handle == active->write_ol.hEvent || handle == active->device_handle);
    CHECK(pending_read == 0 && pending_write == 0); InterlockedIncrement(&closes); return TRUE;
}
static void fake_free(void *pointer) { CHECK(pending_read == 0 && pending_write == 0); if (pointer) InterlockedIncrement(&frees); free(pointer); }
static void register_winapi_error(hid_device *device, const WCHAR *label) { CHECK(device == active); CHECK(label != NULL); reported_error = GetLastError(); }
static void register_string_error(hid_device *device, const WCHAR *label) { CHECK(device == active); (void)label; }
static void hid_free_enumeration(struct hid_device_info *info) { CHECK(info == NULL); }
static void dispose_device(void) { hid_close(active); active = NULL; CHECK(closes == 3); CHECK(frees == 2); }
static void test_write(enum TestMode selected, int expected, DWORD error) {
    unsigned char report[64] = { 0x02 };
    setup(selected);
    CHECK(hid_write(active, report, sizeof(report)) == expected);
    /* This is the managed fixed-scope boundary: no pending input access may escape. */
    CHECK(pending_write == 0); CHECK(active->write_pending == FALSE);
    if (error != ERROR_SUCCESS) CHECK(reported_error == error);
    if (selected == TimeoutSuccess || selected == TimeoutAborted || selected == WaitFailed || selected == CancelRace || selected == CancelFails)
        CHECK(cancellations == 1 && drains == 1);
    dispose_device(); passed++;
}
static unsigned __stdcall close_on_other_thread(void *unused) { (void)unused; hid_close(active); return 0; }
static void test_cross_thread_close(BOOL read, BOOL write) {
    setup(Delayed);
    active->read_pending = read; active->write_pending = write;
    pending_read = read; pending_write = write;
    if (read) active->ol.Internal = PENDING_STATUS;
    if (write) active->write_ol.Internal = PENDING_STATUS;
    drain_entered = CreateEventW(NULL, TRUE, FALSE, NULL);
    drain_release = CreateEventW(NULL, TRUE, FALSE, NULL);
    CHECK(drain_entered && drain_release); hold_drain = TRUE;
    HANDLE thread = (HANDLE)_beginthreadex(NULL, 0, close_on_other_thread, NULL, 0, NULL); CHECK(thread != NULL);
    CHECK(WaitForSingleObject(drain_entered, 2000) == WAIT_OBJECT_0);
    /* CancelIoEx has returned but actual completion is still blocked. */
    CHECK(frees == 0 && closes == 0); CHECK(pending_read || pending_write);
    CHECK(SetEvent(drain_release)); CHECK(WaitForSingleObject(thread, 2000) == WAIT_OBJECT_0);
    CHECK(cross_thread_cancel == (LONG)(read + write)); CHECK(drains == (LONG)(read + write));
    CHECK(pending_read == 0 && pending_write == 0); CHECK(closes == 3 && frees == 2);
    CHECK(CloseHandle(thread)); CHECK(CloseHandle(drain_entered)); CHECK(CloseHandle(drain_release)); active = NULL; passed++;
}
static volatile LONG write_returned;
static unsigned __stdcall blocked_write(void *unused) {
    unsigned char report[64] = { 0x02 }; (void)unused;
    CHECK(hid_write(active, report, sizeof(report)) == -1);
    CHECK(pending_write == 0); InterlockedExchange(&write_returned, 1); return 0;
}
static void test_timeout_cannot_return_before_completion(enum TestMode selected) {
    setup(selected); write_returned = 0;
    drain_entered = CreateEventW(NULL, TRUE, FALSE, NULL);
    drain_release = CreateEventW(NULL, TRUE, FALSE, NULL);
    CHECK(drain_entered && drain_release); hold_drain = TRUE;
    HANDLE thread = (HANDLE)_beginthreadex(NULL, 0, blocked_write, NULL, 0, NULL); CHECK(thread != NULL);
    CHECK(WaitForSingleObject(drain_entered, 2000) == WAIT_OBJECT_0);
    CHECK(cancellations == 1 && pending_write == 1); CHECK(write_returned == 0);
    CHECK(closes == 0 && frees == 0);
    CHECK(SetEvent(drain_release)); CHECK(WaitForSingleObject(thread, 2000) == WAIT_OBJECT_0);
    CHECK(write_returned == 1 && pending_write == 0 && active->write_pending == FALSE);
    CHECK(reported_error == ERROR_TIMEOUT);
    CHECK(CloseHandle(thread)); CHECK(CloseHandle(drain_entered)); CHECK(CloseHandle(drain_release));
    hold_drain = FALSE;
    /* The same OVERLAPPED/event can now safely service the next report. */
    mode = Immediate; unsigned char report[64] = { 0x02 };
    CHECK(hid_write(active, report, sizeof(report)) == 64); CHECK(resets == 2);
    dispose_device(); passed++;
}
int main(void) {
#if defined(BASELINE_CLOSE_EXPECT_FAILURE)
    test_cross_thread_close(TRUE, FALSE);
    return 99;
#elif defined(BASELINE_EXPECT_FAILURE)
    test_write(TimeoutSuccess, -1, ERROR_SUCCESS);
    return 99; /* Original must fail the pending-write ownership assertion. */
#else
    (void)fake_CancelIo;
    test_write(Immediate, 64, ERROR_SUCCESS);
    test_write(ImmediateFail, -1, ERROR_DEVICE_NOT_CONNECTED);
    test_write(Partial, 7, ERROR_SUCCESS);
    test_write(Delayed, 64, ERROR_SUCCESS);
    test_write(TimeoutSuccess, -1, ERROR_TIMEOUT);
    test_write(TimeoutAborted, -1, ERROR_TIMEOUT);
    test_write(WaitFailed, -1, ERROR_INVALID_HANDLE);
    test_write(CancelRace, -1, ERROR_TIMEOUT);
    test_write(CancelFails, -1, ERROR_TIMEOUT);
    test_write(Unplug, -1, ERROR_DEVICE_NOT_CONNECTED);
    test_cross_thread_close(TRUE, FALSE);
    test_cross_thread_close(FALSE, TRUE);
    test_cross_thread_close(TRUE, TRUE);
    test_timeout_cannot_return_before_completion(TimeoutAborted);
    test_timeout_cannot_return_before_completion(CancelFails);
    hid_close(NULL); passed++;
    printf("{\"passed\":%d,\"failed\":0,\"hardware\":false,\"production_bodies_extracted\":true}\n", passed);
    return 0;
#endif
}