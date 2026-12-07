/* Real Shell classic-menu integration probe; enumerates only, never invokes a command. */
#define COBJMACROS
#define WIN32_LEAN_AND_MEAN
#include <initguid.h>
#include <windows.h>
#include <shellapi.h>
#include <shlobj.h>
#include <shobjidl.h>
#include <stdio.h>
#include <wchar.h>

static int found_custom, found_clear, found_manage;
static void walk(HMENU menu, IContextMenu3 *context, int depth, int marker)
{
    if (depth > 5) return;
    int count = GetMenuItemCount(menu);
    for (int i = 0; i < count; i++)
    {
        wchar_t text[512] = {0};
        GetMenuStringW(menu, (UINT)i, text, 512, MF_BYPOSITION);
        int is_marker = marker || wcsstr(text, L"文件夹标记") != NULL;
        if (is_marker)
        {
            char utf8[2048]; WideCharToMultiByte(CP_UTF8, 0, text, -1, utf8, sizeof(utf8), NULL, NULL);
            printf("%*s%s\n", depth * 2, "", utf8);
            if (wcsstr(text, L"自定义图标")) found_custom++;
            if (wcsstr(text, L"清除标记")) found_clear++;
            if (wcscmp(text, L"管理") == 0) found_manage++;
        }
        HMENU child = GetSubMenu(menu, i);
        if (child && is_marker)
        {
            if (context) { LRESULT ignored; IContextMenu3_HandleMenuMsg2(context, WM_INITMENUPOPUP, (WPARAM)child, MAKELPARAM(i, FALSE), &ignored); }
            walk(child, context, depth + 1, is_marker);
        }
    }
}
int main(void)
{
    int argc = 0;
    wchar_t **argv = CommandLineToArgvW(GetCommandLineW(), &argc);
    if (argc != 2) return 2;
    CoInitializeEx(NULL, COINIT_APARTMENTTHREADED);
    PIDLIST_ABSOLUTE pidl = NULL; IShellFolder *parent = NULL;
    PCUITEMID_CHILD child = NULL; IContextMenu *context = NULL; IContextMenu3 *context3 = NULL;
    HRESULT hr = SHParseDisplayName(argv[1], NULL, &pidl, 0, NULL);
    if (SUCCEEDED(hr)) hr = SHBindToParent(pidl, &IID_IShellFolder, (void **)&parent, &child);
    if (SUCCEEDED(hr)) hr = IShellFolder_GetUIObjectOf(parent, NULL, 1, &child, &IID_IContextMenu, NULL, (void **)&context);
    HMENU menu = CreatePopupMenu();
    if (SUCCEEDED(hr)) hr = IContextMenu_QueryContextMenu(context, menu, 0, 1, 0x7fff, CMF_NORMAL);
    if (SUCCEEDED(hr))
    {
        IContextMenu_QueryInterface(context, &IID_IContextMenu3, (void **)&context3);
        walk(menu, context3, 0, 0);
    }
    printf("RESULT hr=0x%08lx custom=%d clear=%d manage=%d\n", (unsigned long)hr, found_custom, found_clear, found_manage);
    if (context3) IContextMenu3_Release(context3);
    if (context) IContextMenu_Release(context);
    if (parent) IShellFolder_Release(parent);
    if (pidl) CoTaskMemFree(pidl);
    DestroyMenu(menu); CoUninitialize(); LocalFree(argv);
    return SUCCEEDED(hr) && found_custom == 1 && found_clear == 1 && found_manage == 1 ? 0 : 1;
}
