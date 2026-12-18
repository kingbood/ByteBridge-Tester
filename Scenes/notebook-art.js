import * as T from 'three'
import marks from './notebook-marks.json'

// All graphic elements live on the device. No network lookups or per-frame redraw.
export function decal(parent,x,y,z,w,h,face,draw,res=1024){
 const canvas=document.createElement('canvas')
 canvas.width=res;canvas.height=Math.round(res*h/w)
 const c=canvas.getContext('2d')
 c.scale(res/w,canvas.height/h)
 draw(c,w,h)
 const map=new T.CanvasTexture(canvas)
 map.colorSpace=T.SRGBColorSpace;map.anisotropy=4
 const mesh=new T.Mesh(new T.PlaneGeometry(w,h),new T.MeshBasicMaterial({map,transparent:true,depthWrite:false}))
 if(face==='top')mesh.rotation.x=-Math.PI/2
 else if(face==='back')mesh.rotation.y=Math.PI
 else if(face==='left')mesh.rotation.y=-Math.PI/2
 else if(face==='right')mesh.rotation.y=Math.PI/2
 mesh.position.set(x,y,z);parent.add(mesh)
}
function word(c,s,x,y,size,color,weight='bold'){
 c.fillStyle=color;c.font=weight+' '+size+'px Arial,sans-serif'
 c.textAlign='center';c.textBaseline='middle';c.fillText(s,x,y)
}
function logo(c,id,x,y,width,color){
 c.save();c.translate(x,y);c.scale(width/24,width/24);c.translate(-12,-12)
 c.fillStyle=color;c.fill(new Path2D(marks[id]));c.restore()
}
function line(c,color,width,...points){
 c.beginPath();c.strokeStyle=color;c.lineWidth=width
 for(let i=0;i<points.length;i+=2)c.lineTo(points[i],points[i+1])
 c.stroke()
}
function rect(c,x,y,w,h,r,col){c.fillStyle=col;c.beginPath();c.roundRect(x,y,w,h,r);c.fill()}
function polygon(c,col,...pts){
 c.beginPath();for(let i=0;i<pts.length;i+=2)c.lineTo(pts[i],pts[i+1])
 c.closePath();c.fillStyle=col;c.fill()
}
export function lidArt(p,c,w,h){
 const type=p.design,t=p.tint,x=w/2,y=h/2
 const light=['alu','sky','frost'].includes(p.finish)||p.features.includes('silverlid')
 const chrome=light?'#515966':'#cdd0d6'
 if(['spin','zen'].includes(type)){
  for(let i=2;i<w;i+=1.3){c.beginPath();c.arc(x,y,i,0,Math.PI*2);c.strokeStyle='#6b748333';c.lineWidth=.25;c.stroke()}
 }
 if(['think','carbon'].includes(type)){
  c.save();c.translate(41,25);c.rotate(-.29);word(c,'ThinkPad',0,0,12,chrome,'italic bold');rect(c,-15.5,-5.7,2.7,2.7,1.35,'#ff2445');c.restore()
  if(type==='carbon')word(c,'X1',w-23,20,14,'#de3544','italic 900')
 }else if(p.maker==='lenovo'){
  rect(c,w-16,h-49,10,42,1,'#646774')
  c.save();c.translate(w-11,h-28);c.rotate(-Math.PI/2);logo(c,'lenovo',0,0,34,'white');c.restore()
  if(type==='legionY'){
   for(let j=0;j<3;j++){c.save();c.translate(x,y);c.rotate(j*2.0944);polygon(c,'#36c1e6',-4,0,0,34,4,0,0,-5);c.restore()}
  }
  if(['loq','legion'].includes(type)){c.save();c.translate(20,40);c.rotate(-Math.PI/2);word(c,type.toUpperCase(),0,0,14,chrome,'900');c.restore()}
  if(type==='gaming')for(let a of [1,-1]){c.save();c.translate(x,y);c.scale(a,1);polygon(c,'#11121b55',x,-y,x,y,x-9,y,x-36,-y);c.restore()}
 }else if(type.startsWith('tuf')){
  for(let a of [-1,1]){
   c.save();c.translate(x,y);c.scale(a,1)
   polygon(c,'#10131c41',x,-y,48,0,x,y)
   line(c,type==='tuf1'?t:'#ffffff38',1,x-5,-y+4,53,0,x-5,y-4)
   if(type==='tuf4')for(let j=0;j<13;j++)line(c,'#00000026',.8,x-45+j*3,-y,x-45+j*3,y)
   if(type==='tuf3'||type==='tuf4')polygon(c,'#11161d',2,-11,28,-11,18,0,11,0,11,8,2,14,2,-4,17,-4,18,-6,2,-6)
   c.restore()
  }
  if(['tuf1','tuf2'].includes(type))logo(c,'asus',x,y,55,'#e13334')
 }else if(type==='rog'){
  for(let j=0;j<w;j+=3)line(c,'#0e111750',.65,j,0,0,j*.63)
  c.save();c.translate(w*.76,h*.33);c.rotate(-.25)
  polygon(c,chrome,-35,7,-9,-10,36,-13,15,4,24,-7,-7,-4)
  polygon(c,chrome,-32,9,13,-4,-1,12,-21,14,-10,9,0,8,-2,4);c.restore()
 }else if(type==='zephyrus'){
  for(let j=6;j<h-10;j+=3)for(let k=j*1.45;k<w-7;k+=3)rect(c,k,j,.9,.9,.45,'#6c7484')
  rect(c,12,h-23,59,13,1,'#8e949d');word(c,'REPUBLIC OF GAMERS',42,h-16,3,'#151921')
 }else if(type==='vivo'){
  rect(c,w-83,y-14,79,28,2,'#b7b9c3')
  word(c,'ASUS Vivobook',w-45,y,6,'#676b75')
 }else if(type==='omen'){
  for(let a of [-1,1])line(c,t,.65,0,y-a*y,w,y+a*y)
  polygon(c,t,x-14,45,x,29,x+14,45,x,62);word(c,'OMEN',x,73,6,t)
 }else if(type==='victus'){
  polygon(c,chrome,x-24,y-12,x-10,y-12,x,y+1,x+10,y-12,x+24,y-12,x,y+19)
  word(c,'VICTUS',x,y+27,4,chrome)
 }else if(type==='predator'){
  for(let a of [-1,1]){c.save();c.translate(x,y);c.scale(a,1);polygon(c,chrome,1,-7,11,-4,19,-16,15,5,8,4,3,17);c.restore()}
  word(c,'PREDATOR',x,y+24,6,chrome)
 }else if(type.startsWith('nitro')){
  for(let a of [-1,1])for(let n=0;n<3;n++)line(c,n===1?'#942a38':'#416294',.65,x+a*(x-26-n*4),0,x+a*(x-26-n*4),y*.6,x+a*(x-71-n*4),y,x+a*(x-71-n*4),h)
  logo(c,'acer',x,type==='nitro2'?20:y,45,'#838894')
 }else if(type==='huawei')word(c,'H U A W E I',x,y,11,'#424956')
 else if(type==='elite2'){
  for(let j=0;j<4;j++)line(c,chrome,4,x-9+j*10,y-22,x-24+j*10,y+([22,6,22,6][j]))
 }else if(type==='modern')word(c,'MSI',x,y*.62,18,chrome,'italic 900')
 else{
  const left=type==='aspire'&&p.name.includes('E1')
  const color=type==='pavilion'||type==='g3'?t:type==='dragon'?'#d50926':type==='katana'?'#444953':chrome
  logo(c,p.maker,left?50:x,p.maker==='msi'?h*.28:y,p.maker==='acer'||p.maker==='asus'?53:38,color)
 }
}
export function wallpaper(p,c,w,h){
 const game=p.features.includes('game'),t=p.tint
 const bg=c.createLinearGradient(0,0,w,h)
 bg.addColorStop(0,game?'#080811':'#10182d');bg.addColorStop(.85,t);bg.addColorStop(1,'#111728')
 c.fillStyle=bg;c.fillRect(0,0,w,h)
 const style=p.design.split('').reduce((n,k)=>n+k.charCodeAt(0),0)%4
 for(let j=0;j<48;j++){
  const q=j/48
  c.beginPath();c.moveTo(-2,h*(.35+q*.48))
  if(game){c.lineTo(w*.37,h*(.1+q*.6));c.lineTo(w*.57,h*(.66+q*.28));c.lineTo(w,h*q*.38)}
  else c.bezierCurveTo(w*.32,h*(style*.6-q),w*.56,h*(1.9-style*.5+q*.3),w,h*(.1+q*.7))
  c.strokeStyle=j%4?'#08122b44':'#e4faff73';c.lineWidth=j%4?5:1;c.stroke()
 }
 if(game){
  const label={legionY:'LEGION',legion:'LEGION',loq:'LOQ',rog:'ROG',zephyrus:'ZEPHYRUS',nitro:'NITRO',nitro2:'NITRO',gaming:'IdeaPad Gaming',dragon:'MSI',katana:'KATANA',pavilion:'PAVILION',g3:'G3'}[p.design]|| (p.design.startsWith('tuf')?'TUF GAMING':p.design.toUpperCase())
  c.shadowBlur=15;c.shadowColor='#080812';word(c,label,w/2,h*.46,62,'#fff','italic 900');c.shadowBlur=0
 }else if(marks[p.maker])logo(c,p.maker,w*.16,h*.23,p.maker==='dell'||p.maker==='hp'?103:159,'#fff')
 else word(c,'HUAWEI',w*.22,h*.24,46,'white')
 word(c,'ByteBridge',w/2,h-36,22,'#ffffffcd')
}

// Left and right lists are ordered from hinge to wrist rest.
export function sockets(p,c,w,h,edge){
 const code=p.ports[edge]
 if(code==='-')return
 const lengths={A:14,B:14,C:9,H:15,E:15,J:5,P:6,D:17,N:9,K:18,S:26,M:14,L:6,V:29,X:43}
 const gap=5,total=[...code].reduce((n,k)=>n+lengths[k]+gap,-gap)
 let x=edge===2?(w-total)/2:10
 if(edge===1){c.translate(w,0);c.scale(-1,1)}
 const y=h*.48
 for(const k of code){
  const u=lengths[k],dark='#050609',silver='#9ba2a9'
  if(k==='X'){
   for(let j=0;j<12;j++)rect(c,x+j*3.5,y-h*.31,2.4,h*.62,.3,dark)
  }else if(k==='J'||k==='P'){
   rect(c,x-.5,y-u/2-.5,u+1,u+1,u/2+.5,silver)
   rect(c,x,y-u/2,u,u,u/2,dark)
   if(k==='P')rect(c,x+2,y-1,2,2,1,'#e7bf69')
  }else if(k==='H'||k==='V'){
   const v=k==='H'?2.4:3.7
   polygon(c,silver,x,y-v,x+u,y-v,x+u-2,y+v,x+2,y+v)
   polygon(c,dark,x+.7,y-v+.5,x+u-.7,y-v+.5,x+u-2.4,y+v-.5,x+2.4,y+v-.5)
   rect(c,x+2,y-.5,u-4,.9,.1,'#948565')
   if(k==='V')for(let j=0;j<5;j++)for(let r=-1;r<=1;r++)rect(c,x+5+4*j,y+1.6*r,.85,.85,.4,silver)
  }else if(k==='E'){
   rect(c,x,y-4,u,8,.35,dark);rect(c,x+4,y+3,u-8,3,.4,dark)
   for(let j=0;j<8;j++)rect(c,x+2+j*1.45,y-3.4,.62,2,0,'#e2ab47')
  }else{
   const v=k==='C'?3.4:'SMKL'.includes(k)?2.4:5.2,r=k==='C'?1.7:.4
   rect(c,x-.45,y-v/2-.45,u+.9,v+.9,r+.45,silver)
   rect(c,x,y-v/2,u,v,r,dark)
   if(k==='C')rect(c,x+1,y-.45,u-2,.9,.4,'#aaa')
   else if('ABDN'.includes(k))rect(c,x+.85,y-1.6,u-1.7,1.8,.15,k==='B'?'#327fd1':'#a0a5aa')
  }
  x+=u+gap
 }
}
export function keyboard(p,box,all,w,d,z,t,ink,accent){
 const has=f=>p.features.includes(f),num=has('num'),game=has('game'),pale=has('pale')
 const pitch=Math.min((w-(has('sides')?36:20))/(num?19.5:15),19.2)
 const step=Math.min(19,(d-(z+d/2)-82-(has('grill')?9:0))/6)
 const left=-pitch*(num?9.75:7.5),start=z+(has('grill')?34:24)
 const rows=[
 'Esc F1 F2 F3 F4 F5 F6 F7 F8 F9 F10 F11 F12 Ins Del',
 '~ 1 2 3 4 5 6 7 8 9 0 - = Back:2',
 'Tab:1.5 Q W E R T Y U I O P [ ] |:1.5',
 'Caps:1.8 A S D F G H J K L ; ’ Enter:2.2',
 'Shift:2.3 Z X C V B N M , . / Shift:2.7',
 'Ctrl:1.25 Fn Win Alt:1.25 _:4.5 Alt Ctrl ← ↑ ↓ →'
 ]
 const pad=['Home End PgUp PgDn','Num / × −','7 8 9 +','4 5 6 _','1 2 3 Ent','0:2 . _']
 const labels=[]
 const deckWidth=-2*left
 box(game?0x090a10:0x434751,0,.1,start+step*2.5,deckWidth+2,.28,step*6+1,.12)
 for(let row=0;row<6;row++){
  for(const block of num?[0,1]:[0]){
   let x=block?left+15.5*pitch:left
   for(const token of (block?pad:rows)[row].split(' ')){
    const [label,units]=token.split(':'),a=+units||1,kw=a*pitch-2
    const center=x+a*pitch/2
    x+=a*pitch
    if(block&&label==='_')continue
    const big=block&&['Ent','+'].includes(label)
    const kh=step*(big?2:1)-(row===0?5:2)
    const y=start+step*(row+(big?.5:0))
    const rgb=has('rgb'),zone=Math.floor((center-left)*4/deckWidth)
    const color=rgb?['#b377ff','#51afff','#6bedae','#ffc575'][zone]:p.tint
    const highlight=game&&['W','A','S','D'].includes(label)
    const solid=highlight&&p.design.startsWith('tuf')&&['tuf3','tuf4'].includes(p.design)
    const glow=game&&!pale
    if(glow)box(new T.Color(color).getHex(),center,.55,y,kw+(highlight?1.6:.6),.5,kh+(highlight?1.6:.6),.23)
    box(solid?0xe2dbca:pale?0xc7cbd4:has('point')?0x21232a:0x15161d,center,1.45,y,kw,1.8,kh,.89)
    if(label!=='_')labels.push([label,center+w/2,y+d/2,solid||pale?'#252931':glow?color:'#e4e6ec'])
   }
  }
 }
 decal(all,0,2.45,0,w,d,'top',c=>{
  for(const [label,x,y,col] of labels)word(c,label,x,y,label.length===1?4.7:3.15,col)
  if(has('point')){
   c.save();c.translate(w-40,d-22);c.rotate(-.27);word(c,'ThinkPad',0,0,9,'#bbc3cf','italic bold');rect(c,-12,-4,2,2,1,'#f5284c');c.restore()
  }
  if(game||p.design==='zen'||p.design==='huawei'){
   const x=w-21,y=start+d/2-13
   rect(c,x-6,y-4,12,8,2,'#26282c');word(c,'⏻',x,y,5,game?p.tint:'#fafafa')
  }
  if(has('buttons')&&has('point'))for(let i of [-1,1])line(c,'#ee2436',.9,w/2+15*i,start+d/2+step*5.7,w/2+48*i,start+d/2+step*5.7)
  const rx=16,ry=d-27
  rect(c,rx,ry,15,16,.7,p.name.includes('ACH')||p.name.includes('FA506')?'#913820':'#155699')
  word(c,p.name.includes('ACH')||p.name.includes('FA506')?'RYZEN':'intel',rx+7.5,ry+8,3.8,'#fff')
  if(game){rect(c,rx+18,ry,17,16,.7,'#191a1d');rect(c,rx+18,ry+12,17,4,0,'#83ba24');word(c,'GEFORCE',rx+26.5,ry+6,3,'#fafafa')}
 },1536)
 if(has('point'))box(0xe80d31,0,3,start+step*3.5,6,5,6,2)
 return {start,step}
}
