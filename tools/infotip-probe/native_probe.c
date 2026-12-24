#define WIN32_LEAN_AND_MEAN
#include <initguid.h>
#include <windows.h>
#include <objbase.h>
#include <shlobj.h>
#include <stdio.h>

static const GUID CLSID_InfoTipProbe =
    {0x6F1D3A2B, 0x8C7E, 0x4B1A, {0x9E, 0x25, 0x3D, 0x5C, 0x8A, 0x0F, 0x7B, 0x48}};
static const GUID IID_IQueryInfoProbe =
    {0x00021500, 0x0000, 0x0000, {0xC0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x46}};
static const GUID IID_IPersistFileProbe =
    {0x0000010B, 0x0000, 0x0000, {0xC0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x46}};

typedef struct InfoTipQuery InfoTipQuery;
typedef struct InfoTipQueryVtbl {
    HRESULT (STDMETHODCALLTYPE *QueryInterface)(InfoTipQuery *, REFIID, void **);
    ULONG (STDMETHODCALLTYPE *AddRef)(InfoTipQuery *);
    ULONG (STDMETHODCALLTYPE *Release)(InfoTipQuery *);
    HRESULT (STDMETHODCALLTYPE *GetInfoTip)(InfoTipQuery *, DWORD, LPWSTR *);
    HRESULT (STDMETHODCALLTYPE *GetInfoFlags)(InfoTipQuery *, DWORD *);
} InfoTipQueryVtbl;
struct InfoTipQuery { const InfoTipQueryVtbl *lpVtbl; };

int main(int argc, char **argv)
{
    if (argc != 2) { printf("usage: native_probe.exe <folder>\n"); return 2; }
    wchar_t folder[32768];
    if (!MultiByteToWideChar(CP_UTF8, 0, argv[1], -1, folder,
                             (int)(sizeof(folder) / sizeof(folder[0])))) {
        printf("path conversion failed\n");
        return 2;
    }
    HRESULT hr = CoInitializeEx(NULL, COINIT_APARTMENTTHREADED);
    if (FAILED(hr)) { printf("CoInitializeEx: 0x%08X\n", (unsigned)hr); return 1; }

    IPersistFile *persist = NULL;
    InfoTipQuery *query = NULL;
    LPWSTR tip = NULL;
    hr = CoCreateInstance(&CLSID_InfoTipProbe, NULL, CLSCTX_INPROC_SERVER,
                          &IID_IPersistFileProbe, (void **)&persist);
    printf("CoCreateInstance(IPersistFile): 0x%08X\n", (unsigned)hr);
    if (SUCCEEDED(hr)) {
        hr = persist->lpVtbl->Load(persist, folder, 0);
        printf("IPersistFile.Load: 0x%08X\n", (unsigned)hr);
    }
    if (SUCCEEDED(hr)) {
        hr = persist->lpVtbl->QueryInterface(persist, &IID_IQueryInfoProbe, (void **)&query);
        printf("IPersistFile.QueryInterface(IQueryInfo): 0x%08X\n", (unsigned)hr);
    }
    if (SUCCEEDED(hr)) {
        hr = query->lpVtbl->GetInfoTip(query, 0, &tip);
        wprintf(L"IQueryInfo.GetInfoTip: 0x%08X; Tip=%ls\n", (unsigned)hr, tip ? tip : L"<empty>");
        if (tip) {
            char utf8[4096];
            WideCharToMultiByte(CP_UTF8, 0, tip, -1, utf8, (int)sizeof(utf8), NULL, NULL);
            utf8[sizeof(utf8) - 1] = 0;
            printf("Tip UTF-8: %s\n", utf8);
        }
    }
    if (tip) CoTaskMemFree(tip);
    if (query) query->lpVtbl->Release(query);
    if (persist) persist->lpVtbl->Release(persist);
    CoUninitialize();
    return FAILED(hr) ? 1 : 0;
}
