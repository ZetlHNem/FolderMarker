// Save public upstream color references for review artwork.
const fs = require('node:fs');
const path = require('node:path');
const out = path.resolve(__dirname, '../verify_shots/menu-redesign-20261204/research');
fs.mkdirSync(out, { recursive: true });
const references = [
  ['fluent-colors', 'https://raw.githubusercontent.com/microsoft/fluentui/master/packages/tokens/src/global/colors.ts'],
  ['fluent', 'https://raw.githubusercontent.com/microsoft/fluentui/master/packages/tokens/src/global/colorPalette.ts'],
  ['radix', 'https://raw.githubusercontent.com/radix-ui/colors/main/src/light.ts'],
  ['tailwind', 'https://raw.githubusercontent.com/tailwindlabs/tailwindcss/v3.4.17/src/public/colors.js'],
  ['ant', 'https://raw.githubusercontent.com/ant-design/ant-design-colors/master/src/presets.ts'],
  ['material-red', 'https://raw.githubusercontent.com/mui/material-ui/master/packages/mui-material/src/colors/red.js'],
  ['material-purple', 'https://raw.githubusercontent.com/mui/material-ui/master/packages/mui-material/src/colors/purple.js'],
  ['material-blue', 'https://raw.githubusercontent.com/mui/material-ui/master/packages/mui-material/src/colors/blue.js'],
  ['material-amber', 'https://raw.githubusercontent.com/mui/material-ui/master/packages/mui-material/src/colors/amber.js'],
  ['material-green', 'https://raw.githubusercontent.com/mui/material-ui/master/packages/mui-material/src/colors/green.js'],
  ['atlassian', 'https://atlassian.design/foundations/color/'],
  ['radix-docs', 'https://www.radix-ui.com/colors/docs/palette-composition/understanding-the-scale'],
];
(async () => {
  const results = await Promise.allSettled(references.map(async ([name,url]) => {
    const response = await fetch(url, { signal: AbortSignal.timeout(25000) });
    if (!response.ok) throw new Error(`${name}: HTTP ${response.status}`);
    const content = await response.text();
    fs.writeFileSync(path.join(out, name + (name === 'atlassian' || name.endsWith('docs') ? '.html' : '.txt')),content);
    console.log(`${name}: ${response.status}, ${content.length} chars, ${response.url}`);
    return {name, url: response.url, chars: content.length};
  }));
  const manifest = results.map((r,i) => r.status === 'fulfilled' ? r.value : {name:references[i][0],url:references[i][1],error:String(r.reason)});
  fs.writeFileSync(path.join(out,'sources.json'), JSON.stringify(manifest,null,2));
  for (const r of results) if (r.status === 'rejected') console.log(String(r.reason));
})();
