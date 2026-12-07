// Deterministic vector-to-ICO generation for approved custom A and palette H/L.
// npm.cmd install --prefix build/menu-design-tools --no-save --package-lock=false @resvg/resvg-js@2.6.2
const fs = require('node:fs');
const path = require('node:path');
const { Resvg } = require('../build/menu-design-tools/node_modules/@resvg/resvg-js');
const root = path.resolve(__dirname, '..');
const icons = path.join(root, 'icons');
const source = path.join(icons, 'src/fluent-menu');
const sub = path.join(icons, 'submenu');
const shot = path.join(root, 'verify_shots/menu-selected-HL');
for (const directory of [sub,shot]) fs.mkdirSync(directory,{recursive:true});
const selected = JSON.parse(fs.readFileSync(path.join(source, 'selected-colors.json'),'utf8'));
const silhouette = fs.readFileSync(path.join(source,'palette-color.svg'),'utf8').match(/<path d="([^"]+)"/)[1];
const custom = fs.readFileSync(path.join(source,'custom-color.svg'),'utf8');
const sizes = [16,20,24,32,40,48,64,128,256];
const positions=[[10.5,5.8],[14.8,6.5],[17.7,9.8],[17.8,14.05],[14.8,17.4]];
function mix(hex,amount) {
  const n=parseInt(hex.slice(1),16);
  return '#'+[n>>16,(n>>8)&255,n&255].map(c=>Math.round(amount>=0?c+(255-c)*amount:c*(1+amount)).toString(16).padStart(2,'0')).join('');
}
function gradient(id,colors,x1=4,y1=3,x2=20,y2=21) {
  return `<linearGradient id="${id}" x1="${x1}" y1="${y1}" x2="${x2}" y2="${y2}" gradientUnits="userSpaceOnUse">${colors.map((c,i)=>`<stop offset="${i/(colors.length-1)}" stop-color="${c}"/>`).join('')}</linearGradient>`;
}
function palette(v) {
  return `<svg xmlns="http://www.w3.org/2000/svg" width="24" height="24" viewBox="0 0 24 24"><defs>${gradient('board',v.board)}${positions.map(([x,y],i)=>gradient('dot'+i,[mix(v.dots[i],.07),v.dots[i],mix(v.dots[i],-.12)],x-1.3,y-1.3,x+1.3,y+1.3)).join('')}</defs><path d="${silhouette}" fill="url(#board)" stroke="${v.edge}" stroke-width=".5" stroke-linejoin="round"/><path d="M4.2 6.5c2.8-3.55 7.8-4.5 11.8-2.5" fill="none" stroke="#FFF" stroke-opacity=".27" stroke-width=".55" stroke-linecap="round"/>${positions.map(([x,y],i)=>`<circle cx="${x}" cy="${y+.12}" r="1.47" fill="#152030" opacity=".14"/><circle cx="${x}" cy="${y}" r="1.37" fill="url(#dot${i})"/>`).join('')}</svg>`;
}
function neutralCustom(style) {
  const original=['#F8B34E','#CA651D','#FFDB6D','#EEA42D','#CB6C1F','#A9521C','#60CFFF','#397DE5','#394DB9','#2448A4','#C2F8FA','#FFF4C1'];
  const tones=style==='white'
    ? ['#CDD5E0','#909EAE','#FFFFFF','#DFE5ED','#B6C1CF','#8593A5','#A6B2C4','#68788E','#42536A','#68798F','#EFF4FA','#FFFFFF']
    : ['#667487','#354357','#748195','#4B596E','#2C3A4F','#243145','#A4B0C2','#72819A','#4B5C76','#34455F','#CAD5E5','#E2E9F2'];
  const map=Object.fromEntries(original.map((c,i)=>[c,tones[i]]));
  return custom.replace(/#[0-9A-Fa-f]{6}/g,c=>map[c.toUpperCase()]||c);
}
function png(svg,size) { return new Resvg(svg,{fitTo:{mode:'width',value:size}}).render().asPng(); }
function writeIco(filename,svg) {
  const frames=sizes.map(size=>png(svg,size));
  const header=Buffer.alloc(6+16*sizes.length);
  header.writeUInt16LE(1,2); header.writeUInt16LE(sizes.length,4);
  let offset=header.length;
  frames.forEach((frame,i)=>{
    const entry=6+16*i,size=sizes[i];
    header[entry]=size===256?0:size; header[entry+1]=header[entry];
    header.writeUInt16LE(1,entry+4); header.writeUInt16LE(32,entry+6);
    header.writeUInt32LE(frame.length,entry+8); header.writeUInt32LE(offset,entry+12); offset+=frame.length;
  });
  const data=Buffer.concat([header,...frames]);
  // Validate every ICO entry's bounds and PNG dimensions before publishing.
  frames.forEach((frame,i)=>{
    const entry=6+16*i,off=data.readUInt32LE(entry+12),len=data.readUInt32LE(entry+8);
    if(off+len>data.length || !frame.equals(data.subarray(off,off+len)) || frame.readUInt32BE(16)!==sizes[i] || frame.readUInt32BE(20)!==sizes[i]) throw new Error('Invalid ICO frame');
  });
  fs.writeFileSync(filename,data);
  console.log(path.relative(root,filename)+': '+sizes.join('/'));
}
const artworks={
  'palette-color-dark':palette(selected.dark),
  'palette-color-light':palette(selected.light),
  'palette-white':palette({board:['#FAFCFF','#E8EDF3','#CFD7E2'],edge:'#919EAF',dots:['#657183','#7B8799','#596E85','#4F6277','#8190A3']}),
  'palette-black':palette({board:['#596577','#364357','#222F43'],edge:'#192436',dots:['#C1CAD7','#D9DFE9','#AEBED4','#E9EDF4','#CAD5E3']}),
  'custom-color':custom,
  'custom-white':neutralCustom('white'),
  'custom-black':neutralCustom('black'),
};
for(const [name,art] of Object.entries(artworks)) {
  if(name!=='custom-color') fs.writeFileSync(path.join(source,name+'.svg'),art+'\n');
  fs.writeFileSync(path.join(source,name+'.png'),png(art,256));
  writeIco(path.join(name==='custom-color'?icons:sub,(name==='custom-color'?'custom':name)+'.ico'),art);
}
// Default/fallback artwork is L, matching the light-menu default.
fs.writeFileSync(path.join(source,'palette-color.svg'),artworks['palette-color-light']+'\n');
fs.writeFileSync(path.join(source,'palette-color.png'),png(artworks['palette-color-light'],256));
writeIco(path.join(icons,'palette.ico'),artworks['palette-color-light']);
function embed(art,x,y,size,id) {
  const body=art.replace(/^[\s\S]*?<svg[^>]*>/,'').replace(/<\/svg>\s*$/,'').replace(/id="([^"]+)"/g,`id="${id}-$1"`).replace(/url\(#([^\)]+)\)/g,`url(#${id}-$1)`);
  return `<svg x="${x}" y="${y}" width="${size}" height="${size}" viewBox="0 0 24 24">${body}</svg>`;
}
let content='<rect width="1000" height="368" fill="#EEF1F6"/>';
content+='<text x="28" y="42" font-family="Microsoft YaHei" font-size="24" fill="#24324A">已选方案 · 深色 H / 浅色 L / 自定义 A</text>';
let seq=0;
for(const [col,dark] of [false,true].entries()) {
  const x=24+col*488,bg=dark?'#24262D':'#FFFFFF',fg=dark?'#F4F5F8':'#25334A';
  content+=`<rect x="${x}" y="66" width="464" height="280" rx="12" fill="${bg}"/>`;
  content+=`<text x="${x+20}" y="96" font-family="Microsoft YaHei" font-size="16" fill="${fg}">${dark?'深色菜单 · H':'浅色菜单 · L'}</text>`;
  const art=artworks[dark?'palette-color-dark':'palette-color-light'];
  content+=embed(custom,x+35,113,88,'i'+seq++)+embed(art,x+179,113,88,'i'+seq++);
  for(const [index,size] of [16,20,24].entries()) {
    const xx=x+33+index*139;
    content+=embed(custom,xx,258,size,'i'+seq++)+embed(art,xx+42,258,size,'i'+seq++);
    content+=`<text x="${xx}" y="317" font-family="Segoe UI" font-size="12" fill="${fg}">${size} px</text>`;
  }
}
const preview=`<svg xmlns="http://www.w3.org/2000/svg" width="1000" height="368">${content}</svg>`;
fs.writeFileSync(path.join(shot,'selected.png'),new Resvg(preview,{font:{fontFiles:['C:/Windows/Fonts/msyh.ttc'],loadSystemFonts:true}}).render().asPng());
