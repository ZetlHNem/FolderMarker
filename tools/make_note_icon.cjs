'use strict';
const fs = require('fs');
const path = require('path');
const { Resvg } = require('./../build/menu-design-tools/node_modules/@resvg/resvg-js');

const root = path.resolve(__dirname, '..');
const sourcePath = path.join(root, 'icons', 'src', 'fluent-menu', 'document-edit-24-filled.svg');
const source = fs.readFileSync(sourcePath, 'utf8');
const sizes = [16, 20, 24, 32, 40, 48];
const variants = [
  ['color', '#657184'],
  ['white', '#F2F4F7'],
  ['black', '#4B5668'],
];

function render(color, size) {
  const svg = source.replace(/fill="#212121"/g, `fill="${color}"`);
  return new Resvg(svg, { fitTo: { mode: 'width', value: size } }).render().asPng();
}

function writeIco(file, color) {
  const frames = sizes.map(size => render(color, size));
  const header = Buffer.alloc(6 + 16 * frames.length);
  header.writeUInt16LE(0, 0);
  header.writeUInt16LE(1, 2);
  header.writeUInt16LE(frames.length, 4);
  let offset = header.length;
  for (let i = 0; i < frames.length; i++) {
    const entry = 6 + 16 * i;
    const size = sizes[i];
    header[entry] = size === 256 ? 0 : size;
    header[entry + 1] = header[entry];
    header.writeUInt16LE(1, entry + 4);
    header.writeUInt16LE(32, entry + 6);
    header.writeUInt32LE(frames[i].length, entry + 8);
    header.writeUInt32LE(offset, entry + 12);
    offset += frames[i].length;
  }
  fs.writeFileSync(file, Buffer.concat([header, ...frames]));
  console.log(path.relative(root, file) + ': ' + sizes.join('/'));
}

const icons = path.join(root, 'icons');
const submenu = path.join(icons, 'submenu');
for (const [name, color] of variants) {
  const file = name === 'color'
    ? path.join(icons, 'note.ico')
    : path.join(submenu, `note-${name}.ico`);
  writeIco(file, color);
}
