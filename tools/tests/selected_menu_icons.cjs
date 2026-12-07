// Read actual shipped ICO frames. No settings, registry or installation writes.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { Resvg } = require('../../build/menu-design-tools/node_modules/@resvg/resvg-js');
const root = path.resolve(__dirname, '../..');
const source = path.join(root, 'icons/src/fluent-menu');
const sizes = [16,20,24,32,40,48,64,128,256];
const artwork = name => fs.readFileSync(path.join(source, name + '.svg'), 'utf8');
const render = (svg,size) => new Resvg(svg,{fitTo:{mode:'width',value:size}}).render();
const assets = {
  'palette-color-dark': 'icons/submenu/palette-color-dark.ico',
  'palette-color-light': 'icons/submenu/palette-color-light.ico',
  'palette-white': 'icons/submenu/palette-white.ico',
  'palette-black': 'icons/submenu/palette-black.ico',
  'custom-color': 'icons/custom.ico',
  'custom-white': 'icons/submenu/custom-white.ico',
  'custom-black': 'icons/submenu/custom-black.ico',
};
let checked = 0;
for(const [name,file] of Object.entries(assets)) {
  const data = fs.readFileSync(path.join(root,file));
  assert.equal(data.readUInt16LE(0),0);
  assert.equal(data.readUInt16LE(2),1);
  assert.equal(data.readUInt16LE(4),sizes.length);
  let expectedOffset = 6 + 16*sizes.length;
  for(const [i,size] of sizes.entries()) {
    const entry = 6 + i*16;
    assert.equal(data[entry] || 256,size);
    assert.equal(data[entry+1] || 256,size);
    assert.equal(data.readUInt16LE(entry+4),1);
    assert.equal(data.readUInt16LE(entry+6),32);
    const length = data.readUInt32LE(entry+8), offset = data.readUInt32LE(entry+12);
    assert.equal(offset,expectedOffset);
    assert.ok(offset+length<=data.length);
    const actual = data.subarray(offset,offset+length);
    assert.equal(actual.readUInt32BE(16),size);
    assert.equal(actual.readUInt32BE(20),size);
    assert.ok(actual.equals(render(artwork(name),size).asPng()),`${name} ${size}px differs from source`);
    expectedOffset += length;
    checked++;
  }
  assert.equal(expectedOffset,data.length);
}
assert.ok(fs.readFileSync(path.join(root,'icons/palette.ico')).equals(fs.readFileSync(path.join(root,assets['palette-color-light']))),'default fallback must be L');
for(const names of [['palette-color-light','palette-color-dark','palette-white','palette-black'],['custom-color','custom-white','custom-black']]) {
  for(const size of sizes) {
    const reference = render(artwork(names[0]),size).pixels;
    for(const name of names.slice(1)) {
      const current = render(artwork(name),size).pixels;
      for(let i=3;i<reference.length;i+=4) assert.equal(current[i],reference[i],`${name}: alpha changed at ${size}px`);
    }
  }
}
// Review images are optional, but when available pin the selected appearance.
for(const [name,review] of [
  ['palette-color-dark','round3/H-palette.svg'],
  ['palette-color-light','round3/L-palette.svg'],
  ['custom-color','A-custom.svg'],
]) {
  const approved = path.join(root,'verify_shots/menu-redesign-20261204',review);
  if(!fs.existsSync(approved)) { console.log('SKIP optional review reference: '+review); continue; }
  for(const size of sizes) assert.ok(render(artwork(name),size).asPng().equals(render(fs.readFileSync(approved,'utf8'),size).asPng()),`${name} differs from approved ${review} at ${size}px`);
}
console.log(`PASS: ${checked} ICO frames match SVGs; fallback L, all style silhouettes and available approved A/H/L references verified.`);
