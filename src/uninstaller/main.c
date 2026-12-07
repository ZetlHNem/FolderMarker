#ifndef UNICODE
#define UNICODE
#endif
#include <windows.h>
#include <shellapi.h>
#include <wchar.h>

// Native entry point: no .NET or WinUI dependency until the installed app starts.
// Always use the sibling executable, never a PATH lookup or another installation.
static int fail(const wchar_t *message, DWORD error, BOOL quiet)
{
    if (!quiet) {
        wchar_t detail[1024] = L"";
        wchar_t text[2048];
        if (error) FormatMessageW(FORMAT_MESSAGE_FROM_SYSTEM | FORMAT_MESSAGE_IGNORE_INSERTS,
            NULL, error, 0, detail, 1024, NULL);
        _snwprintf(text, 2048, L"%ls\n\n%ls\n请保留现有标记数据，用最新版安装包修复安装后再重试卸载。",
            message, detail);
        text[2047] = 0;
        MessageBoxW(NULL, text, L"文件夹标记 · 无法卸载", MB_OK | MB_ICONERROR);
    }
    return error ? (int)error : 1;
}

int WINAPI WinMain(HINSTANCE instance, HINSTANCE previous, LPSTR commandLine, int show)
{
    (void)instance; (void)previous; (void)commandLine; (void)show;
    int argc = 0;
    LPWSTR *argv = CommandLineToArgvW(GetCommandLineW(), &argc);
    if (!argv) return fail(L"无法读取卸载参数。", GetLastError(), FALSE);
    BOOL quiet = argc == 2 && (!_wcsicmp(argv[1], L"--quiet") || !_wcsicmp(argv[1], L"/quiet"));
    BOOL valid = argc == 1 || quiet;
    LocalFree(argv);
    if (!valid) return fail(L"卸载参数无效。支持：Uninstall.exe 或 Uninstall.exe --quiet。", ERROR_BAD_ARGUMENTS, FALSE);

    wchar_t exe[32768], directory[32768], args[32768];
    DWORD length = GetModuleFileNameW(NULL, exe, 32768);
    if (!length || length >= 32768) return fail(L"无法确定卸载程序所在目录。", ERROR_FILENAME_EXCED_RANGE, quiet);
    wchar_t *slash = wcsrchr(exe, L'\\');
    if (!slash) return fail(L"卸载程序路径无效。", ERROR_BAD_PATHNAME, quiet);
    *slash = 0;
    wcscpy(directory, exe);
    if (wcslen(directory) + 48 >= 32768) return fail(L"安装路径过长。", ERROR_FILENAME_EXCED_RANGE, quiet);
    wcscat(exe, L"\\FolderMarker.exe");
    DWORD attributes = GetFileAttributesW(exe);
    if (attributes == INVALID_FILE_ATTRIBUTES || (attributes & FILE_ATTRIBUTE_DIRECTORY))
        return fail(L"安装目录中缺少 FolderMarker.exe。请将卸载程序保留在安装目录内运行。", ERROR_FILE_NOT_FOUND, quiet);
    _snwprintf(args, 32768, L"\"%ls\" uninstall%ls", exe, quiet ? L" --quiet" : L"");

    STARTUPINFOW startup = {0};
    PROCESS_INFORMATION process = {0};
    startup.cb = sizeof(startup);
    if (!CreateProcessW(exe, args, NULL, NULL, FALSE, 0, NULL, directory, &startup, &process))
        return fail(L"无法启动卸载组件。", GetLastError(), quiet);
    CloseHandle(process.hThread);
    DWORD wait = WaitForSingleObject(process.hProcess, INFINITE);
    DWORD code = 1;
    BOOL readCode = wait == WAIT_OBJECT_0 && GetExitCodeProcess(process.hProcess, &code);
    DWORD error = readCode ? 0 : GetLastError();
    CloseHandle(process.hProcess);
    if (!readCode) return fail(L"无法取得卸载结果。", error, quiet);
    // Quiet mode propagates failure without showing UI. The child owns normal UI.
    if (code && !quiet) return fail(L"卸载组件未能正常完成。", code, FALSE);
    return (int)code;
}
