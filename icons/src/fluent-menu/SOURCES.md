# Selected menu artwork: custom A, palette H/L, clear E

These are project adaptations, not official Microsoft Color icons.

- Palette: Microsoft Fluent UI System Icons, Color 24 Filled.
  https://github.com/microsoft/fluentui-system-icons/blob/main/assets/Color/SVG/ic_fluent_color_24_filled.svg
- Eraser (`clear`): Microsoft Fluent UI System Icons, Eraser 24 Filled.
  https://github.com/microsoft/fluentui-system-icons/blob/main/assets/Eraser/SVG/ic_fluent_eraser_24_filled.svg
- Upstream icon license: MIT, https://github.com/microsoft/fluentui-system-icons/blob/main/LICENSE
- H paint colors: Microsoft Fluent UI global color tokens (red, purple, blue,
  yellow, seafoam primary).
  https://github.com/microsoft/fluentui/blob/master/packages/tokens/src/global/colors.ts
- L paint colors: Atlassian accent subtle background tokens (red, purple,
  blue, yellow, green).
  https://atlassian.design/foundations/color/
- Clear E inspiration (unchanged): Rosé Pine Dawn.
  https://github.com/rose-pine/palette

The user selected H for dark Windows menu backgrounds and L for light ones.
`selected-colors.json` records the approved values. The board, gradients and
color combination are project adaptations. The palette retains the Fluent
exterior and five spaced, solid paint dots. Custom A is an original gold folder
with a blue photo card; `custom-color.svg` is its authoritative source.
Custom A is used only by the folder context menu. Window title bars use the
shared application artwork (`app-1024.png` / `app.ico`).

Run `node tools/build_selected_menu_icons.cjs` with `@resvg/resvg-js` 2.6.2
installed at `build/menu-design-tools`. It generates palette H/L, detailed
neutral palettes, custom A and its neutral variants. ICO sizes are
16/20/24/32/40/48/64/128/256. `palette.ico` is the L fallback. The output includes
SVGs and 256px PNGs here and a comparison at
`verify_shots/menu-selected-HL/selected.png`.

Run `node tools/tests/selected_menu_icons.cjs` to verify the shipped ICO frames,
source rendering, transparent silhouettes and approved reference images.

Clear E keeps its previous pipeline: `python tools/prepare_menu_sources.py`,
`node tools/render_menu_sources.cjs [resvg module path]`, then
`python tools/make_menu_icons.py`. The Python generators only rewrite clear;
palette/manage ICOs are read for the legacy comparison sheet. They must not
replace H/L or custom A.
- Note: Microsoft Fluent UI System Icons, Document Edit 24 Filled.
  https://github.com/microsoft/fluentui-system-icons/blob/main/assets/Document%20Edit/SVG/ic_fluent_document_edit_24_filled.svg
  The paper and pen paths are retained and recolored for the menu's color,
  white, and black variants. Upstream icon license: MIT.