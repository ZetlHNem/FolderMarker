/* Directly test the production COM command. Process creation is intercepted:
   no app, registry registration, Explorer restart or real folder marking. */
#define WIN32_LEAN_AND_MEAN
#include <initguid.h>
#include <windows.h>
#include <shobjidl.h>
#include <stdio.h>
#include <wchar.h>

static int launches, launch_ok = 1;
static wchar_t request_path[MAX_PATH];
static BOOL WINAPI fake_process(LPCWSTR app, LPWSTR command, LPSECURITY_ATTRIBUTES pa,
    LPSECURITY_ATTRIBUTES ta, BOOL inherit, DWORD flags, LPVOID env, LPCWSTR dir,
    LPSTARTUPINFOW startup, LPPROCESS_INFORMATION process)
{
    (void)app; (void)pa; (void)ta; (void)inherit; (void)flags; (void)env; (void)dir; (void)startup;
    launches++;
    wchar_t *start = wcsstr(command, L" icon-selection \"");
    if (!start) return FALSE;
    start += wcslen(L" icon-selection \"");
    wcsncpy_s(request_path, MAX_PATH, start, _TRUNCATE);
    wchar_t *end = wcsrchr(request_path, L'"');
    if (end) *end = 0;
    if (!launch_ok) { SetLastError(ERROR_ACCESS_DENIED); return FALSE; }
    process->hThread = CreateEventW(NULL, FALSE, FALSE, NULL);
    process->hProcess = CreateEventW(NULL, FALSE, FALSE, NULL);
    return TRUE;
}
#define CreateProcessW fake_process
#include "../../src/shell/shell_native.c"
#undef CreateProcessW

static const wchar_t *paths[] = { L"C:\\Test Folder\\中文", L"D:\\Other Folder" };
static DWORD selected = 2;
typedef struct { IShellItem iface; int index; } TestItem;
static ULONG STDMETHODCALLTYPE item_release(IShellItem *self) { CoTaskMemFree(self); return 0; }
static HRESULT STDMETHODCALLTYPE item_name(IShellItem *self, SIGDN type, LPWSTR *out)
{
    (void)type;
    return dup_string(paths[((TestItem *)self)->index], out);
}
static IShellItemVtbl item_vtable = { .Release = item_release, .GetDisplayName = item_name };
static HRESULT STDMETHODCALLTYPE selection_count(IShellItemArray *self, DWORD *out)
{ (void)self; *out = selected; return S_OK; }
static HRESULT STDMETHODCALLTYPE selection_item(IShellItemArray *self, DWORD i, IShellItem **out)
{
    (void)self;
    TestItem *item = CoTaskMemAlloc(sizeof(TestItem));
    item->iface.lpVtbl = &item_vtable; item->index = (int)i; *out = &item->iface; return S_OK;
}
static IShellItemArrayVtbl selection_vtable = { .GetCount = selection_count, .GetItemAt = selection_item };
static int check(int condition, const char *message)
{
    printf("%s %s\n", condition ? "PASS" : "FAIL", message);
    return !condition;
}
int main(void)
{
    int failed = 0;
    IShellItemArray array = { &selection_vtable };
    HRESULT hr = run_custom_selection(&array);
    wchar_t content[1024] = {0}; DWORD bytes = 0;
    HANDLE file = CreateFileW(request_path, GENERIC_READ, FILE_SHARE_READ, NULL, OPEN_EXISTING, 0, NULL);
    if (file != INVALID_HANDLE_VALUE) { ReadFile(file, content, sizeof(content) - 2, &bytes, NULL); CloseHandle(file); }
    failed += check(hr == S_OK && launches == 1 && bytes > 2 && content[0] == 0xfeff
        && wcsstr(content + 1, paths[0]) && wcsstr(content + 1, paths[1]), "multi-selection serialized once with Unicode and BOM");
    DeleteFileW(request_path);
    launch_ok = 0;
    hr = run_custom_selection(&array);
    failed += check(FAILED(hr) && GetFileAttributesW(request_path) == INVALID_FILE_ATTRIBUTES, "failed process launch removes its request");
    int before = launches; selected = 4097;
    failed += check(FAILED(run_custom_selection(&array)) && launches == before, "over-limit selection cannot launch");
    selected = 2; paths[1] = L"D:\\bad\npath";
    failed += check(FAILED(run_custom_selection(&array)) && launches == before, "newline path cannot split request records");
    Factory factory = { &g_factoryVtbl, 1, VERB_COUNT };
    Cmd *classic = NULL;
    hr = fac_create(&factory, NULL, &IID_IExplorerCommandLocal, (void **)&classic);
    int flags = -1, state = -1; GUID canonical;
    int valid = SUCCEEDED(hr) && classic && classic->classic_custom;
    if (valid) valid = cmd_flags(classic, &flags) == S_OK && flags == 0
        && cmd_canonical(classic, &canonical) == S_OK && IsEqualGUID(&canonical, &CLSID_ClassicCustom)
        && cmd_state(classic, &array, FALSE, &state) == S_OK && state == ECS_ENABLED_;
    failed += check(valid, "explicit classic handler stays visible and callable");
    if (classic) cmd_release(classic);
    factory.kind = CUSTOM_VERB;
    Cmd *modern = NULL;
    hr = fac_create(&factory, NULL, &IID_IExplorerCommandLocal, (void **)&modern);
    valid = SUCCEEDED(hr) && modern && cmd_flags(modern, &flags) == E_NOTIMPL
        && cmd_state(modern, &array, FALSE, &state) == S_OK && state == ECS_HIDDEN_;
    failed += check(valid, "automatic modern handler does not duplicate classic entry");
    if (modern) cmd_release(modern);
    printf("RESULT: %d passed / %d failed\n", 6 - failed, failed);
    return failed ? 1 : 0;
}
