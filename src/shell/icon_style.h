#ifndef FM_ICON_STYLE_H
#define FM_ICON_STYLE_H
/* Same persisted values as Services/IconStylePolicy.cs; keep old 0/1/2 meanings. */
static int fm_validate_icon_style(int value)
{
    return value >= 0 && value <= 3 ? value : 0;
}
static int fm_resolve_icon_style(int choice, int dark)
{
    choice = fm_validate_icon_style(choice);
    return choice == 3 ? (dark ? 1 : 2) : choice;
}
/* Palette-only exception: 1 = H for a dark menu, 2 = L for a light menu.
   Explicit white/black choices keep their detailed neutral artwork. */
static int fm_palette_theme(int choice, int dark)
{
    choice = fm_validate_icon_style(choice);
    return choice == 0 || choice == 3 ? (dark ? 1 : 2) : 0;
}
#endif
