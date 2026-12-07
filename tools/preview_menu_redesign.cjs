// Review artwork only. Writes exclusively to verify_shots/menu-redesign-20261204.
// Run: node tools/preview_menu_redesign.cjs
const fs = require('node:fs');
const path = require('node:path');
const { Resvg } = require('../build/menu-design-tools/node_modules/@resvg/resvg-js');
const root = path.resolve(__dirname, '..');
const out = path.join(root, 'verify_shots', 'menu-redesign-20261204');
fs.mkdirSync(out, { recursive: true });
const oldSvg = fs.readFileSync(path.join(root, 'icons/src/fluent-menu/palette-color.svg'), 'utf8');
const silhouette = oldSvg.match(/<clipPath[^>]*><path d="([^"]+)"/)[1];
const variants = [
  {
    key: 'A', name: '金色 × 靛蓝', note: '推荐 · 暖金文件夹，深蓝调色板，亮色点更醒目',
    back: ['#F8B34E', '#CA651D'], front: ['#FFDB6D', '#EEA42D', '#CB6C1F'], edge: '#A9521C',
    card: ['#60CFFF', '#397DE5', '#394DB9'], cardEdge: '#2448A4', mountain: '#C2F8FA',
    board: ['#4B649A', '#354974', '#202D52'], boardEdge: '#1B294B',
    dots: [['#FF9EAD', '#F4577C'], ['#D3B3FF', '#A881F4'], ['#7EF2F4', '#34C2D4'], ['#FFE18A', '#FFBC42'], ['#9BE6BC', '#4DCC91']],
  },
  {
    key: 'B', name: '青蓝 × 焦糖', note: '延续暖色调色板，加深轮廓，色点采用浓郁宝石色',
    back: ['#42BFC9', '#167D98'], front: ['#8CE8E9', '#32B7CA', '#1984A6'], edge: '#126C89',
    card: ['#B4A0FF', '#8A67E1', '#6546B6'], cardEdge: '#573998', mountain: '#F4D9FF',
    board: ['#F1D3A8', '#D1A574', '#9C704B'], boardEdge: '#875C3B',
    dots: [['#DD5C79', '#A82851'], ['#9163C4', '#603AA0'], ['#268DAB', '#10607E'], ['#D26925', '#A34516'], ['#298B69', '#156146']],
  },
  {
    key: 'C', name: '紫蓝 × 孔雀青', note: '冷色主体搭配珊瑚与金色，轮廓清楚，色彩更活泼',
    back: ['#8F9BEF', '#5860BC'], front: ['#B9B9FF', '#8A8DE4', '#6164C0'], edge: '#4D4E9F',
    card: ['#FFD47B', '#F29A4C', '#D96A39'], cardEdge: '#B7542D', mountain: '#FFF4D6',
    board: ['#438F94', '#276F7A', '#184954'], boardEdge: '#123F4C',
    dots: [['#FFB4A3', '#F48276'], ['#E3BEFF', '#B78FE9'], ['#A9D7FF', '#75B4F0'], ['#FFE59F', '#F8C65B'], ['#C6EBBC', '#8DD4A4']],
  },
];

const grad = (id, colors, x1=3, y1=3, x2=22, y2=22) => `<linearGradient id="${id}" x1="${x1}" y1="${y1}" x2="${x2}" y2="${y2}" gradientUnits="userSpaceOnUse">${colors.map((color, i) => `<stop offset="${i/(colors.length-1)}" stop-color="${color}"/>`).join('')}</linearGradient>`;
const svg = content => `<svg xmlns="http://www.w3.org/2000/svg" width="24" height="24" viewBox="0 0 24 24">${content}</svg>`;

function folder(v) {
  return svg(`<defs>${grad('back',v.back)}${grad('front',v.front,4,8,17,22)}${grad('image',v.card,12,10,23,22)}</defs>
    <path d="M2.25 6.1A2.1 2.1 0 0 1 4.35 4H8.4c.58 0 1.13.23 1.54.64L11.3 6H18a2.15 2.15 0 0 1 2.15 2.15v9.7A2.15 2.15 0 0 1 18 20H4.4a2.15 2.15 0 0 1-2.15-2.15Z" fill="url(#back)" stroke="${v.edge}" stroke-width=".45"/>
    <path d="M2.25 9.3c0-1.1.85-1.95 1.95-1.95H18.2c1.08 0 1.95.87 1.95 1.95v8.55A2.15 2.15 0 0 1 18 20H4.4a2.15 2.15 0 0 1-2.15-2.15Z" fill="url(#front)" stroke="${v.edge}" stroke-width=".45"/>
    <path d="M4.2 7.8h13.6" stroke="#FFF" stroke-opacity=".46" stroke-width=".5" stroke-linecap="round"/>
    <rect x="10.1" y="10.15" width="12.35" height="11.05" rx="2.15" fill="#111D46" opacity=".18"/>
    <rect x="10.7" y="9.65" width="12.05" height="10.8" rx="2" fill="url(#image)" stroke="${v.cardEdge}" stroke-width=".5"/>
    <path d="M11.15 17.4l2.8-2.95c.3-.3.6-.3.9.02l1.75 1.85 1.35-1.35c.3-.32.6-.32.94.03l3.4 3.65v.12c0 .65-.5 1.18-1.18 1.18H12.3c-.65 0-1.15-.5-1.15-1.15Z" fill="${v.mountain}"/>
    <circle cx="19.15" cy="12.55" r="1.12" fill="#FFF4C1"/>
    <path d="M12.7 10.15h7.9" stroke="#FFF" stroke-width=".45" opacity=".36" stroke-linecap="round"/>`);
}

function palette(v) {
  const positions = [[10.5,5.8],[14.8,6.5],[17.7,9.8],[17.8,14.05],[14.8,17.4]];
  return svg(`<defs>${grad('board',v.board,5,3,21,22)}${positions.map(([x,y],i)=>grad('dot'+i,v.dots[i],x-1,y-1,x+1,y+1)).join('')}</defs>
    <path d="${silhouette}" fill="url(#board)" stroke="${v.boardEdge}" stroke-width=".45" stroke-linejoin="round"/>
    <path d="M4.2 6.5c2.8-3.55 7.8-4.5 11.8-2.5" fill="none" stroke="#FFF" stroke-opacity=".2" stroke-width=".55" stroke-linecap="round"/>
    ${positions.map(([x,y],i)=>`<circle cx="${x}" cy="${y+.12}" r="1.45" fill="#102442" opacity=".12"/><circle cx="${x}" cy="${y}" r="1.37" fill="url(#dot${i})"/>`).join('')}`);
}

const escape = value => value.replaceAll('&','&amp;').replaceAll('<','&lt;');
const text = (x,y,value,size=16,fill='#253047',weight=400) => `<text x="${x}" y="${y}" font-size="${size}" fill="${fill}" font-weight="${weight}" font-family="Microsoft YaHei,Segoe UI,sans-serif">${escape(value)}</text>`;
function embed(art,x,y,size,id) {
  const content = art.replace(/^[\s\S]*?<svg[^>]*>/,'').replace(/<\/svg>\s*$/,'')
    .replace(/id="([^"]+)"/g,`id="${id}-$1"`).replace(/url\(#([^\)]+)\)/g,`url(#${id}-$1)`);
  return `<svg x="${x}" y="${y}" width="${size}" height="${size}" viewBox="0 0 24 24">${content}</svg>`;
}
let sequence=0;
function themedPanel(v,x,y,dark) {
  const bg=dark?'#24262C':'#FFFFFF', fg=dark?'#F4F5F8':'#232735', muted=dark?'#AFB6C4':'#647084';
  const f=folder(v), p=palette(v);
  const icon=(art,xx,yy,size)=>embed(art,xx,yy,size,'i'+sequence++);
  let body=`<rect x="${x}" y="${y}" width="576" height="254" rx="14" fill="${bg}" stroke="${dark?'#353A44':'#E0E4EC'}"/>`;
  body+=text(x+20,y+28,dark?'深色菜单':'浅色菜单',14,muted);
  body+=icon(f,x+29,y+49,76)+icon(p,x+151,y+49,76);
  body+=text(x+28,y+150,'自定义图标',15,fg)+text(x+172,y+150,'颜色',15,fg);
  body+=`<path d="M${x+265} ${y+48}v181" stroke="${dark?'#41444D':'#E4E7ED'}"/>`;
  body+=text(x+288,y+66,'菜单实际尺寸 · 16 px',13,muted);
  body+=icon(f,x+292,y+85,16)+text(x+324,y+99,'自定义图标',14,fg);
  body+=icon(p,x+292,y+119,16)+text(x+324,y+133,'颜色',14,fg)+text(x+530,y+133,'›',19,muted);
  body+=text(x+288,y+176,'20 px',12,muted)+text(x+414,y+176,'24 px',12,muted);
  body+=icon(f,x+289,y+192,20)+icon(p,x+332,y+192,20);
  body+=icon(f,x+416,y+190,24)+icon(p,x+462,y+190,24);
  body+=text(x+25,y+228,'放大查看轮廓与渐变',12,muted);
  return body;
}
function save(name,width,height,body) {
  const document=`<svg xmlns="http://www.w3.org/2000/svg" width="${width}" height="${height}" viewBox="0 0 ${width} ${height}">${body}</svg>`;
  fs.writeFileSync(path.join(out,name+'.svg'),document);
  const renderer=new Resvg(document,{font:{fontFiles:['C:/Windows/Fonts/msyh.ttc','C:/Windows/Fonts/segoeui.ttf'],loadSystemFonts:true}});
  fs.writeFileSync(path.join(out,name+'.png'),renderer.render().asPng());
}

let overview='<rect width="1240" height="1160" fill="#EEF1F6"/>';
overview+=text(32,46,'二级菜单图标 · 三组设计',28,'#202C41',600);
overview+=text(32,77,'Fluent 风格原创适配 · 柔和渐变 / 加强对比 / 色点填满并留出间距',15,'#647084');
overview+=embed(oldSvg,1050,20,52,'old')+text(1108,43,'当前颜色',12,'#647084')+text(1108,64,'图标参考',12,'#647084');
for (const [index,v] of variants.entries()) {
  fs.writeFileSync(path.join(out,v.key+'-custom.svg'),folder(v));
  fs.writeFileSync(path.join(out,v.key+'-palette.svg'),palette(v));
  const y=112+index*338;
  overview+=text(32,y+24,`${v.key}  ${v.name}`,21,'#24324A',600)+text(300,y+22,v.note,14,'#647084');
  overview+=themedPanel(v,32,y+44,false)+themedPanel(v,632,y+44,true);
  let detail='<rect width="1240" height="384" fill="#EEF1F6"/>';
  detail+=text(32,42,`${v.key}  ${v.name}`,25,'#24324A',600)+text(32,72,v.note,15,'#647084');
  detail+=themedPanel(v,32,99,false)+themedPanel(v,632,99,true);
  save('option-'+v.key,1240,384,detail);
}
overview+=text(32,1140,'预览稿 · 图中小图按 1:1 像素绘制；聊天界面缩放时可打开原图查看。',13,'#647084');
save('comparison',1240,1160,overview);
console.log(path.join(out,'comparison.png'));
