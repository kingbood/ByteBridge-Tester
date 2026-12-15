import * as T from 'three'
const black=0x101215,ink=0x242729,grey=0x54585b,steel=0x99a3ae,al=0xc9cdd0,white=0xf5f7fc,pin=0xd5a64e

// Hand-drawn contact meshes. The builder reads indexed parts into the same
// rigid body as the PCB, so the strips need no separate materials or draws.
function mesh(xyz,faces){
 const g=new T.BufferGeometry()
 g.setAttribute('position',new T.Float32BufferAttribute(xyz,3))
 g.setIndex(faces)
 g.computeVertexNormals()
 return g
}
// One face for printed traces and ink. A connector wraps around the edge
// of the board, with a separate normal along the narrow exposed end.
const print=mesh([-.5,-.5,0, .5,-.5,0, .5,.5,0, -.5,.5,0],[0,1,2, 0,2,3])
const finger=mesh([
 -.5,-.5,.5, .5,-.5,.5, .5,.5,.5, -.5,.5,.5,
 -.5,-.5,-.5, .5,-.5,-.5, .5,.5,-.5, -.5,.5,-.5,
 .5,-.5,.5, .5,-.5,-.5, .5,.5,-.5, .5,.5,.5
],[0,1,2, 0,2,3, 4,6,5, 4,7,6, 8,9,10, 8,10,11])

// Rear LGA strips. X is measured in contact pitches, Y in model units.
// The three lengths cover the whole field around the capacitor cutout.
const lands=[
 .106,-.0255,0, .894,-.0255,0, .894,.0255,0, .106,.0255,0,
 1.106,-.0255,0, 1.894,-.0255,0, 1.894,.0255,0, 1.106,.0255,0,
 2.106,-.0255,0, 2.894,-.0255,0, 2.894,.0255,0, 2.106,.0255,0,
 3.106,-.0255,0, 3.894,-.0255,0, 3.894,.0255,0, 3.106,.0255,0,
 4.106,-.0255,0, 4.894,-.0255,0, 4.894,.0255,0, 4.106,.0255,0,
 5.106,-.0255,0, 5.894,-.0255,0, 5.894,.0255,0, 5.106,.0255,0,
 6.106,-.0255,0, 6.894,-.0255,0, 6.894,.0255,0, 6.106,.0255,0,
 7.106,-.0255,0, 7.894,-.0255,0, 7.894,.0255,0, 7.106,.0255,0
]
const six=[0,2,1, 0,3,2, 4,6,5, 4,7,6, 8,10,9, 8,11,10,
           12,14,13, 12,15,14, 16,18,17, 16,19,18, 20,22,21, 20,23,22]
const seven=[...six,24,26,25, 24,27,26]
const eight=[...seven,28,30,29, 28,31,30]
// The B550 socket has recessed openings on the front, facing the other way.
const socketHoles=[
 -.0105,-.0105,0, .0105,-.0105,0, .0105,.0105,0, -.0105,.0105,0,
 .0275,-.0105,0, .0485,-.0105,0, .0485,.0105,0, .0275,.0105,0,
 .0655,-.0105,0, .0865,-.0105,0, .0865,.0105,0, .0655,.0105,0,
 .1035,-.0105,0, .1245,-.0105,0, .1245,.0105,0, .1035,.0105,0,
 .1415,-.0105,0, .1625,-.0105,0, .1625,.0105,0, .1415,.0105,0,
 .1795,-.0105,0, .2005,-.0105,0, .2005,.0105,0, .1795,.0105,0,
 .2175,-.0105,0, .2385,-.0105,0, .2385,.0105,0, .2175,.0105,0
]
const holes6=mesh(socketHoles.slice(0,72),six).rotateX(Math.PI)
const holes7=mesh(socketHoles,seven).rotateX(Math.PI)
// Tapered AM4 pin, smooth shaft and a flat end. The root is buried in
// the green substrate. Independent tip vertices keep the gold highlight.
const leg=mesh([
 -.014,-.014,-.052, .014,-.014,-.052, .014,.014,-.052, -.014,.014,-.052,
 -.010,-.010,-.242, .010,-.010,-.242, .010,.010,-.242, -.010,.010,-.242,
 -.010,-.010,-.242, .010,-.010,-.242, .010,.010,-.242, -.010,.010,-.242
],[0,4,5, 0,5,1, 1,5,6, 1,6,2, 2,6,7, 2,7,3, 3,7,4, 3,4,0, 8,10,9, 8,11,10])

export function processor(b,m){
 const {part,poly,box,label,disc}=b
 const am4=m.socket==='AM4',am5=m.socket==='AM5',long=m.socket==='1700',intel=!am4&&!am5
 const Y=long?1.95:1.67
 box(0x104739,0,0,0,3.34,2*Y,.108,.031)
 box(0x133d30,0,0,.053,3.27,Y*2-.073,.012)
 poly(pin,[[-1.60,-Y+.06],[-1.41,-Y+.06],[-1.6,-Y+.25]],0,0,.064,.006,0)
 const topPad=print.clone().scale(.044,.035,1),sidePad=print.clone().scale(.044,.054,1)
 for(const s of [-1,1]){
  for(let i=0;i<31;i++){
   const x=(i-15)*.096
   if((i*7)%11<6)part(topPad,pin,x,s*(Y-.08),.07)
   if(i%3===0)part(sidePad,pin,s*1.6,x,.069)
  }
  if(intel||am5)for(const y of long?[-1.33,1.33]:[.89]){
    disc(black,s*1.64,y,.061,.071,.013,16)
  }
 }
 if(am5){
  const edge=[[-1.48,-.41],[-1.48,.41],[-1.05,.41],[-1.05,1.02],[-1.48,1.02],[-1.48,1.48],[-1.02,1.48],[-1.02,1.05],[-.41,1.05],[-.41,1.48],[.41,1.48],[.41,1.05],[1.02,1.05],[1.02,1.48],[1.48,1.48],[1.48,1.02],[1.05,1.02],[1.05,.41],[1.48,.41],[1.48,-.41],[1.05,-.41],[1.05,-1.02],[1.48,-1.02],[1.48,-1.48],[1.02,-1.48],[1.02,-1.05],[.41,-1.05],[.41,-1.48],[-.41,-1.48],[-.41,-1.05],[-1.02,-1.05],[-1.02,-1.48],[-1.48,-1.48],[-1.48,-1.02],[-1.05,-1.02],[-1.05,-.41]]
  poly(steel,edge,0,0,.09,.181,.019)
  for(const s of [-1,1])for(const t of [-1,1])for(let i=0;i<4;i++){
   const x=(.53+.12*i)*s
   box(pin,x,1.28*t,.09,.072,.149,.046)
   box(steel,1.28*t,x,.09,.149,.072,.046)
  }
 }else{
  const w=intel?1.43:1.5
  box(black,0,0,.099,2*w,2*Y-.35,.081,.05)
  box(steel,0,0,.155,2*w,2*Y-.37,.16,.066)
  if(intel){
   for(const s of [-1,1]){
    box(grey,s*1.33,0,.221,.192,1.25,.04,.019)
    box(al,s*1.34,0,.25,.165,1.15,.019,.008)
    for(const t of [-1,1])box(al,s*1.26,t*(Y-.52),.25,.27,.54,.11,.047)
   }
  }
  box(al,0,0,.25,intel?2.45:2.87,2*Y-.46,.115,.063)
  if(!long)disc(grey,1.045,1.193,.312,.045,.009,18)
 }
 // Socket-side contact field, not a pinout or working interface.
 if(am4){
  for(let x=0;x<38;x++)for(let y=0;y<38;y++){
   if(x>=13&&x<25&&y>=13&&y<25)continue
   part(leg,pin,(x-18.5)*3.11/38,(y-18.5)*3.12/38)
  }
 }else{
  // Half rows, from the centre out. Rotate the opposite half in the XY
  // plane to keep both sides facing the viewer from the rear.
  const pitch=3.11/(am5?44:long?40:36),rows=long?46:am5?44:36
  const strip6=mesh(lands.slice(0,72),six).scale(pitch,1,1)
  const strip7=mesh(lands.slice(0,84),seven).scale(pitch,1,1)
  const strip8=mesh(lands,eight).scale(pitch,1,1)
  const centre=am5?strip7:strip6,mid=am5||long?strip7:strip6,outer=am5?strip8:mid
  for(let row=0;row<rows;row++){
   const offset=row-(rows-1)/2,y=offset*(2*Y-.22)/rows
   for(const s of [-1,1]){
    const angle=s<0?Math.PI:0
    if(Math.abs(offset)>(am5?7:6))part(centre,pin,0,y,-.0665,0,0,angle)
    part(mid,pin,s*(am5?7:6)*pitch,y,-.0665,0,0,angle)
    part(outer,pin,s*(am5?14:long?13:12)*pitch,y,-.0665,0,0,angle)
   }
  }
 }
 const capacitorLine=print.clone().scale(.042,.062,1).rotateX(Math.PI)
 for(let x=-3;x<=3;x++)for(let y=-4;y<=4;y++){
  if((x+y)%3===0)continue
  box(steel,x*.117,y*.1,-.078,.08,.062,.047)
  part(capacitorLine,ink,x*.117,y*.1,-.109)
 }
 const z=am5?.296:.311
 if(intel){
  label('INTEL® CORE™ '+m.code.slice(0,2).toUpperCase(),0,.555,z,1.94,.232,grey)
  label(m.code,0,.216,z,1.38,.228,grey)
  label('LGA '+m.socket,0,-.116,z,.97,.135,grey)
  label('INTEL',0,-.81,z,.68,.13,grey)
 }else{
  label('AMD',0,.706,z,.73,.265,grey)
  label('RYZEN',0,.18,z,am5?1.88:2.35,.476,grey)
  label('AMD Ryzen '+m.code,0,-.36,z,1.76,.165,grey)
  label('SOCKET '+m.socket,0,-.72,z,.72,.088,grey)
 }
}
export function other(b,m){
 const {part,box,disc,ring,screw,label}=b
 if(m.id==='beast'){
  box(black,0,0,0,5.83,1.36,.1,.041)
  for(const s of [-1,1]){
   box(ink,0,.126,.112*s,5.9,1.171,.15,.057)
   for(let j=0;j<7;j++)box(grey,s*(1.84+j*.138),.58,.19*s,.044,.22,.031,0,-.57)
   for(let j=0;j<5;j++)box(black,s*1.92,-.398+j*.069,.197*s,1.77,.027,.02)
   box(black,s*2.9,.13,.01,.17,.14,.402)
  }
  const ddr=finger.clone().scale(.186,.028,.12).rotateZ(-Math.PI/2)
  for(let i=0;i<144;i++)if(i!==67)part(ddr,pin,(i-71.5)*.0395,-.5875)
  for(let i=0;i<4;i++)box(i%2?black:grey,.05+i*.13,.09,.207,.074,1.33,.038,0,.68)
  label('FURY',-1.29,.047,.212,1.677,.45,al)
  label('KINGSTON',-1.64,.39,.212,.896,.106,steel)
  label('BEAST',1.82,.066,.213,1.027,.179,al)
  label('DDR4',2.52,.451,.215,.47,.108,white)
 }else if(m.id==='nv3'){
  box(0x16478a,0,0,0,6.1,1.677,.073,.02)
  const m2=finger.clone().scale(.229,.038,.083)
  for(let i=0;i<29;i++)if(i!==4&&i!==5)part(m2,pin,2.947,(i-14)*.054)
  ring(pin,-2.974,0,.04,.18,.035);disc(black,-2.98,0,.04,.155,.03)
  for(let i=0;i<7;i++)for(const s of [-1,1])box(steel,2.697,s*(.156+i*.09),.056,.123,.052,.04)
  for(let i=0;i<4;i++)box(black,-1.998+i*1.279,0,.093,1.16,1.27,.14,.024)
  box(white,-.066,0,.17,5.19,1.383,.023,.01)
  box(0x154886,-.066,.564,.19,5.18,.231,.01)
  label('Kingston',-1.83,.56,.201,1.261,.184,white)
  label('NV3',-1.94,.081,.21,1.09,.39,black)
  label('PCIe 4.0   NVMe   M.2',-.24,.085,.21,1.85,.173,black)
  label('CE    FCC    RoHS',1.43,-.445,.21,1.63,.197,black)
  const thin=print.clone().scale(.012,.257,1),thick=print.clone().scale(.031,.257,1)
  for(let j=0;j<76;j++)part(j%3?thin:thick,black,-2.408+j*.037,-.423,.201)
 }else if(m.id==='a400'){
  box(ink,0,0,0,4.75,3.31,.32,.096)
  box(steel,0,0,.158,4.686,3.24,.03,.013)
  box(0x424343,0,0,.178,4.627,3.18,.025,.013)
  for(const x of [-1.77,1.77])for(const y of [-1.37,1.37]){
   disc(black,x,y,.203,.166,.035);screw(x,y,.228)
  }
  label('Kingston',.656,-.118,.203,2.72,.66,black)
  label('A400',-1.481,-.159,.205,.935,.342,ink)
  box(black,0,0,-.17,3.33,2.2,.03)
  label('Kingston   SATA  6Gb/s',0,0,-.193,2.86,.24,al,'back')
 }else if(m.id==='barracuda'){
  box(ink,0,0,0,3.32,4.65,.65,.128)
  box(steel,0,0,.326,3.31,4.62,.121,.057)
  box(white,0,.019,.394,3.07,4.13,.027,.012)
  box(0x66af34,0,1.46,.414,3.04,1.16,.025)
  disc(black,0,.624,.433,1.16,.036,80)
  label('Seagate',0,1.827,.457,1.29,.275,white)
  label('BARRACUDA',0,.73,.458,2.11,.29,white)
  label('COMPUTE',0,.251,.457,1.11,.17,0x93d952)
  label('SATA     6 Gb/s',0,-.94,.446,1.899,.234,ink)
  const thin=print.clone().scale(.012,.359,1),thick=print.clone().scale(.033,.359,1)
  for(let i=0;i<60;i++)part(i%4?thin:thick,black,-1.29+i*.043,-1.55,.441)
  for(const s of [-1,1])for(const t of [-1,1])screw(1.48*s,2.13*t,.417)
  box(0x155041,0,-.9,-.35,3.1,2.6,.083,.05)
  for(let i=0;i<3;i++)box(ink,i-.89,-1.03,-.43,.57,.566,.09)
 }else{
  box(0x191b1d,0,0,0,3.93,3.93,.074,.034)
  const trace=print.clone().scale(.006,3.77,1)
  for(let j=0;j<76;j++)part(trace,j%5?ink:grey,-1.781+j*.047,0,.043)
  for(let x of [-1.36,-.79,.02])for(let i=0;i<7;i++){
   box(steel,x+i*.074,1.79,.113,.055,.164,.145)
   box(black,x+i*.074,1.541,.123,.058,.162,.148)
  }
  box(grey,-.313,.715,.111,1.104,1.104,.152)
  box(black,-.313,.715,.189,.504,.504,.016)
  for(let j=-13;j<=13;j++){
   const y=.715+j*.038
   part(holes7,ink,-.807,y,.196)
   part(holes7,ink,-.047,y,.196)
   if(Math.abs(j)<7)continue
   part(holes7,ink,-.541,y,.196)
   part(holes6,ink,-.275,y,.196)
  }
  for(let s of [-1,1]){
   box(black,-.313,.715+s*.699,.166,1.361,.171,.23,.022)
   for(let x of [-.837,.21])screw(x,.715+s*.699,.282)
  }
  for(let i=0;i<4;i++){
   box(ink,.745+i*.205,.773,.157,.157,2.13,.223)
   box(black,.745+i*.205,.773,.271,.063,2.03,.024)
   for(let s of [-1,1])box(steel,.745+i*.205,.773+s*1.062,.236,.13,.132,.127)
  }
  for(let j=0;j<6;j++){
   box(steel,-1.787,1.666-j*.435,.272,.375,.372,.451,.014)
   box(black,-1.981,1.666-j*.435,.27,.021,.254,.278)
  }
  for(let i=0;i<13;i++)box(ink,-1.233,.107+i*.123,.259,.499,.088,.413)
  box(ink,1.08,-1.01,.176,.914,.742,.229,.03)
  label('msi',1.08,-1.01,.302,.67,.26,steel)
  box(steel,-.411,-.713,.167,2.24,.183,.21)
  box(black,-.411,-.713,.271,2.112,.058,.027)
  box(ink,-.637,-.359,.14,1.68,.383,.18,.032)
  label('M.2 SHIELD',-.637,-.359,.24,1.178,.123,steel)
  for(let i=0;i<2;i++)box(black,-1.243,-1.172-i*.393,.149,.614,.161,.207)
  disc(steel,-.517,-1.322,.108,.208,.122)
  for(let i=0;i<24;i++)for(let j=0;j<2;j++)box(pin,-1.681+i*.137,-1.86+j*.07,.106,.031,.034,.127)
  for(let j=0;j<12;j++)for(let i=0;i<2;i++)box(black,1.655+i*.115,1.31-j*.106,.21,.103,.096,.313)
  for(let j=0;j<4;j++)box(black,1.777,-.7-j*.239,.162,.282,.206,.229)
  for(let x of [-1.79,.487,1.8])for(let y of [-1.611,1.831])ring(steel,x,y,.064,.052,.013,14)
 }
}
