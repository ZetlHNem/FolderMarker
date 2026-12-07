// Source-artwork maintenance only: npm's @resvg/resvg-js, or its absolute module
// directory as argv[2]. Normal ICO generation uses the checked-in PNG renders.
const fs = require('node:fs');
const path = require('node:path');
const { Resvg } = require(process.argv[2] || '@resvg/resvg-js');
const source = path.resolve(__dirname, '..', 'icons', 'src', 'fluent-menu');
for (const name of ['palette', 'clear']) {
  for (const style of ['color', 'white', 'black']) {
    const stem = path.join(source, `${name}-${style}`);
    const renderer = new Resvg(fs.readFileSync(stem + '.svg'), {
      fitTo: { mode: 'width', value: 256 },
    });
    fs.writeFileSync(stem + '.png', renderer.render().asPng());
  }
}
console.log('Rendered six 256px menu source PNGs');
