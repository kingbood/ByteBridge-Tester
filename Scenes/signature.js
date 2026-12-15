// Local axes in mm: bracket at x=0, gold fingers below y=0, rear at z=0.
// The rear photos have the PCIe connector at the top. Flip about X to compare.
import * as T from 'three'
import {builder} from './parts.js'
const black=0x090b0f,graphite=0x24262c,slate=0x3c4047,trim=0x636972,steel=0x939ba5,
 white=0xe6e9eb,gold=0xd6a547,copper=0xc66f35,red=0xe43224,pi=Math.PI,tau=2*pi
// Width, shell height excluding connector, depth, fan centres, radius,
// blade count, end of PCB, power centre, retention frame centre.
const layouts={
 jet2060s: [292,114,59.6,[81,213],47,9,287,226,122],
 dual4060: [227,106,49.6,[60,168],45,11,177,159,104],
 tuf4060ti:[300,117,62.4,[52,149,246],46,11,217,211,118],
 tuf4070:  [301,118,63,[52,150,248],46,11,219,211,118],
 ventus3060:[235,110,42,[60,176],50,14,183,166,112],
 ventus4060:[199,105,41,[51,148],46,9,152,145,82],
 pulse6600: [193,107,40,[49,144],44,9,176,154,96]
}
export function design(m){
 if(Object.hasOwn(layouts,m.id))return m.id
 if(!m.line||m.snow)return
 return ({
  'ASUS 4060 DUAL 227':'dual4060',
  'ASUS 4060 Ti TUF GAMING 300':'tuf4060ti',
  'ASUS 4070 TUF GAMING 301':'tuf4070',
  'Palit 2060 SUPER JetStream 292':'jet2060s',
  'Sapphire 6600 PULSE 193':'pulse6600',
  'MSI 3060 GeForce RTX 3060 Ventus 2X 12G 235':'ventus3060',
  'MSI 4060 VENTUS 2X BLACK 199':'ventus4060'
 })[[m.maker,m.chip,m.line.replace(/ OC$/,''),m.mm].join(' ')]
}
const rect=(x,y,w,h,r=0)=>r?[[x+r,y],[x+w-r,y],[x+w,y+r],[x+w,y+h-r],[x+w-r,y+h],[x+r,y+h],[x,y+h-r],[x,y+r]]:
 [[x,y],[x+w,y],[x+w,y+h],[x,y+h],[x,y+h]]
const arc=(x,y,r,a,b,n=20)=>Array.from({length:n+1},(_,i)=>{
 const t=(a+(b-a)*i/n)*pi/180
 return [x+r*Math.cos(t),y+r*Math.sin(t)]
})
const path=pts=>new T.Path(pts.map(([x,y])=>new T.Vector2(x,y)))
function sheet(outline,holes,depth,bevel=0){
 const s=new T.Shape(path(outline).getPoints())
 s.holes=holes.map(path)
 return new T.ExtrudeGeometry(s,{depth,bevelEnabled:bevel>0,bevelSegments:1,bevelSize:bevel,bevelThickness:bevel})
}
// Variable pitch impellers. The tip sweep and the leading edge profile
// are independent of blade count. Adjacent TORX blades alternate in section.
function impeller(r,n,curve,wide,reverse){
 const vertices=[],idx=[],rows=14,cols=8
 for(let i=0;i<=rows;i++)for(let j=0;j<=cols;j++){
  const u=i/rows,v=j/cols
  const rad=r*(.218+.781*u-(.016+.065*v**3)*u**8)
  const angle=(curve*(u*u-.21*u)+(1.28-.39*u)*tau/n*v*wide)*(reverse?-1:1)
  const height=r*(.108*v+.052*Math.sin(pi*v)-.042*u*v-.035*u**4+(j===0||j===cols?-.014:0))
  vertices.push(rad*Math.cos(angle),rad*Math.sin(angle),height)
  const a=i*(cols+1)+j,b=a+cols+1
  if(i<rows&&j<cols)idx.push(a,b,a+1,b,b+1,a+1)
 }
 const g=new T.BufferGeometry()
 g.setAttribute('position',new T.Float32BufferAttribute(vertices,3))
 // Keep the winding facing the viewer on counter-rotating impellers.
 const back=idx.slice().reverse()
 g.setIndex(reverse?back:idx);g.computeVertexNormals()
 return g
}
export function signature(body,moving,m){
 const id=design(m)
 if(!id)return false
 const [W,H,D,centres,R,n,end,power,die]=layouts[id]
 const jet=id==='jet2060s',dual=id==='dual4060',tuf=id.startsWith('tuf'),ti=id==='tuf4060ti',
   silver=id==='ventus3060',dark=id==='ventus4060',msi=silver||dark,pulse=id==='pulse6600'
 const b=builder(),{part,poly,box,disc,ring}=b
 const s=Math.min(6.56/W,3.04/H),cy=H/2+(jet?-5:dual?1:0),fy=D-6,base=D-16
 const label=(text,x,y,z,w,h,color=white,face='front',angle=0,rotor=null)=>
  body.label(text,(x-W/2)*s,(y-H/2)*s,(z-D/2)*s,w*s,h*s,color,face,angle,rotor)
 const plate=(c,pts,z=D-1,d=.75,bev=.15)=>poly(c,pts,0,0,z,d,bev)
 function line(c,width,pts,z=D-.28){
  for(let i=1;i<pts.length;i++){
   const [x,y]=pts[i-1],[u,v]=pts[i]
   box(c,(x+u)/2,(y+v)/2,z,Math.hypot(u-x,v-y)+.12,width,.16,0,Math.atan2(v-y,u-x))
  }
 }
 function pipe(c,r,pts){
  part(new T.TubeGeometry(new T.CatmullRomCurve3(pts.map(p=>new T.Vector3(...p))),32,r,10,false),c)
 }
 function screw(x,y,z,side=1,r=2.2){
  disc(black,x,y,z,r+.8,.38,16);disc(steel,x,y,z+side*.27,r,.5,16)
  for(const a of [.35,.35+pi/2])box(black,x,y,z+side*.55,r*1.35,r*.26,.16,0,a)
 }
 // PCB, edge key and short last contact, voltage regulators and die carrier.
 box(0x161b1f,end/2+1,H/2,4,end-2,H-6,1.7)
 for(const [x,w] of [[35,10],[47,69]]){
  box(0x302b22,x+w/2,-3,4,w,14,1.65)
  for(let i=0;i<w;i++)for(const z of [3.11,4.89])
   box(gold,x+i+.5,-6.8,z,.77,i===w-1?4.7:5.8,.15)
 }
 plate(0x292721,[[118,1],[118,-8],[128,-8],[131,-4],[125,-4],[125,1]],3.2,1.6,0)
 box(steel,die,cy,7,48,48,4)
 for(let i=0;i<(jet?9:6);i++){
  const y=14+i*(H-28)/(jet?8:5)
  box(slate,die-43,y,8,10,8,6,.5)
  box(black,die-54,y,6,6,7,2)
  part(new T.CylinderGeometry(3,3,7,12),steel,die-64,y,8,pi/2)
  disc(graphite,die-64,y,11.6,2.4,.15,10)
 }
 // Exposed heatpipes returning into the fin stack.
 const longitudinal=msi||jet
 for(let k=0;k<(jet?5:3);k++){
  const y=H-6-k*6.4,edge=W-7-k*6.3
  pipe(pulse||jet?copper:steel,2.67,[[12,y,10],[die-34,y,10],[die,cy+6*k,9],[edge-18,cy+6*k,10],
   [edge,cy+8*k,13],[edge-3,y-6,base-4],[edge-21,y,base-4],[W*.59,y,base-4]])
 }
 if(longitudinal){
  for(let y=5;y<H-4;y+=1.78)box(y%7<2?slate:trim,W/2,y,(base+12)/2,W-13,.31,base-12)
 }else{
  for(let x=6;x<W-5;x+=1.82){
   const cut=Math.abs(x-power)<(jet?21:12)?17:0
   box(x%8<3?slate:trim,x,(H-cut)/2,(base+12)/2,.32,H-8-cut,base-12)
  }
 }
 for(const x of centres){
  for(const a of [0,pi/3,2*pi/3])box(graphite,x,cy,base+1,2*R+2,3.2,2,0,a+.15)
  disc(black,x,cy,base+3,R*.29,4)
 }
 // Recessed PCIe power socket, keyed cavities and pins.
 function socket(x,cols){
  const w=cols*4.2+1.6
  box(graphite,x,H-9,11,w,15,11,.5)
  box(black,x,H-1.6,11,w-.55,.5,10)
  for(let j=0;j<2;j++)for(let i=0;i<cols;i++){
   const X=x+(i-(cols-1)/2)*4.2,Z=9+j*4.2
   box(black,X,H-1.2,Z,3.6,.68,3.6)
   box(gold,X,H-.75,Z,.79,.53,.79)
   box(slate,X+2,H-1.2,Z,.51,.84,4.1)
  }
  box(slate,x,H-4,17,6,3,2)
 }
 socket(power,4);if(jet)socket(power+17,3)
 // I/O flange. All grille and socket cutouts pass through the metal.
 const span=jet?55:38,ports=jet?['DP','DP','HDMI','DP']:['HDMI','DP','DP','DP']
 const cuts=[],y0=(H-100)/2
 ports.forEach((name,i)=>{
  const y=y0+16+i*21,hd=name==='HDMI',w=hd?14.3:16.5
  const p=hd?[[5,-7],[10,-7],[12,-5],[12,5],[10,7],[5,7]]:
   [[5,-8],[10,-8],[12,-6],[12,8],[5,8]]
  cuts.push(p.map(([u,v])=>[u,v+y]))
  box(steel,5.7,y,8.5,10,w+1,8)
  box(black,.59,y,8.5,.4,w,7.3)
  box(slate,.34,y,8.3,.28,w-3,1.35)
  for(let k=0;k<16;k++)box(gold,.14,y+(k-7.5)*(w-4)/16,8.3,.16,.3,.85)
 })
 if(msi||jet){
  for(let i=0;i<(jet?10:5);i++)for(let j=0;j<18;j++)
   cuts.push(arc(16+i*3.85,y0+8+j*4.5+(i%2)*2.25,1.86,0,300,5))
 }else{
  for(let j=0;j<8;j++){
   const y=y0+6+j*10.4
   for(let i=0;i<2;i++){
    const u=15+10*i
    cuts.push([[u,y],[u+9,y],[u+11,y+7],[u+2,y+7]])
   }
  }
 }
 part(sheet(rect(1,y0,span,100,2),cuts,1.25),steel,1,0,0,0,-pi/2)
 box(steel,-5,y0+99,span/2+1,12,1.4,span)
 for(const u of [8,span-7])box(steel,.32,y0-4,u,1.28,10,9,.48)
 // Vented rear panels. Do not extend the PCB behind a flow-through window.
 const rear=[],carrier=jet||tuf||pulse
 if(carrier)rear.push(rect(die-12,cy-12,24,24,2))
 if(tuf)rear.push(rect(W-68,13,51,H-31,1))
 if(dual)rear.push(rect(190,7,23,H-17,6))
 if(silver)rear.push([[185,58],[229,7],[185,7]],[[229,84],[229,29],[208,76]],[[185,103],[201,78],[185,86]])
 if(dark)rear.push([[158,14],[164,7],[173,7],[158,24]],[[158,33],[181,7],[189,7],[158,43]],
  [[174,40],[191,21],[191,32],[174,51]],[[164,82],[191,51],[191,62],[169,86],[164,86]],[[179,93],[191,79],[191,90],[188,93]])
 if(pulse)rear.push(rect(174,19,12,70,3),rect(141,26,20,7,2),rect(141,72,20,7,2))
 const backShape=[[3,4],[7,1],[power-13,1],[power-13,12],[power+(jet?26:11),12],[power+(jet?26:11),1],[W-11,1],[W-2,10],[W-2,H-10],[W-11,H-1],[7,H-1],[3,H-5]]
 part(sheet(backShape,rear,1.65,.21),tuf?0x47474c:msi?0x36383d:graphite,0,0,.32)
 if(carrier){
  box(0x282e31,die,cy,3,23,23,.32)
  for(let i=-5;i<=5;i++)for(let j=-5;j<=5;j++){
   if((i*3+j*5)%7===0)continue
   box((i+j)%3===0?gold:steel,die+i*1.86,cy+j*1.85,2.52,1.32,.69,.79)
  }
 }
 for(const i of [-1,1])for(const j of [-1,1]){
  const off=tuf?29:jet?26:dual?26:dark?25:32,x=die+off*i,y=cy+off*j
  if(jet||id==='tuf4070'){
   const c=jet?white:steel
   line(c,4.5,[[x,y],[die+17*i,cy+17*j],[die-17*i,cy+17*j]],-.36)
   line(c,4.5,[[die+17*i,cy+17*j],[die+17*i,cy-17*j]],-.36)
  }
  if(dark)plate(graphite,[[x-7*i,y-6*j],[x+6*i,y-6*j],[x+6*i,y+8*j],[x-3*i,y+8*j]],-.21,.24,0)
  disc(black,x,y,-.28,4.4,.74,12)
  screw(x,y,-.7,-1,2.57)
 }
 for(const x of [9,W-13,die-41,die+35])for(const y of [7,H-7])
  if(Math.abs(x-power)>16)screw(x,y,.04,-1,1.7)
 if(tuf){
  for(let j=0;j<3;j++)line(slate,4,[[W-68,17+j*24],[W-15,44+j*24]],-.15)
  line(slate,4,[[W-43,12],[W-43,H-17]],-.16)
  for(let j=0;j<4;j++)for(let k=0;k<4;k++){
   const x=17+k*19+(j%2)*9,y=18+j*26
   if(x>80)continue
   line(0x2d3037,.64,arc(x,y,16,0,360,6),-.13)
   disc(graphite,x+16,y,-.19,1.7,.34,6)
  }
  for(const [x,y] of [[177,17],[203,33]]){
   const pts=[[x,y],[x+21,y+12],[x+21,y+54],[x,y+42],[x,y]]
   line(steel,.78,pts,-.15)
   line(steel,.67,[[x+5,y+4],[x+5,y+20],[x+13,y+25],[x+13,y+48]],-.18)
   for(const [a,b] of pts.slice(0,4))disc(white,a,b,-.3,1.1,.22,6)
  }
  label('TUF',48,92,-.42,22,10,graphite,'rear')
  label('GEFORCE RTX',144,102,-.64,94,15,white,'rear')
  label('Performance Mode  ◂   ▸  Quiet Mode',146,111,-.64,56,3,white,'rear')
 }else if(jet){
  line(trim,6,[[226,16],[242,38],[220,90],[273,79],[235,61],[259,23],[247,95]],-.23)
  label('JETSTREAM',235,42,-.57,90,16,white,'rear')
  for(let i=0;i<3;i++)box(white,15+i*10,57,-.27,8.5,68-i*13,.63)
  for(let i=0;i<32;i++)box(black,15,31+1.6*i,-.69,6,.35+(i%3)*.25,.25)
  label('PALIT',26,55,-.77,27,6,black,'rear',pi/2)
 }else if(pulse){
  line(red,1.8,[[4,54],[13,54],[18,39],[25,67],[32,43],[36,54],[42,27],[53,63],[58,48],[84,48]],-.22)
  line(red,1.8,[[108,48],[121,48]],-.22)
  for(let i=0;i<5;i++)line(graphite,2.2,[[173,32+i*13],[188,21+i*13]],-.28)
  label('RADEON',144,48,-.56,44,9,red,'rear')
  label('PULSE',34,79,-.56,47,10,white,'rear')
  line(red,1.4,[[29,78],[33,78],[35,72],[38,83],[40,78],[45,78]],-.68)
 }else if(dual){
  line(slate,4,[[189,22],[214,47],[189,72]],-.17)
  line(steel,.6,[[53,104],[103,54],[173,11],[195,11],[130,81]],-.26)
  line(steel,.67,[[65,64],[65,43],[80,28],[129,28]],-.23)
  line(steel,1.2,rect(88,39,31,31,4).concat([[92,39]]),-.24)
  label('DUAL',103,54,-.54,26,8,white,'rear')
  label('ASUS',183,6,-.5,24,6,steel,'rear')
  label('GEFORCE RTX',19,55,-.5,86,13,steel,'rear',pi/2)
 }else if(silver){
  line(trim,1,[[3,53],[48,25],[50,3]],-.17)
  line(steel,.93,[[33,64],[49,56],[66,64],[62,84],[49,96],[37,84],[33,64]],-.23)
  label('msi',49,74,-.47,23,11,white,'rear')
  label('GEFORCE',147,43,-.46,63,14,white,'rear')
  label('RTX',127,56,-.46,23,14,white,'rear')
 }else{
  line(graphite,3,[[4,15],[68,87],[94,87]],-.17)
  line(graphite,4,[[112,104],[191,17]],-.28)
  label('GEFORCE RTX',22,54,-.51,84,13,white,'rear',pi/2)
  label('msi',159,54,-.62,36,17,white,'rear',.81)
 }
 // Mouldings and panel lines for each cooler, traced in the front plane.
 const cut=jet?14:dark?12:dual?6:tuf?4:2
 const outline=rect(2,1,W-3,H-2,cut)
 const bores=centres.map(x=>arc(x,cy,R+1.5,0,355,71))
 const shell=tuf?0x494950:silver?0x393b40:dual?0x36393e:0x15181c
 part(sheet(outline,bores,7,.6),shell,0,0,D-8.8)
 const arcFront=(i,a,b,extra=3)=>arc(centres[i],cy,R+extra,a,b)
 if(jet){
  plate(white,[[6,88],[6,108],[121,108],[135,103],[217,103],[281,73],[288,70],[288,25],
   ...arcFront(1,-29,143),[133,88],...arcFront(0,44,136)],D-1.6,1.4)
  plate(white,[[5,47],...arcFront(0,188,309),[135,13],[156,2],[23,2]],D-1.4,1.1)
  for(let i=0;i<5;i++){
   const x=11+38*i
   plate(steel,[[x,104],[x+24,104],[x+29,100],[x+5,100]],D-.13,.45)
   line(white,1.2,[[271,67-9*i],[289,58-9*i]],D-.25)
  }
  for(let j=0;j<3;j++){
   line(black,3,[[13+j*6,33-j*4],[28+j*6,6]],D+.1)
   line(black,2,[[121+j*12,10],[127+j*12,6]],D+.23)
   line(slate,2,[[131,79-6*j],[153,79-6*j],[162,75-6*j]],D-1)
   line(slate,2,[[252,20+j*4],[272,10+j*4],[280,12+j*4]],D-1)
  }
  plate(white,[[238,104],[280,104],[288,97],[288,79]],D-1.2,1.2)
  for(const [x,y] of [[11,94],[119,98],[205,100],[277,76],[19,30]])screw(x,y,D,.99,1.1)
 }else if(dual){
  for(const pts of [[[4,77],[5,100],[9,104],[88,104],[117,78],...arcFront(0,28,149,5)],
    [[102,102],[209,102],[224,91],[224,76],...arcFront(1,26,153,5)],
    [[5,35],[39,3],[5,3]],[[36,4],...arcFront(0,243,326,5),[126,4]]]){
   plate(graphite,pts,D-1.3,1.2,.35)
  }
  for(let i=0;i<2;i++)line(trim,1.2,arcFront(i,0,360,4),D-.24)
  line(steel,.72,[[106,73],[122,73],[122,34],[145,8],[127,8],[103,32],[108,51],[106,73]])
  line(steel,.8,[[18,72],[6,72],[6,40],[29,19]])
  line(steel,.8,[[215,71],[222,71],[222,8],[201,28],[219,28]])
  for(let i=0;i<3;i++)for(let j=0;j<3-i;j++)disc(steel,219-2*i,14+2*j,D,.52,.45,8)
  label('DUAL',114,31,D+.3,14,4,white)
  label('ASUS',15,11,D+.3,17,5,white)
 }else if(tuf){
  line(graphite,1.3,[[4,33],[9,33]],D-1.19)
  line(graphite,1.3,[[71,14],[80,14],[98,32],[107,32]],D-1.08)
  line(graphite,1.3,[[168,14],[179,14],[196,31],[205,31]],D-1.08)
  line(graphite,1.3,[[72,H-4],[100,H-32],[107,H-32]],D-1.08)
  plate(trim,[[66,H-3],[W-92,H-3],[W-97,H-8],[71,H-8]])
  plate(graphite,[[W-95,H-3],[W-84,H+3],[W-14,H+3],[W-4,H-3]])
  line(0xff9c18,2,[[W-76,H],[W-17,H]],D-.12)
  line(0xff6515,2,[[W-42,H],[W-17,H]],D-.03)
  for(const x of [10,W-10])for(const y of [15,H-15])
   line(steel,1,[[x-3,y+3],[x+3,y],[x-3,y-3],[x-3,y+3]])
  label('TUF GAMING',195,H-14,D+.1,39,7)
  label('• • • • • •',196,H-20,D+.12,26,4)
  label('MISSION CAPABILITY',102,16,D+.14,34,4,black)
  label('BUILT TUF',102,12,D+.14,28,3,black)
  for(let i=0;i<3;i++)line(trim,.95,arcFront(i,0,360,3),D-1)
 }else if(msi){
  for(let k=0;k<2;k++){
   const c=silver?steel:slate
   const mirror=pts=>pts.map(([x,y])=>[k?W-x:x,k?H-y:y])
   plate(c,mirror([[4,H-12],[24,H-2],[51,H-2],...arcFront(0,104,151,3)]))
   plate(c,mirror([[W/2,H*.67],[W*.38,H-2],[W*.62,H-2]]))
   plate(black,mirror([[W/2,H*.76],[W*.45,H-7],[W*.55,H-7]]),D-.07,.42)
   plate(trim,mirror([[W/2,H*.78],[W*.47,H-10],[W*.53,H-10]]),D+.35,.2)
   line(black,1.15,mirror([[4,H-25],[29,H-2],[53,H-2]]))
   line(dark?slate:steel,1.28,arcFront(k,4,358,3),D-.93)
   if(silver)plate(steel,mirror([[90,H-2],[140,H-2],...arcFront(1,132,203,3),...arcFront(0,-20,55,3)]),D-1.2,.71)
   else line(trim,1,mirror([[3,27],[3,12],[13,3],[30,3]]))
  }
 }else{
  for(const flip of [false,true]){
   const mirror=pts=>pts.map(([x,y])=>[flip?W-x:x,flip?H-y:y])
   plate(slate,mirror([[3,104],[104,104],[98,97],[63,97],[48,101],[34,97],[3,97]]))
   line(red,.94,mirror([[3,94],[21,94],[33,99],[63,99],[82,94],[97,94],[101,98],[130,98]]))
   line(trim,.7,mirror([[6,82],[6,65],[3,53],[6,35]]))
  }
 }
 // Braces across fin banks, rolled rim, end caps and fasteners.
 for(const x of [10,W-10]){
  box(shell,x,cy,D-12,9,H-32,8,1)
  for(const y of [16,H-16])screw(x,y,D-8)
 }
 for(const x of [14,W-14]){
  for(const y of [H-2,2])box(graphite,x,y,D*.48,9,3,D-11,.6)
 }
 for(let i=0;i<3;i++){
  const y=cy+(i-1)*12
  part(new T.CylinderGeometry(2.8,2.8,5,16),jet||pulse?copper:steel,W-5,y,base-5,0,0,pi/2)
  part(new T.CylinderGeometry(1.3,2.8,2,16),jet||pulse?copper:steel,W-2,y,base-5,0,0,-pi/2)
 }
 for(let i=0;i<4;i++){
  const y=y0+6+i*21
  part(new T.CylinderGeometry(1.6,1.6,.6,12),graphite,-.45,y,12,0,0,pi/2)
  box(steel,-.8,y,12,.2,.4,2.2)
  box(steel,-.8,y,12,.2,2.2,.4)
 }
 if(dual||tuf){
  box(black,die+6,H-2,4,13,6,6)
  box(trim,die+4,H+1,4,5,2.5,4)
  for(let i=0;i<4;i++)box(steel,die+2+i,H+2.3,4,.27,.25,3)
 }
 if(msi||jet){
  for(const y of [3,H-4]){
   pipe(jet?copper:steel,2.47,[[22,y,base-5],[68,y,base-5],[88,y,12],[power-32,y,10]])
   for(let j=0;j<21;j++)box(graphite,W-67+j*2.7,y,D-8,1.1,2.4,8)
  }
 }
 // Side edges of the shroud leave the cooler visible between struts.
 for(const x of [4,W-4])for(let i=0;i<8;i++)
  box(graphite,x,cy+(i-3.5)*10,D-12,5,3,12,.46)
 for(const x of [13,W/2,W-17]){
  for(const y of [4,H-4])box(slate,x,y,base+2,9,4,16,.44)
 }
 const stripe=tuf?slate:jet?white:graphite
 box(stripe,W/2,H-2,D-9,W-13,5,16,.72)
 box(graphite,W/2,2,D-8,W-12,4,12,.6)
 if(tuf)box(0xff9015,W-35,H+.82,D-8,43,.9,2.4,.28)
 if(jet){
  box(black,W*.55,H+.65,D-10,81,1.2,11,.42)
  label('JETSTREAM',W*.55,H+1.44,D-10,67,10,white,'top')
 }else{
  label(pulse?'SAPPHIRE':msi?'msi':'ASUS',W*.16,H+.78,D-9,33,10,pulse?red:white,'top')
  label(pulse?'RADEON':'GEFORCE RTX',W*(tuf?.55:.737),H+.78,D-9,Math.min(W*.42,92),12,pulse?red:white,'top')
 }
 // Hub printing is attached to the rotor, not a stationary floating label.
 centres.forEach((x,i)=>{
  const rotor=builder(),rev=tuf&&i===1,r=R*(dual||tuf?.964:.99)
  for(let j=0;j<n;j++){
   const curve=jet?.68:pulse?.75:silver?.56:dark?.52:dual?.46:.49
   rotor.part(impeller(r,n,curve,silver&&j%2?.86:1,rev),0x344354,0,0,0,0,0,tau*j/n)
  }
  if(tuf||dual)rotor.part(new T.CylinderGeometry(R,R,4,80,1,true),graphite,0,0,1,pi/2)
  if(dark)for(let k=0;k<3;k++){
   rotor.part(new T.CylinderGeometry(r,r,3,24,1,true,k*tau/3,.69*tau/3),slate,0,0,1,pi/2)
  }
  const hub=r*(pulse?.33:jet?.279:dual?.32:.315)
  rotor.disc(black,0,0,0,hub,11,48)
  rotor.disc(dual?trim:graphite,0,0,5.51,hub-.7,.45,48)
  rotor.ring(pulse?red:steel,0,0,5.85,hub-1,.43,52)
  for(let j=0;j<4;j++)rotor.ring(slate,0,0,5.8,hub-2-j*.68,.11,42)
  if(tuf&&i!==1){
   for(const a of [-1,1])for(let k=0;k<2;k++){
    const u=k*4.6+.7
    rotor.poly(ti?white:steel,[[a*u,6-u*.47],[a*(u+3.9),4-u*.47],[a*(u+3.9),-8+u*.48],[a*u,-10+u*.48]],0,0,6,.22,0)
   }
  }else label(pulse?'PULSE':jet?'PALIT':msi?'msi':'ASUS',x,cy,fy+6.33,hub*1.6,msi?10:7,white,'front',0,i)
  moving.push({geometry:rotor.finish().scale(s,s,s),origin:[(x-W/2)*s,(cy-H/2)*s,(fy-D/2)*s],speed:rev?-1:1,type:'fan'})
 })
 body.part(b.finish().translate(-W/2,-H/2,-D/2).scale(s,s,s),null)
 return true
}
