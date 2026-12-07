// Public color-system values adapted to the existing Fluent palette silhouette.
// Preview output only; no application resources or installation are changed.
const fs = require('node:fs');
const path = require('node:path');
const { Resvg } = require('../build/menu-design-tools/node_modules/@resvg/resvg-js');
const root = path.resolve(__dirname, '..');
const base = path.join(root, 'verify_shots/menu-redesign-20261204');
const out = path.join(base, 'round3');
fs.mkdirSync(out,{recursive:true});
const read = name => fs.readFileSync(path.join(base,'research',name),'utf8');
const fluent = read('fluent-colors.txt'), radix=read('radix.txt'), tailwind=read('tailwind.txt'), atlassian=read('atlassian.html');
function match(content,regex,label) {
  const found=content.match(regex);
  if(!found) throw new Error('Upstream token missing: '+label);
  return found[1];
}
function f(name,step='primary') {
  const block=match(fluent,new RegExp(`export const ${name}: ColorVariants = \\{([\\s\\S]*?)\\};`),name);
  return match(block,new RegExp(`${step}: '(#[0-9A-Fa-f]{6})'`),name+'.'+step).toUpperCase();
}
function r(name,step=9) {
  return match(radix,new RegExp(`\\b${name}${step}: "(#[0-9A-Fa-f]{6})"`),name+step).toUpperCase();
}
function t(name,step=500) {
  const block=match(tailwind,new RegExp(`\\b${name}: \\{([\\s\\S]*?)\\}`),name);
  return match(block,new RegExp(`\\b${step}: '(#[0-9A-Fa-f]{6})'`),name+'.'+step).toUpperCase();
}
function a(name) {
  // First occurrence belongs to the light theme: its vivid subtle fill tokens.
  return match(atlassian,new RegExp(`--ds-background-accent-${name}-subtle:\\s*(#[0-9A-Fa-f]{6})`),'atlassian.'+name);
}
const source=fs.readFileSync(path.join(root,'icons/src/fluent-menu/palette-color.svg'),'utf8');
const silhouette=source.match(/<path d="([^"]+)"/)[1];
const custom=fs.readFileSync(path.join(base,'A-custom.svg'),'utf8');
const variants=[
  {key:'H',title:'Fluent 鲜明正色',ref:'Microsoft Fluent UI',board:['#F5F5F5','#D6DBE2','#A7B2BF'],edge:'#66768A',
    dots:['red','purple','blue','yellow','seafoam'].map(name=>f(name)),
    notes:'中性银白底板，突出微软原色',url:'https://github.com/microsoft/fluentui/blob/master/packages/tokens/src/global/colors.ts'},
  {key:'I',title:'Tailwind 电光钴蓝',ref:'Tailwind CSS · 300 / 400 / 500 / 700',board:[t('blue',400),t('blue',500),t('blue',700)],edge:t('blue',800),
    dots:[t('rose',400),t('violet',300),t('cyan',300),t('amber',300),t('emerald',300)],
    notes:'亮蓝主体，搭配明亮的暖色与冷色点',url:'https://github.com/tailwindlabs/tailwindcss/blob/v3.4.17/src/public/colors.js'},
  {key:'J',title:'Radix 浓郁果彩',ref:'Radix Colors · Step 9',board:['#FFFDFC','#ECE6E1','#C5B9AE'],edge:'#82776E',
    dots:[r('ruby'),r('iris'),r('cyan'),r('amber'),r('grass')],
    notes:'瓷白主体，采用各色阶的最高彩度档',url:'https://www.radix-ui.com/colors/docs/palette-composition/understanding-the-scale'},
  {key:'K',title:'Tailwind 高彩青',ref:'Tailwind CSS · 300 / 400 / 500 / 700',board:[t('cyan',300),t('cyan',400),t('cyan',600)],edge:t('cyan',800),
    dots:[t('rose',700),t('violet',700),t('blue',700),t('amber',300),t('emerald',700)],
    notes:'高彩青色底板，深色宝石点与亮金色',url:'https://github.com/tailwindlabs/tailwindcss/blob/v3.4.17/src/public/colors.js'},
  {key:'L',title:'Atlassian 霓彩',ref:'Atlassian Design · Accent tokens',board:['#546078','#354056','#222C40'],edge:'#182132',
    dots:['red','purple','blue','yellow','green'].map(a),
    notes:'石墨底板衬托鲜亮色点',url:'https://atlassian.design/foundations/color/'},
  {key:'M',title:'Tailwind 活力橙',ref:'Tailwind CSS · 300 / 400 / 600 / 700',board:[t('orange',300),t('orange',400),t('orange',600)],edge:t('orange',800),
    dots:[t('rose',700),t('violet',700),t('sky',700),t('yellow',300),t('emerald',700)],
    notes:'明亮橙色主体，配深蓝、紫红和翡翠绿',url:'https://github.com/tailwindlabs/tailwindcss/blob/v3.4.17/src/public/colors.js'},
];
const positions=[[10.5,5.8],[14.8,6.5],[17.7,9.8],[17.8,14.05],[14.8,17.4]];
function mix(hex,amount) {
  const n=parseInt(hex.slice(1),16), rgb=[n>>16,(n>>8)&255,n&255];
  return '#'+rgb.map(c=>Math.round(amount>=0?c+(255-c)*amount:c*(1+amount)).toString(16).padStart(2,'0')).join('');
}
function gradient(id,colors,x1=4,y1=3,x2=20,y2=21) {
  return `<linearGradient id="${id}" x1="${x1}" y1="${y1}" x2="${x2}" y2="${y2}" gradientUnits="userSpaceOnUse">${colors.map((c,i)=>`<stop offset="${i/(colors.length-1)}" stop-color="${c}"/>`).join('')}</linearGradient>`;
}
function artwork(v) {
  return `<svg xmlns="http://www.w3.org/2000/svg" width="24" height="24" viewBox="0 0 24 24"><defs>${gradient('board',v.board)}${positions.map(([x,y],i)=>gradient('dot'+i,[mix(v.dots[i],.07),v.dots[i],mix(v.dots[i],-.12)],x-1.3,y-1.3,x+1.3,y+1.3)).join('')}</defs><path d="${silhouette}" fill="url(#board)" stroke="${v.edge}" stroke-width=".5" stroke-linejoin="round"/><path d="M4.2 6.5c2.8-3.55 7.8-4.5 11.8-2.5" fill="none" stroke="#FFF" stroke-opacity=".27" stroke-width=".55" stroke-linecap="round"/>${positions.map(([x,y],i)=>`<circle cx="${x}" cy="${y+.12}" r="1.47" fill="#152030" opacity=".14"/><circle cx="${x}" cy="${y}" r="1.37" fill="url(#dot${i})"/>`).join('')}</svg>`;
}
const esc=s=>s.replaceAll('&','&amp;').replaceAll('<','&lt;');
const text=(x,y,s,size=14,fill='#25334A',weight=400)=>`<text x="${x}" y="${y}" fill="${fill}" font-size="${size}" font-weight="${weight}" font-family="Microsoft YaHei,Segoe UI,sans-serif">${esc(s)}</text>`;
let sequence=0;
function icon(svg,x,y,size) {
  const id='art'+sequence++;
  const body=svg.replace(/^[\s\S]*?<svg[^>]*>/,'').replace(/<\/svg>\s*$/,'').replace(/id="([^"]+)"/g,`id="${id}-$1"`).replace(/url\(#([^\)]+)\)/g,`url(#${id}-$1)`);
  return `<svg x="${x}" y="${y}" width="${size}" height="${size}" viewBox="0 0 24 24">${body}</svg>`;
}
function theme(art,x,y,dark) {
  const fg=dark?'#F3F4F8':'#263247',sub=dark?'#ABB6C8':'#647184';
  let body=`<rect x="${x}" y="${y}" width="253" height="174" rx="11" fill="${dark?'#24262D':'#FFFFFF'}" stroke="${dark?'#353A44':'#DDE3ED'}"/>`;
  body+=text(x+15,y+23,dark?'深色背景':'浅色背景',12,sub)+icon(art,x+15,y+35,76);
  body+=icon(art,x+121,y+58,16)+text(x+148,y+72,'颜色',14,fg)+text(x+231,y+72,'›',17,sub);
  for(const [i,size] of [16,20,24].entries()) {
    const xx=x+31+i*78;
    body+=icon(art,xx-(size-16)/2,y+119-(size-16)/2,size)+text(xx-5,y+158,`${size} px`,11,sub);
  }
  return body;
}
function card(v,x,y) {
  const art=artwork(v);
  let body=text(x,y+23,`${v.key}  ${v.title}`,21,'#24324A',600)+text(x,y+47,v.ref,13,'#657186');
  body+=theme(art,x,y+63,false)+theme(art,x+267,y+63,true);
  for(const [i,color] of v.dots.entries()) {
    const xx=x+i*106;
    body+=`<rect x="${xx}" y="${y+250}" width="17" height="17" rx="5" fill="${color}"/>`+text(xx+22,y+263,color,10,'#647184');
  }
  body+=text(x,y+289,v.notes,13,'#647184');
  return body;
}
function save(name,width,height,body) {
  const doc=`<svg xmlns="http://www.w3.org/2000/svg" width="${width}" height="${height}" viewBox="0 0 ${width} ${height}">${body}</svg>`;
  fs.writeFileSync(path.join(out,name+'.svg'),doc);
  fs.writeFileSync(path.join(out,name+'.png'),new Resvg(doc,{font:{fontFiles:['C:/Windows/Fonts/msyh.ttc','C:/Windows/Fonts/segoeui.ttf'],loadSystemFonts:true}}).render().asPng());
}
let sheet='<rect width="1136" height="1225" fill="#EEF1F6"/>';
sheet+=text(32,46,'颜色图标 · 网上色板研究',28,'#24324A',600)+text(32,76,'Fluent / Radix / Tailwind / Atlassian · 公开色值适配，保留柔和渐变',15,'#647184');
sheet+=`<rect x="32" y="94" width="1072" height="80" rx="12" fill="#FFFFFF"/>`+icon(custom,49,100,65)+text(132,127,'自定义图标保留 A',17,'#25324A',600)+text(132,153,'这一轮只比较“颜色”的配色',13,'#647184');
sheet+=icon(source,898,104,54)+text(970,136,'原版参考',13,'#647184');
for(const [i,v] of variants.entries()) {
  const art=artwork(v);
  fs.writeFileSync(path.join(out,v.key+'-palette.svg'),art);
  for(const size of [16,20,24,128,256]) fs.writeFileSync(path.join(out,`${v.key}-${size}.png`),new Resvg(art,{fitTo:{mode:'width',value:size}}).render().asPng());
  sheet+=card(v,32+(i%2)*552,197+Math.floor(i/2)*329);
  save('option-'+v.key,584,340,`<rect width="584" height="340" fill="#EEF1F6"/>${card(v,32,16)}`);
}
sheet+=text(32,1208,'色板研究预览 · 来源为公开设计系统，图标及渐变为本项目适配。16 / 20 / 24 px 小图按原始像素绘制。',12,'#647184');
save('comparison',1136,1225,sheet);
fs.writeFileSync(path.join(out,'colors.json'),JSON.stringify(variants,null,2));
fs.writeFileSync(path.join(out,'SOURCES.md'),'# 网上色板参考\n\n'+variants.map(v=>`- ${v.key} ${v.title}: ${v.url}\n  色点: ${v.dots.join(', ')}\n`).join('\n')+'\n色点原色来自以上来源；底板、边缘、渐变和组合由本项目适配，并非官方图标配色方案。\n');
console.log(path.join(out,'comparison.png'));
