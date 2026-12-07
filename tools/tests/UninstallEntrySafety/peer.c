#include <windows.h>
#include <wchar.h>

// Fake installed component. Only writes into its own isolated test directory.
int WINAPI WinMain(HINSTANCE a, HINSTANCE b, LPSTR c, int d)
{
    wchar_t path[32768], cwd[32768], code[16];
    GetModuleFileNameW(NULL, path, 32768);
    wchar_t *slash = wcsrchr(path, L'\\');
    if (!slash) return 99;
    wcscpy(slash + 1, L"capture.txt");
    HANDLE file = CreateFileW(path, GENERIC_WRITE, 0, NULL, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, NULL);
    if (file == INVALID_HANDLE_VALUE) return 98;
    DWORD written;
    LPWSTR command = GetCommandLineW();
    WriteFile(file, command, (DWORD)(wcslen(command) * 2), &written, NULL);
    WriteFile(file, L"\n", 2, &written, NULL);
    GetCurrentDirectoryW(32768, cwd);
    WriteFile(file, cwd, (DWORD)(wcslen(cwd) * 2), &written, NULL);
    CloseHandle(file);
    return GetEnvironmentVariableW(L"FM_UNINSTALL_TEST_EXIT", code, 16) ? _wtoi(code) : 0;
}
