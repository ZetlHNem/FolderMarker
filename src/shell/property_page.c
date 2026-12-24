// FolderMarker native Shell property page extension.
// The page is added to the classic Windows folder Properties dialog and reads
// the note saved in desktop.ini by FolderMarker.
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <shlobj.h>
#include <shellapi.h>
#include <commctrl.h>
#include <wchar.h>
#include "folder_note_store.h"

static const GUID IID_IUnknown_Local =
    {0x00000000, 0x0000, 0x0000, {0xC0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x46}};
static const GUID IID_IShellExtInit_Local =
    {0x000214E8, 0x0000, 0x0000, {0xC0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x46}};
static const GUID IID_IShellPropSheetExt_Local =
    {0x000214E9, 0x0000, 0x0000, {0xC0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x46}};

#define PROP_LABEL_ID 1001
#define PROP_BOX_ID   1003
#define PROP_STATE_ID 1004
#define PROP_PREVIEW_ID 1005
#define PROP_HELP_ID    1006

typedef struct PropObject PropObject;
typedef struct PropInitIface PropInitIface;
typedef struct PropSheetIface PropSheetIface;
typedef struct PropPageData PropPageData;
typedef struct PropInitVtbl
{
    HRESULT (STDMETHODCALLTYPE *QueryInterface)(PropInitIface *, REFIID, void **);
    ULONG   (STDMETHODCALLTYPE *AddRef)(PropInitIface *);
    ULONG   (STDMETHODCALLTYPE *Release)(PropInitIface *);
    HRESULT (STDMETHODCALLTYPE *Initialize)(PropInitIface *, PCIDLIST_ABSOLUTE, IDataObject *, HKEY);
} PropInitVtbl;

typedef struct PropSheetVtbl
{
    HRESULT (STDMETHODCALLTYPE *QueryInterface)(PropSheetIface *, REFIID, void **);
    ULONG   (STDMETHODCALLTYPE *AddRef)(PropSheetIface *);
    ULONG   (STDMETHODCALLTYPE *Release)(PropSheetIface *);
    HRESULT (STDMETHODCALLTYPE *AddPages)(PropSheetIface *, LPFNADDPROPSHEETPAGE, LPARAM);
    HRESULT (STDMETHODCALLTYPE *ReplacePage)(PropSheetIface *, UINT, LPFNADDPROPSHEETPAGE, LPARAM);
} PropSheetVtbl;

struct PropInitIface
{
    const PropInitVtbl *vtbl;
    PropObject *owner;
};


struct PropSheetIface
{
    const PropSheetVtbl *vtbl;
    PropObject *owner;
};

struct PropObject
{
    PropInitIface init;
    PropSheetIface sheet;
    LONG ref;
    wchar_t path[MAX_PATH];
};

struct PropPageData
{
    wchar_t *note;
    DLGTEMPLATE *template_data;
};

static wchar_t *prop_alloc_copy(const wchar_t *source)
{
    if (!source) return NULL;
    size_t chars = wcslen(source) + 1;
    wchar_t *copy = (wchar_t *)CoTaskMemAlloc(chars * sizeof(wchar_t));
    if (!copy) return NULL;
    memcpy(copy, source, chars * sizeof(wchar_t));
    return copy;
}

static wchar_t *prop_ini_path(const wchar_t *folder)
{
    if (!folder || !*folder) return NULL;
    size_t chars = wcslen(folder);
    int add_slash = folder[chars - 1] != L'\\' && folder[chars - 1] != L'/';
    size_t total = chars + (size_t)add_slash + 11 + 1;
    wchar_t *path = (wchar_t *)CoTaskMemAlloc(total * sizeof(wchar_t));
    if (!path) return NULL;
    memcpy(path, folder, chars * sizeof(wchar_t));
    size_t at = chars;
    if (add_slash) path[at++] = L'\\';
    memcpy(path + at, L"desktop.ini", 11 * sizeof(wchar_t));
    path[at + 11] = 0;
    return path;
}

static int prop_load_note(const wchar_t *folder, wchar_t **out_note)
{
    if (!out_note) return 0;
    *out_note = NULL;
    if (!folder || !*folder || GetFileAttributesW(folder) == INVALID_FILE_ATTRIBUTES)
        return 0;

    wchar_t note[4096];
    int show_info_tip = 0;
    int show_property_page = 0;
    if (!fm_note_store_read(folder, note, sizeof(note) / sizeof(note[0]),
                            &show_info_tip, &show_property_page)
        || !show_property_page || !note[0])
        return 0;

    *out_note = prop_alloc_copy(note);
    return *out_note != NULL;
}

static DLGTEMPLATE *prop_create_template(void)
{
    const size_t bytes = sizeof(DLGTEMPLATE) + 3 * sizeof(WORD);
    DLGTEMPLATE *template_data = (DLGTEMPLATE *)CoTaskMemAlloc(bytes);
    if (!template_data) return NULL;
    ZeroMemory(template_data, bytes);
    template_data->style = WS_CHILD;
    template_data->dwExtendedStyle = 0;
    template_data->cdit = 0;
    template_data->x = 0;
    template_data->y = 0;
    template_data->cx = 250;
    template_data->cy = 150;
    WORD *cursor = (WORD *)(template_data + 1);
    *cursor++ = 0; // no menu
    *cursor++ = 0; // default dialog class
    *cursor = 0;   // no dialog title; the property tab supplies its title
    return template_data;
}

static HBRUSH prop_page_background_brush(void)
{
    /* Windows property pages use a slightly lighter page surface than the
       surrounding dialog face. This matches the native Previous Versions page. */
    static HBRUSH brush = NULL;
    if (!brush) brush = CreateSolidBrush(RGB(249, 249, 249));
    return brush;
}

static void prop_apply_font(HWND control)
{
    if (!control) return;
    SendMessageW(control, WM_SETFONT,
        (WPARAM)GetStockObject(DEFAULT_GUI_FONT), TRUE);
}

static int prop_note_height(HWND hwnd, int text_width)
{
    PropPageData *data = (PropPageData *)GetWindowLongPtrW(hwnd, DWLP_USER);
    if (!data || !data->note || !data->note[0]) return 0;

    HDC dc = GetDC(hwnd);
    if (!dc) return 0;
    HFONT font = (HFONT)GetStockObject(DEFAULT_GUI_FONT);
    HFONT old_font = (HFONT)SelectObject(dc, font);
    RECT text_rect = { 0, 0, text_width, 0 };
    DrawTextW(dc, data->note, -1, &text_rect,
        DT_LEFT | DT_TOP | DT_WORDBREAK | DT_EDITCONTROL |
        DT_NOPREFIX | DT_EXPANDTABS | DT_CALCRECT);
    SelectObject(dc, old_font);
    ReleaseDC(hwnd, dc);
    return text_rect.bottom;
}

static void prop_layout(HWND hwnd)
{
    RECT client;
    if (!GetClientRect(hwnd, &client)) return;

    int width = client.right - client.left;
    int height = client.bottom - client.top;
    int margin = 16;
    int content_width = width - margin * 2;
    if (content_width < 100) content_width = 100;

    /* Keep the note editor close to the amount of text it contains. The rest
       of the page is used for a useful, readable display preview instead of
       making a short note sit in a very tall empty box. */
    int help_y = 34;
    int label_y = 59;
    int box_y = 78;
    int text_width = content_width - 18;
    if (text_width < 40) text_width = 40;
    int box_height = prop_note_height(hwnd, text_width) + 18;
    if (box_height < 58) box_height = 58;
    if (box_height > 124) box_height = 124;

    int state_y = box_y + box_height + 10;
    int preview_y = state_y + 26;
    int preview_height = 148;
    int available_preview = height - preview_y - 14;
    if (available_preview < preview_height) preview_height = available_preview;
    if (preview_height < 118) preview_height = 118;

    HWND label = GetDlgItem(hwnd, PROP_LABEL_ID);
    HWND help = GetDlgItem(hwnd, PROP_HELP_ID);
    HWND box = GetDlgItem(hwnd, PROP_BOX_ID);
    HWND state = GetDlgItem(hwnd, PROP_STATE_ID);
    HWND preview = GetDlgItem(hwnd, PROP_PREVIEW_ID);

    if (label) MoveWindow(label, margin, label_y, content_width, 20, TRUE);
    if (help) MoveWindow(help, margin, help_y, content_width, 20, TRUE);
    if (box) MoveWindow(box, margin, box_y, content_width, box_height, TRUE);
    if (state) MoveWindow(state, margin, state_y, content_width, 20, TRUE);
    if (preview) MoveWindow(preview, margin, preview_y, content_width, preview_height, TRUE);
}
static INT_PTR CALLBACK prop_page_proc(HWND hwnd, UINT message, WPARAM wparam, LPARAM lparam)
{
    PropPageData *data = (PropPageData *)GetWindowLongPtrW(hwnd, DWLP_USER);
    if (message == WM_INITDIALOG)
    {
        PROPSHEETPAGEW *page = (PROPSHEETPAGEW *)lparam;
        data = page ? (PropPageData *)page->lParam : NULL;
        SetWindowLongPtrW(hwnd, DWLP_USER, (LONG_PTR)data);

        /* The note is a flat, compact read-only view. The lower preview panel
           gives the user the two actual places where the note is displayed. */
        HWND label = CreateWindowExW(0, L"STATIC", L"备注内容：",
            WS_CHILD | WS_VISIBLE | SS_LEFT | SS_NOPREFIX, 0, 0, 0, 0, hwnd,
            (HMENU)(INT_PTR)PROP_LABEL_ID, NULL, NULL);
        HWND help = CreateWindowExW(0, L"STATIC",
            L"文件夹备注会显示在悬停提示和资源管理器的备注列中。",
            WS_CHILD | WS_VISIBLE | SS_LEFT | SS_NOPREFIX, 0, 0, 0, 0, hwnd,
            (HMENU)(INT_PTR)PROP_HELP_ID, NULL, NULL);
        HWND box = CreateWindowExW(0, L"STATIC", NULL,
            WS_CHILD | WS_VISIBLE | SS_OWNERDRAW, 0, 0, 0, 0, hwnd,
            (HMENU)(INT_PTR)PROP_BOX_ID, NULL, NULL);
        HWND state = CreateWindowExW(0, L"STATIC", L"显示效果：",
            WS_CHILD | WS_VISIBLE | SS_LEFT | SS_NOPREFIX, 0, 0, 0, 0, hwnd,
            (HMENU)(INT_PTR)PROP_STATE_ID, NULL, NULL);
        HWND preview = CreateWindowExW(0, L"STATIC", NULL,
            WS_CHILD | WS_VISIBLE | SS_OWNERDRAW, 0, 0, 0, 0, hwnd,
            (HMENU)(INT_PTR)PROP_PREVIEW_ID, NULL, NULL);

        prop_apply_font(label);
        prop_apply_font(help);
        prop_apply_font(box);
        prop_apply_font(state);
        prop_apply_font(preview);
        SetFocus(hwnd);
        prop_layout(hwnd);
        return TRUE;
    }

    if (message == WM_SIZE)
    {
        prop_layout(hwnd);
        return TRUE;
    }

    if (message == WM_DRAWITEM)
    {
        DRAWITEMSTRUCT *item = (DRAWITEMSTRUCT *)lparam;
        if (!item) return FALSE;

        PropPageData *page = (PropPageData *)GetWindowLongPtrW(
            GetParent(item->hwndItem), DWLP_USER);
        const wchar_t *note = page && page->note ? page->note : L"";

        if (item->CtlID == PROP_BOX_ID)
        {
            HBRUSH fill = CreateSolidBrush(RGB(255, 255, 255));
            HBRUSH border = CreateSolidBrush(RGB(128, 128, 128));
            FillRect(item->hDC, &item->rcItem, fill);
            FrameRect(item->hDC, &item->rcItem, border);
            DeleteObject(border);
            DeleteObject(fill);

            if (note[0])
            {
                RECT text_rect = item->rcItem;
                text_rect.left += 9;
                text_rect.top += 8;
                text_rect.right -= 9;
                text_rect.bottom -= 8;
                SetBkMode(item->hDC, TRANSPARENT);
                SetTextColor(item->hDC, GetSysColor(COLOR_WINDOWTEXT));
                HFONT font = (HFONT)GetStockObject(DEFAULT_GUI_FONT);
                HFONT old_font = (HFONT)SelectObject(item->hDC, font);
                DrawTextW(item->hDC, note, -1, &text_rect,
                    DT_LEFT | DT_TOP | DT_WORDBREAK | DT_EDITCONTROL |
                    DT_NOPREFIX | DT_EXPANDTABS);
                SelectObject(item->hDC, old_font);
            }
            return TRUE;
        }

        if (item->CtlID == PROP_PREVIEW_ID)
        {
            HBRUSH fill = CreateSolidBrush(RGB(255, 255, 255));
            HBRUSH border = CreateSolidBrush(RGB(208, 208, 208));
            FillRect(item->hDC, &item->rcItem, fill);
            FrameRect(item->hDC, &item->rcItem, border);
            DeleteObject(border);
            DeleteObject(fill);

            RECT area = item->rcItem;
            area.left += 12;
            area.right -= 12;
            area.top += 10;

            SetBkMode(item->hDC, TRANSPARENT);
            SetTextColor(item->hDC, GetSysColor(COLOR_WINDOWTEXT));
            HFONT normal = (HFONT)GetStockObject(DEFAULT_GUI_FONT);
            LOGFONTW logfont;
            HFONT bold = NULL;
            if (GetObjectW(normal, sizeof(logfont), &logfont) == sizeof(logfont))
            {
                logfont.lfWeight = FW_SEMIBOLD;
                bold = CreateFontIndirectW(&logfont);
            }
            HFONT old_font = (HFONT)SelectObject(item->hDC, bold ? bold : normal);

            RECT title = area;
            title.bottom = title.top + 20;
            DrawTextW(item->hDC, L"实际显示内容", -1, &title,
                DT_LEFT | DT_TOP | DT_NOPREFIX | DT_SINGLELINE);
            SelectObject(item->hDC, old_font);

            HFONT row_font = normal;
            old_font = (HFONT)SelectObject(item->hDC, row_font);
            int row_top = area.top + 30;
            int row_height = 28;
            int value_left = area.left + 86;

            RECT hover_label = { area.left, row_top, value_left - 10, row_top + row_height };
            RECT hover_value = { value_left, row_top, area.right, row_top + row_height };
            RECT column_label = { area.left, row_top + row_height + 1,
                value_left - 10, row_top + row_height * 2 + 1 };
            RECT column_value = { value_left, row_top + row_height + 1,
                area.right, row_top + row_height * 2 + 1 };
            DrawTextW(item->hDC, L"悬停提示", -1, &hover_label,
                DT_LEFT | DT_VCENTER | DT_NOPREFIX | DT_SINGLELINE);
            DrawTextW(item->hDC, L"备注列", -1, &column_label,
                DT_LEFT | DT_VCENTER | DT_NOPREFIX | DT_SINGLELINE);

            wchar_t hover_text[8192];
            wchar_t column_text[8192];
            wsprintfW(hover_text, L"备注：%s", note);
            wsprintfW(column_text, L"%s", note);
            DrawTextW(item->hDC, hover_text, -1, &hover_value,
                DT_LEFT | DT_VCENTER | DT_NOPREFIX | DT_SINGLELINE | DT_END_ELLIPSIS);
            DrawTextW(item->hDC, column_text, -1, &column_value,
                DT_LEFT | DT_VCENTER | DT_NOPREFIX | DT_SINGLELINE | DT_END_ELLIPSIS);

            HPEN line_pen = CreatePen(PS_SOLID, 1, RGB(232, 232, 232));
            HPEN old_pen = (HPEN)SelectObject(item->hDC, line_pen);
            MoveToEx(item->hDC, area.left, row_top + row_height, NULL);
            LineTo(item->hDC, area.right, row_top + row_height);
            SelectObject(item->hDC, old_pen);
            DeleteObject(line_pen);

            int info_top = row_top + row_height * 2 + 10;
            RECT info = { area.left, info_top, area.right, info_top + 20 };
            SetTextColor(item->hDC, RGB(96, 96, 96));
            DrawTextW(item->hDC,
                L"悬停提示：鼠标停留时显示    备注列：详细信息视图显示",
                -1, &info, DT_LEFT | DT_TOP | DT_NOPREFIX | DT_SINGLELINE | DT_END_ELLIPSIS);
            SelectObject(item->hDC, old_font);
            if (bold) DeleteObject(bold);
            return TRUE;
        }
    }

    if (message == WM_CTLCOLORSTATIC)
    {
        HWND control = (HWND)lparam;
        if (control)
        {
            int id = GetDlgCtrlID(control);
            HDC dc = (HDC)wparam;
            if (id == PROP_LABEL_ID || id == PROP_HELP_ID ||
                id == PROP_STATE_ID)
            {
                SetBkMode(dc, TRANSPARENT);
                SetTextColor(dc, id == PROP_HELP_ID
                    ? RGB(96, 96, 96) : GetSysColor(COLOR_WINDOWTEXT));
                return (INT_PTR)prop_page_background_brush();
            }
        }
    }

    if (message == WM_CTLCOLORDLG)
        return (INT_PTR)prop_page_background_brush();

    if (message == WM_NOTIFY)
    {
        NMHDR *header = (NMHDR *)lparam;
        if (header && header->code == PSN_APPLY)
        {
            SetWindowLongPtrW(hwnd, DWLP_MSGRESULT, PSNRET_NOERROR);
            return TRUE;
        }
    }

    (void)wparam;
    (void)data;
    return FALSE;
}
static void prop_page_free(PropPageData *data)
{
    if (!data) return;
    if (data->note) CoTaskMemFree(data->note);
    if (data->template_data) CoTaskMemFree(data->template_data);
    CoTaskMemFree(data);
}

static UINT CALLBACK prop_page_callback(HWND hwnd, UINT message,
                                        LPPROPSHEETPAGEW page_data)
{
    (void)hwnd;
    if (message == PSPCB_RELEASE && page_data)
        prop_page_free((PropPageData *)page_data->lParam);
    return 1;
}

static HRESULT prop_add_page(PropObject *object,
                             LPFNADDPROPSHEETPAGE add_page, LPARAM lparam)
{
    if (!object || !add_page || !object->path[0]) return E_INVALIDARG;

    PropPageData *data = (PropPageData *)CoTaskMemAlloc(sizeof(PropPageData));
    if (!data) return E_OUTOFMEMORY;
    ZeroMemory(data, sizeof(*data));
    if (!prop_load_note(object->path, &data->note))
    {
        prop_page_free(data);
        return S_FALSE;
    }
    data->template_data = prop_create_template();
    if (!data->template_data)
    {
        prop_page_free(data);
        return E_OUTOFMEMORY;
    }

    PROPSHEETPAGEW page_data;
    ZeroMemory(&page_data, sizeof(page_data));
    page_data.dwSize = sizeof(page_data);
    page_data.dwFlags = PSP_DLGINDIRECT | PSP_USETITLE | PSP_USECALLBACK;
    page_data.pszTitle = L"备注";
    page_data.pResource = data->template_data;
    page_data.pfnDlgProc = prop_page_proc;
    page_data.lParam = (LPARAM)data;
    page_data.pfnCallback = prop_page_callback;

    HPROPSHEETPAGE page = CreatePropertySheetPageW(&page_data);
    if (!page)
    {
        prop_page_free(data);
        return HRESULT_FROM_WIN32(GetLastError());
    }
    if (!add_page(page, lparam))
    {
        DestroyPropertySheetPage(page);
        return E_FAIL;
    }
    return S_OK;
}

static PropObject *prop_from_init(PropInitIface *self)
{
    return self ? self->owner : NULL;
}

static PropObject *prop_from_sheet(PropSheetIface *self)
{
    return self ? self->owner : NULL;
}

static ULONG prop_addref(PropObject *object)
{
    return (ULONG)InterlockedIncrement(&object->ref);
}

static ULONG prop_release(PropObject *object)
{
    LONG count = InterlockedDecrement(&object->ref);
    if (count == 0) CoTaskMemFree(object);
    return (ULONG)count;
}

static HRESULT STDMETHODCALLTYPE prop_init_qi(PropInitIface *self, REFIID riid, void **out);
static HRESULT STDMETHODCALLTYPE prop_sheet_qi(PropSheetIface *self, REFIID riid, void **out);

static ULONG STDMETHODCALLTYPE prop_init_addref(PropInitIface *self)
{
    return prop_addref(prop_from_init(self));
}

static ULONG STDMETHODCALLTYPE prop_init_release(PropInitIface *self)
{
    return prop_release(prop_from_init(self));
}

static ULONG STDMETHODCALLTYPE prop_sheet_addref(PropSheetIface *self)
{
    return prop_addref(prop_from_sheet(self));
}

static ULONG STDMETHODCALLTYPE prop_sheet_release(PropSheetIface *self)
{
    return prop_release(prop_from_sheet(self));
}

static void prop_set_path(PropObject *object, const wchar_t *path)
{
    if (!object) return;
    object->path[0] = 0;
    if (!path || !*path) return;
    wcsncpy(object->path, path, MAX_PATH - 1);
    object->path[MAX_PATH - 1] = 0;
}

static HRESULT STDMETHODCALLTYPE prop_init_initialize(PropInitIface *self,
                                                       PCIDLIST_ABSOLUTE pidl_folder,
                                                       IDataObject *data_object,
                                                       HKEY key)
{
    (void)key;
    PropObject *object = prop_from_init(self);
    if (!object) return E_NOINTERFACE;

    wchar_t path[MAX_PATH];
    path[0] = 0;

    /* Prefer the selected item from the data object. Some folder property
       sheets do not provide CF_HDROP; in that form Windows supplies the
       selected directory as pidlFolder, so use it as a safe fallback. */
    if (data_object)
    {
        FORMATETC format;
        STGMEDIUM medium;
        ZeroMemory(&format, sizeof(format));
        ZeroMemory(&medium, sizeof(medium));
        format.cfFormat = CF_HDROP;
        format.dwAspect = DVASPECT_CONTENT;
        format.lindex = -1;
        format.tymed = TYMED_HGLOBAL;
        if (SUCCEEDED(data_object->lpVtbl->GetData(data_object, &format, &medium)))
        {
            HDROP drop = (HDROP)GlobalLock(medium.hGlobal);
            if (drop)
            {
                UINT count = DragQueryFileW(drop, 0xFFFFFFFF, NULL, 0);
                if (count == 1)
                    DragQueryFileW(drop, 0, path, MAX_PATH);
                GlobalUnlock(medium.hGlobal);
            }
            ReleaseStgMedium(&medium);
        }
    }

    if (!path[0] && pidl_folder)
        SHGetPathFromIDListW(pidl_folder, path);
    DWORD attributes = path[0] ? GetFileAttributesW(path) : INVALID_FILE_ATTRIBUTES;
    if (attributes == INVALID_FILE_ATTRIBUTES || !(attributes & FILE_ATTRIBUTE_DIRECTORY))
        return S_FALSE;
    prop_set_path(object, path);
    return S_OK;
}

static HRESULT STDMETHODCALLTYPE prop_sheet_add_pages(PropSheetIface *self,
                                                       LPFNADDPROPSHEETPAGE add_page,
                                                       LPARAM lparam)
{
    return prop_add_page(prop_from_sheet(self), add_page, lparam);
}

static HRESULT STDMETHODCALLTYPE prop_sheet_replace_page(PropSheetIface *self,
                                                          UINT page_id,
                                                          LPFNADDPROPSHEETPAGE add_page,
                                                          LPARAM lparam)
{
    (void)self;
    (void)page_id;
    (void)add_page;
    (void)lparam;
    return E_NOTIMPL;
}

static const PropInitVtbl g_prop_init_vtbl =
{
    prop_init_qi, prop_init_addref, prop_init_release, prop_init_initialize
};

static const PropSheetVtbl g_prop_sheet_vtbl =
{
    prop_sheet_qi, prop_sheet_addref, prop_sheet_release,
    prop_sheet_add_pages, prop_sheet_replace_page
};

static HRESULT STDMETHODCALLTYPE prop_init_qi(PropInitIface *self, REFIID riid, void **out)
{
    if (!out) return E_POINTER;
    *out = NULL;
    PropObject *object = prop_from_init(self);
    if (!object) return E_NOINTERFACE;
    if (IsEqualIID(riid, &IID_IUnknown_Local) || IsEqualIID(riid, &IID_IShellExtInit_Local))
        *out = &object->init;
    else if (IsEqualIID(riid, &IID_IShellPropSheetExt_Local))
        *out = &object->sheet;
    else
        return E_NOINTERFACE;
    prop_addref(object);
    return S_OK;
}

static HRESULT STDMETHODCALLTYPE prop_sheet_qi(PropSheetIface *self, REFIID riid, void **out)
{
    if (!out) return E_POINTER;
    *out = NULL;
    PropObject *object = prop_from_sheet(self);
    if (!object) return E_NOINTERFACE;
    if (IsEqualIID(riid, &IID_IUnknown_Local) || IsEqualIID(riid, &IID_IShellPropSheetExt_Local))
        *out = &object->sheet;
    else if (IsEqualIID(riid, &IID_IShellExtInit_Local))
        *out = &object->init;
    else
        return E_NOINTERFACE;
    prop_addref(object);
    return S_OK;
}

HRESULT property_create_instance(REFIID riid, void **out)
{
    if (!out) return E_POINTER;
    *out = NULL;
    PropObject *object = (PropObject *)CoTaskMemAlloc(sizeof(PropObject));
    if (!object) return E_OUTOFMEMORY;
    ZeroMemory(object, sizeof(*object));
    object->init.vtbl = &g_prop_init_vtbl;
    object->init.owner = object;
    object->sheet.vtbl = &g_prop_sheet_vtbl;
    object->sheet.owner = object;
    object->ref = 1;
    HRESULT hr = prop_init_qi(&object->init, riid, out);
    prop_release(object);
    return hr;
}
