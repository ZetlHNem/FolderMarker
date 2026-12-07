// Design preview only. Does not modify application artwork or installed files.
const fs = require('node:fs');
const path = require('node:path');
const { Resvg } = require('../build/menu-design-tools/node_modules/@resvg/resvg-js');
const root = path.resolve(__dirname, '..');
const out = path.join(root, 'verify_shots/menu-redesign-20261204/round2');
fs.mkdirSync(out, { recursive: true });
const source = fs.readFileSync(path.join(root, 'icons/src/fluent-menu/palette-color.svg'), 'utf8');
const silhouette = source.match(/<clipPath[^>]*><path d="([^"]+)"/)[1];
const approved = fs.readFileSync(path.join(root, 'verify_shots/menu-redesign-20261204/A-custom.svg'), 'utf8');
const positions = [[10.5,5.8],[14.8,6.5],[17.7,9.8],[17.8,14.05],[14.8,17.4]];
const choices = [
  {key:'D', title:'云瓷白', note:'浅瓷底板 + 鲜明原色',
    board:['#FFFCF6','#EBE5DC','#C9BEB0'], edge:'#8A8075',
    dots:[['#F56378','#CC2448'],['#A064E1','#713AB5'],['#3C9DE5','#1766AE'],['#F4B435','#BA7911'],['#34AF8A','#157858']]},
  {key:'E', title:'冰川银蓝', note:'冷银蓝底板 + 浓郁彩色',
    board:['#ECF7FF','#BED9ED','#8CAECF'], edge:'#577897',
    dots:[['#EB5376','#BA244D'],['#9A62D0','#643BA4'],['#2695AC','#126478'],['#F2A62A','#B36A0F'],['#288B68','#146445']]},
  {key:'F', title:'柔雾浅紫', note:'浅紫底板 + 橙金与蓝绿',
    board:['#F5EEFF','#D0C2EB','#A896C7'], edge:'#7F6A9C',
    dots:[['#E96876','#AE314C'],['#6478D3','#3D4B9A'],['#218EAC','#12617C'],['#EEAF2E','#AF7710'],['#2B946C','#146342']]},
  {key:'G', title:'暖杏珊瑚', note:'浅杏底板 + 宝石色点',
    board:['#FFF0E6','#F2C4B0','#D8A08E'], edge:'#A47462',
    dots:[['#CB4471','#922B50'],['#8E61C6','#5C3994'],['#247DA7','#145377'],['#DB9D23','#A06B0A'],['#20877B','#105D55']]},
];
function gradient(id, colors, x1=5,y1=3,x2=20,y2=21) {
  return `<linearGradient id="${id}" x1="${x1}" y1="${y1}" x2="${x2}" y2="${y2}" gradientUnits="userSpaceOnUse">${colors.map((color,i)=>`<stop offset="${i/(colors.length-1)}" stop-color="${color}"/>`).join('')}</linearGradient>`;
}
function artwork(c) {
  return `<svg xmlns="http://www.w3.org/2000/svg" width="24" height="24" viewBox="0 0 24 24"><defs>${gradient('board',c.board)}${positions.map(([x,y],i)=>gradient('dot'+i,c.dots[i],x-1.2,y-1.2,x+1.2,y+1.2)).join('')}</defs><path d="${silhouette}" fill="url(#board)" stroke="${c.edge}" stroke-width=".55" stroke-linejoin="round"/><path d="M4.2 6.5c2.8-3.55 7.8-4.5 11.8-2.5" fill="none" stroke="#FFF" stroke-opacity=".6" stroke-width=".55" stroke-linecap="round"/>${positions.map(([x,y],i)=>`<circle cx="${x}" cy="${y+.12}" r="1.47" fill="#302848" opacity=".1"/><circle cx="${x}" cy="${y}" r="1.37" fill="url(#dot${i})"/>`).join('')}</svg>`;
}
const esc = s=>s.replaceAll('&','&amp;').replaceAll('<','&lt;');
const text = (x,y,s,size=15,fill='#26344B',weight=400)=>`<text x="${x}" y="${y}" fill="${fill}" font-size="${size}" font-weight="${weight}" font-family="Microsoft YaHei,Segoe UI,sans-serif">${esc(s)}</text>`;
let sequence=0;
function icon(svg,x,y,size) {
  const id='art'+sequence++;
  const content=svg.replace(/^[\s\S]*?<svg[^>]*>/,'').replace(/<\/svg>\s*$/,'')
    .replace(/id="([^"]+)"/g,`id="${id}-$1"`).replace(/url\(#([^\)]+)\)/g,`url(#${id}-$1)`);
  return `<svg x="${x}" y="${y}" width="${size}" height="${size}" viewBox="0 0 24 24">${content}</svg>`;
}
function theme(art,x,y,dark) {
  const fg=dark?'#F3F4F7':'#273042', sub=dark?'#ADB5C6':'#647184';
  let content=`<rect x="${x}" y="${y}" width="252" height="231" rx="10" fill="${dark?'#25272D':'#FFFFFF'}" stroke="${dark?'#383C45':'#E0E5ED'}"/>`;
  content+=text(x+16,y+25,dark?'深色背景':'浅色背景',13,sub);
  content+=icon(art,x+19,y+43,85);
  content+=icon(art,x+129,y+57,16)+text(x+155,y+70,'颜色',14,fg)+text(x+225,y+70,'›',17,sub);
  for(const [i,size] of [16,20,24].entries()) {
    const xx=x+33+i*77;
    content+=icon(art,xx-(size-16)/2,y+160-(size-16)/2,size)+text(xx-5,y+207,`${size} px`,11,sub);
  }
  return content;
}
function card(c,x,y) {
  const art=artwork(c);
  let content=text(x,y+25,`${c.key}  ${c.title}`,22,'#25324A',600);
  content+=text(x,y+53,c.note,14,'#667389');
  content+=theme(art,x,y+73,false)+theme(art,x+266,y+73,true);
  return content;
}
function save(name,width,height,content) {
  const svg=`<svg xmlns="http://www.w3.org/2000/svg" width="${width}" height="${height}" viewBox="0 0 ${width} ${height}">${content}</svg>`;
  fs.writeFileSync(path.join(out,name+'.svg'),svg);
  fs.writeFileSync(path.join(out,name+'.png'),new Resvg(svg,{font:{fontFiles:['C:/Windows/Fonts/msyh.ttc','C:/Windows/Fonts/segoeui.ttf'],loadSystemFonts:true}}).render().asPng());
}
let sheet='<rect width="1120" height="936" fill="#EEF1F6"/>';
sheet+=text(32,47,'颜色图标 · 第二轮配色',28,'#243149',600);
sheet+=text(32,78,'浅底板搭配浓色点，保留柔和渐变与圆点间距',16,'#647184');
sheet+=`<rect x="32" y="99" width="1056" height="99" rx="12" fill="#FFFFFF"/>`;
sheet+=icon(approved,50,111,72)+text(145,138,'自定义图标已选 A',18,'#25324A',600)+text(145,167,'金色文件夹 + 蓝色图片卡片',14,'#647184');
sheet+=icon(source,893,112,62)+text(970,147,'原版参考',14,'#647184');
for (const [i,c] of choices.entries()) {
  const art=artwork(c);
  fs.writeFileSync(path.join(out,c.key+'-palette.svg'),art);
  for (const size of [16,20,24,128,256]) {
    const png=new Resvg(art,{fitTo:{mode:'width',value:size}}).render().asPng();
    fs.writeFileSync(path.join(out,`${c.key}-${size}.png`),png);
  }
  sheet+=card(c,32+(i%2)*570,218+Math.floor(i/2)*338);
  save('option-'+c.key,582,360,`<rect width="582" height="360" fill="#EEF1F6"/>${card(c,32,18)}`);
}
sheet+=text(32,919,'设计预览 · 小图按 1:1 像素绘制；可打开原图查看。',13,'#647184');
save('comparison',1120,936,sheet);
console.log(path.join(out,'comparison.png'));
