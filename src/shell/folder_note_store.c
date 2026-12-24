#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <stdint.h>
#include <stdio.h>
#include <wchar.h>
#include "folder_note_store.h"

#define FM_NOTE_SECTION L"FolderMarkerNote"
#define FM_LEGACY_NOTE_SECTION L"FolderMarkerNoteState"
#define FM_MAX_PATH 32768
#define FM_NOTE_MAX 4096

static int fm_normalize_path(const wchar_t *input, wchar_t *output, DWORD cch)
{
    DWORD length;
    if (!input || !*input || !output || cch < 2) return 0;
    length = GetFullPathNameW(input, cch, output, NULL);
    if (length == 0 || length >= cch) return 0;
    while (length > 3 && (output[length - 1] == L'\\' || output[length - 1] == L'/'))
    {
        output[--length] = 0;
    }
    CharLowerBuffW(output, length);
    return 1;
}

static uint64_t fm_path_hash(const wchar_t *normalized)
{
    uint64_t hash = UINT64_C(14695981039346656037);
    while (normalized && *normalized)
    {
        hash ^= (uint16_t)*normalized++;
        hash *= UINT64_C(1099511628211);
    }
    return hash;
}

static int fm_make_store_path(const wchar_t *folder, wchar_t *out, DWORD cch,
                              wchar_t *normalized, DWORD normalized_cch)
{
    DWORD local_len;
    uint64_t hash;
    if (!fm_normalize_path(folder, normalized, normalized_cch)) return 0;
    local_len = GetEnvironmentVariableW(L"LOCALAPPDATA", out, cch);
    if (local_len == 0 || local_len >= cch) return 0;
    hash = fm_path_hash(normalized);
    if (_snwprintf_s(out + local_len, cch - local_len, _TRUNCATE,
                    L"\\FolderMarker\\notes\\%016llx.ini",
                    (unsigned long long)hash) < 0)
        return 0;
    return 1;
}

static int fm_bool_value(const wchar_t *value, int fallback)
{
    if (value && (*value == L'1' || _wcsicmp(value, L"true") == 0)) return 1;
    if (value && (*value == L'0' || _wcsicmp(value, L"false") == 0)) return 0;
    return fallback;
}

static int fm_read_record(const wchar_t *file, const wchar_t *section,
                          const wchar_t *folder, int require_path,
                          wchar_t *note, size_t note_cch,
                          int *show_info_tip, int *show_property_page)
{
    wchar_t normalized_file[FM_MAX_PATH];
    wchar_t stored_path[FM_MAX_PATH];
    wchar_t stored_note[FM_NOTE_MAX];
    wchar_t enabled[16];
    wchar_t property[16];
    if (!file || !section || !folder || !note || note_cch == 0) return 0;
    if (require_path)
    {
        if (GetPrivateProfileStringW(section, L"Path", L"", stored_path,
                                     (DWORD)(sizeof(stored_path) / sizeof(stored_path[0])), file) == 0)
            return 0;
        if (!fm_normalize_path(stored_path, normalized_file,
                               (DWORD)(sizeof(normalized_file) / sizeof(normalized_file[0]))))
            return 0;
        if (_wcsicmp(normalized_file, folder) != 0) return 0;
    }
    if (GetPrivateProfileStringW(section, L"Note", L"", stored_note,
                                 (DWORD)(sizeof(stored_note) / sizeof(stored_note[0])), file) == 0
        || !stored_note[0])
        return 0;
    GetPrivateProfileStringW(section, L"ShowInfoTip", L"1", enabled,
                             (DWORD)(sizeof(enabled) / sizeof(enabled[0])), file);
    GetPrivateProfileStringW(section, L"ShowPropertyPage", enabled, property,
                             (DWORD)(sizeof(property) / sizeof(property[0])), file);
    lstrcpynW(note, stored_note, (int)note_cch);
    if (show_info_tip) *show_info_tip = fm_bool_value(enabled, 1);
    if (show_property_page) *show_property_page = fm_bool_value(property,
                                                                  show_info_tip ? *show_info_tip : 1);
    return note[0] != 0;
}

int fm_note_store_read(const wchar_t *folder,
                       wchar_t *note, size_t note_cch,
                       int *show_info_tip,
                       int *show_property_page)
{
    wchar_t store_path[FM_MAX_PATH];
    wchar_t normalized[FM_MAX_PATH];
    wchar_t legacy_path[FM_MAX_PATH];
    size_t length;
    if (!note || note_cch == 0) return 0;
    note[0] = 0;
    if (show_info_tip) *show_info_tip = 0;
    if (show_property_page) *show_property_page = 0;
    if (!fm_make_store_path(folder, store_path, (DWORD)(sizeof(store_path) / sizeof(store_path[0])),
                            normalized, (DWORD)(sizeof(normalized) / sizeof(normalized[0]))))
        return 0;
    if (GetFileAttributesW(store_path) != INVALID_FILE_ATTRIBUTES
        && fm_read_record(store_path, FM_NOTE_SECTION, normalized, 1,
                          note, note_cch, show_info_tip, show_property_page))
        return 1;

    length = wcslen(normalized);
    if (length + 12 >= sizeof(legacy_path) / sizeof(legacy_path[0])) return 0;
    memcpy(legacy_path, normalized, length * sizeof(wchar_t));
    legacy_path[length] = 0;
    if (length > 0 && legacy_path[length - 1] != L'\\') legacy_path[length++] = L'\\';
    memcpy(legacy_path + length, L"desktop.ini", 11 * sizeof(wchar_t));
    legacy_path[length + 11] = 0;
    if (GetFileAttributesW(legacy_path) == INVALID_FILE_ATTRIBUTES) return 0;
    return fm_read_record(legacy_path, FM_LEGACY_NOTE_SECTION, normalized, 0,
                          note, note_cch, show_info_tip, show_property_page);
}
