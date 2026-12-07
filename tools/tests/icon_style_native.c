#include <stdio.h>
#include "../../src/shell/icon_style.h"
int main(void)
{
    int choices[] = {-1, 0, 1, 2, 3, 4, 999};
    int failed = 0;
    for (int i = 0; i < 7; i++) {
        int choice = choices[i];
        int valid = choice >= 0 && choice <= 3 ? choice : 0;
        for (int dark = 0; dark <= 1; dark++) {
            int expected = valid == 3 ? (dark ? 1 : 2) : valid;
            if (fm_resolve_icon_style(choice, dark) != expected) failed++;
            int palette = valid == 0 || valid == 3 ? (dark ? 1 : 2) : 0;
            if (fm_palette_theme(choice, dark) != palette) failed++;
        }
    }
    printf("Native icon policy: 28 checks, %d failures\n", failed);
    return failed ? 1 : 0;
}
