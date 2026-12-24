#ifndef FOLDER_MARKER_FOLDER_NOTE_STORE_H
#define FOLDER_MARKER_FOLDER_NOTE_STORE_H

#include <stddef.h>
#include <wchar.h>

/* Returns 1 when a note record exists for the folder, 0 otherwise. */
int fm_note_store_read(const wchar_t *folder,
                       wchar_t *note, size_t note_cch,
                       int *show_info_tip,
                       int *show_property_page);

#endif
