import {card} from './cards.js'
import {processor,other} from './devices.js'
import * as T from 'three'
import {RoundedBoxGeometry} from 'three/addons/geometries/RoundedBoxGeometry.js'
import {mergeGeometries} from 'three/addons/utils/BufferGeometryUtils.js'
import vanes from './vane.json' with {type:'json'}
import detail from './detailing.json' with {type:'json'}

// Authored meshes. Keep the two narrow edge loops that catch the fan highlights.
// The same indexed part may be placed many times. part() works on a copy.
function mesh({positions,faces}){
  const g=new T.BufferGeometry()
  g.setAttribute('position',new T.Float32BufferAttribute(positions,3))
  g.setIndex(faces);g.computeVertexNormals()
  return g
}
const pad=mesh(detail.pad),finger=mesh(detail.finger),etching=mesh(detail.etching)
const washer=mesh(detail.washer),head=mesh(detail.head)
const fan9=mesh({positions:vanes.swept9,faces:vanes.faces})
const fan11=mesh({positions:vanes.swept11,faces:vanes.faces})
const fan14=mesh({positions:vanes.swept14,faces:vanes.faces})

// Coordinates are normalized to a 300 mm graphics board. The front is +Z.
// Static parts share a single draw call per rigid body. Only the rotors move.
const tau=Math.PI*2
const black=0x06090e, pcb=0x12262c, rubber=0x111722, iron=0x303d50, carbon=0x1a2433,
  nickel=0x8597ae, chrome=0xc0cfdd, gold=0xc4883f, copper=0xd77547,
  indicator=0x1f73c2, frost=indicator, amber=0xffc165
export function builder(mark){
  const parts=[]
  function part(geometry,c,x=0,y=0,z=0,a=0,b=0,d=0){
    const g=geometry.index?geometry.toNonIndexed():geometry
    g.deleteAttribute('uv')
    if(c!==null){
      const col=new T.Color(c), rgb=new Float32Array(g.attributes.position.count*3)
      for(let i=0;i<rgb.length;i+=3) col.toArray(rgb,i)
      g.setAttribute('color',new T.BufferAttribute(rgb,3))
    }
    g.rotateX(a);g.rotateY(b);g.rotateZ(d);g.translate(x,y,z);parts.push(g)
  }
  const box=(c,x,y,z,w,h,d,r=0,a=0)=>part(r?new RoundedBoxGeometry(w,h,d,1,r):new T.BoxGeometry(w,h,d),c,x,y,z,0,0,a)
  const disc=(c,x,y,z,r,h,n=36)=>part(new T.CylinderGeometry(r,r,h,n),c,x,y,z,Math.PI/2)
  // Fine printed circles are flush with the front of the metal. Tubular
  // surrounds and the rear fan instead need a silhouette from either side.
  const ring=(c,x,y,z,r,w=.012,n=60)=>w<=.021*r&&z>0 ?
    part(etching.clone().scale(r,r,1),c,x,y,z+w):
    part(new T.TorusGeometry(r,w,5,Math.min(n,r<.3?24:48)),c,x,y,z)
  const trace=(c,x,y,z,w,h,angle=0,back=false)=>part(pad.clone().scale(w,h,1),c,x,y,z,0,back?Math.PI:0,angle)
  const contact=(x,y,z,w,h,d)=>part(finger.clone().scale(w,h,d),gold,x,y,z)
  function poly(c,points,x,y,z,depth=.04,bev=.01,angle=0){
    const path=new T.Shape(points.map(([u,v])=>new T.Vector2(u,v)))
    part(new T.ExtrudeGeometry(path,{depth,bevelSegments:1,bevelSize:bev,bevelThickness:bev,bevelEnabled:bev>0}),c,x,y,z,0,0,angle)
  }
  function screw(x,y,z){
    part(washer,black,x,y,z+.008);part(head,nickel,x,y,z+.009)
    trace(rubber,x,y,z+.019,.039,.012,.65)
  }
  function logo(x,y,z,s=1,back=false){
    if(!mark)return
    const scale=.31*s/100
    part(mark.clone().scale(scale,scale,1),indicator,x,y,z,0,back?Math.PI:0)
  }
  function finish(){const g=mergeGeometries(parts);for(const p of parts)p.dispose();return g}
  return {part,box,disc,ring,poly,screw,logo,finish,trace,contact}
}
export function blade(count=11){
  return (count===9?fan9:count===14?fan14:fan11).clone()
}
export function rotor(){
  const {part,disc,ring,finish}=builder()
  for(let i=0;i<11;i++)part(blade(),0x344354,0,0,0,0,0,tau*i/11)
  disc(black,0,0,.049,.227,.122);ring(nickel,0,0,.109,.211,.009,36)
  disc(iron,0,0,.11,.193,.026);disc(rubber,0,0,.125,.168,.006)

  return finish()
}
function gpu(b,moving){
  const {box,disc,ring,poly,logo,screw}=b
  // Backplate, thermal pads, bus fingers, heat pipes and actual cooling fins.
  box(iron,0,0,-.4,6.45,2.1,.155,.07)
  box(pcb,-.04,0,-.27,6.42,2.12,.087,.04)
  box(rubber,0,0,-.18,6.41,2.08,.13)
  box(pcb,-1.23,-1.115,-.28,3.21,.26,.067)
  for(let i=0;i<69;i++){
    if(i===11||i===12)continue
    b.contact(-2.8+.046*i,-1.164,-.28,.031,.147,.079)
  }
  for(const y of [-.84,-.74,.81]) box(copper,0,y,.011,6.45,.086,.13,.033)
  for(let i=0;i<118;i++)box(i%3?iron:nickel,i*.054-3.15,0,-.008,.022,2.075,.373)
  for(const x of [-3.23,3.23])box(iron,x,0,.051,.09,2.02,.52,.042)
  box(nickel,-3.33,-.065,.01,.067,2.42,.97,.019)
  box(chrome,-3.443,1.128,.01,.29,.061,.975,.02)
  for(let j=0;j<4;j++)box(black,-3.38,.647-j*.437,-.12,.074,.322,.16)
  for(let j=0;j<2;j++)box(nickel,-3.33,-1.364,.315-j*.6,.063,.21,.23)
  box(0x151f2c,0,0,.223,6.51,2.12,.112,.053)
  for(const side of [-1,1]){
    const y=side*1.024
    box(nickel,0,y,.33,6.39,.122,.292,.039)
    box(carbon,0,y+.004*side,.462,6.28,.082,.054,.023)
    box(side===1?indicator:frost,0,y+.004*side,.497,4.35,.013,.012)
    box(iron,0,y+.036*side,-.355,6.32,.081,.14,.026)
    for(let i=0;i<22;i++)b.trace(rubber,-2.98+i*.284,y*.84,-.492,.126,.27,-.49,true)
    for(const x of [-3.142,-1.73,1.73,3.142])screw(x,side*.901,.472)
    for(const x of [-1.045,1.045]){
      poly(nickel,[[-.56,side*.955],[-.275,side*.72],[-.07,side*.26],[.07,side*.26],[.275,side*.72],[.56,side*.955]],x,0,.29,.166,.019)
      poly(iron,[[-.33,side*.943],[0,side*.434],[.33,side*.943]],x,0,.474,.01,.003)
      for(let j=0;j<4;j++)b.trace(black,x,side*(.91-.081*j),.497,.47-.092*j,.037)
    }
    for(const u of [-1,1]){
      poly(iron,[[3.241*u,.97*side],[2.685*u,.97*side],[3.177*u,.385*side],[3.241*u,.385*side]],0,0,.285,.169,.018)
      for(let j=0;j<4;j++)box(j===0?indicator:nickel,u*(2.94+j*.081),side*.761,.481,.024,.302,.017,0,-u*side*.552)
    }
  }
  box(iron,2.135,1.067,-.124,.68,.125,.38,.025)
  for(let i=0;i<6;i++)for(let j=0;j<2;j++)box(black,1.88+i*.1,1.114,-.208+j*.149,.066,.048,.093)
  for(let j=0;j<3;j++){
    const x=(j-1)*2.093
    disc(black,x,0,.294,.995,.04,64)
    for(let t=-14;t<=14;t++)b.trace(0x1f3140,x+t*.055,0,.3245,.014,Math.sqrt(.74-t*t*.003025)*2)
    ring(iron,x,0,.384,.942,.078);ring(chrome,x,0,.450,.966,.016)
    ring(0x477082,x,0,.419,.868,.023);ring(j===1?indicator:frost,x,0,.44,.856,.009)
    for(let i=0;i<40;i++)b.trace(i%5===0?indicator:nickel,x+Math.cos(i*tau/40)*.918,Math.sin(i*tau/40)*.918,.4695,.023,.009,i*tau/40)
    logo(x,0,.514,.91)
    moving.push({geometry:rotor(),origin:[x,0,.382],speed:j===1?-1:1,type:'fan'})
  }
  box(carbon,0,0,-.488,2.72,1.28,.084,.052)
  box(rubber,0,0,-.538,1.07,1.07,.08,.04);box(iron,0,0,-.595,.85,.85,.072,.062)
  for(const x of [-1.26,1.26]) for(const y of [-.53,.53])disc(nickel,x,y,-.55,.064,.03)
  logo(0,0,-.636,2.1,true)
}
function chips(b,x,y,z,n,w,h){
  for(let i=0;i<n;i++){
    const u=x+i*w
    b.box(black,u,y,z,w*.88,h,.105,.032)
    b.box(iron,u,y,z+.057,w*.24,.021,.011)
    for(let j=0;j<5;j++)for(let d of [-1,1])b.box(nickel,u+(j-2)*w*.15,y+d*(h*.5+.016),z-.011,.036,.061,.037)
  }
}
function cpu(b){
  const {box,logo}=b
  box(pcb,0,0,0,3.15,3.15,.188,.072)
  box(black,0,0,.123,2.815,2.815,.154,.088)
  box(nickel,0,0,.229,2.708,2.708,.22,.115)
  box(chrome,0,0,.32,2.445,2.455,.132,.081)
  box(0x7592a6,0,0,.388,2.18,2.18,.012,.005)
  for(let i=0;i<19;i++)for(let j=0;j<19;j++)
    if(Math.abs(i-9)>4||Math.abs(j-9)>4)b.trace(gold,(i-9)*.157,(j-9)*.157,-.1,.111,.111,0,true)
  for(let i=0;i<22;i++)for(const d of [-1,1]){
    box(i%5?gold:indicator,d*1.48,(i-10.5)*.127,.106,.133,.066,.038)
    box(nickel,(i-10.5)*.127,d*1.477,.106,.068,.134,.037)
  }
  box(carbon,0,0,.412,1.17,1.17,.063,.029)
  logo(0,0,.452,3.24)
  for(let i=0;i<12;i++)box(i%2?iron:gold,-.918+i*.055,-.829,.41,.031,.205,.013)
}
function ram(b){
  for(const d of [-1,1]){
    const y=d*.717,z=-d*.401
    b.box(pcb,0,y,z,5.63,1.15,.098,.035)
    b.box(carbon,0,y+.124,z,5.77,.985,.18,.09)
    b.box(nickel,0,y+.55,z,5.28,.15,.23,.06)
    b.box(indicator,0,y+.622,z,5.024,.083,.167,.031)
    chips(b,-2.288,y+.046,z+.102,8,.65,.511)
    for(const u of [-1,1])b.box(iron,u*2.7,y+.108,z+.115,.21,.827,.139,.032,.24*u)
    for(let i=-49;i<=49;i++)if(i!==3)b.contact(i*.055,y-.484,z,.037,.165,.119)
    b.box(iron,0,y+.042,z+.211,1.441,.67,.102,.049)
    b.logo(0,y+.042,z+.274,1.777)
  }
}
function ssd(b){
  b.box(pcb,0,0,0,6.03,1.723,.12,.068)
  for(let i=0;i<27;i++)if(i!==5)b.box(gold,2.893,-.764+i*.058,0,.244,.041,.148)
  chips(b,-1.837,0,.131,3,1.178,1.216)
  b.box(iron,1.647,0,.127,1.023,1.023,.151,.073);b.logo(1.647,0,.21,2.08)
  b.ring(nickel,-2.78,0,.054,.143,.033);b.disc(black,-2.78,0,.059,.127,.013)
  for(let i=0;i<13;i++)for(const d of [-1,1]){
    b.box(i%3?nickel:copper,1.002+i*.123,d*.699,.123,.064,.147,.083)
    b.box(i%2?gold:iron,-2.451+i*.297,d*.782,.074,.216,.019,.012)
  }
  for(let j=0;j<7;j++)b.box(j===1?indicator:nickel,2.467,-.302+j*.098,.115,.249,.043,.066)
}
function hdd(b,moving){
  b.box(nickel,0,0,-.23,4.42,3.01,.56,.14);b.box(rubber,0,0,.028,4.24,2.876,.197,.09)
  for(const x of [-2,0,2])for(const y of [-1.285,1.285])b.screw(x,y,.131)
  const platter=builder()
  platter.disc(chrome,0,0,0,1.261,.116,78)
  for(const radius of [1.236,1.16,.975,.901,.72])platter.ring(nickel,0,0,.059,radius,.006)
  platter.disc(iron,0,0,.098,.428,.121);platter.disc(nickel,0,0,.171,.189,.06)
  for(let i=0;i<6;i++)platter.screw(Math.sin(tau*i/6)*.32,Math.cos(tau*i/6)*.32,.163)
  moving.push({geometry:platter.finish(),origin:[-.71,0,.211],speed:1.75,type:'disk'})
  b.box(iron,1.57,.607,.198,.78,1.299,.17,.082)
  b.poly(chrome,[[-.46,.11],[1.274,-.708],[1.839,-.43],[1.71,-.046],[1.352,-.197]],0,0,.469,.071)
  b.disc(carbon,1.44,-.432,.522,.223,.118);b.disc(nickel,1.44,-.432,.59,.133,.084)
  b.box(amber,-.41,.11,.485,.148,.098,.083);b.logo(1.569,.746,.312,1.65)
}
function board(b){
  b.box(pcb,0,0,0,3.97,3.32,.105,.071)
  for(let i=0;i<36;i++)b.trace(i%5?iron:gold,-1.549+i*.078,.009,.066,.008,3.07)
  b.box(black,-.31,.662,.128,1.33,1.295,.133,.037)
  b.box(nickel,-.31,.662,.218,1.115,1.061,.132,.027);b.box(carbon,-.31,.662,.302,.94,.883,.09,.052)
  b.logo(-.31,.662,.354,1.91)
  for(let i=0;i<4;i++){
    b.box(i%2?iron:nickel,.691+i*.238,.574,.159,.131,1.789,.239)
    b.box(black,.691+i*.238,.574,.282,.039,1.69,.019)
    b.box(nickel,-1.754,1.159-i*.712,.264,.467,.538,.401,.038)
  }
  for(let i=0;i<3;i++){
    b.box(iron,-.213,-.402-i*.46,.162,2.058,.169,.221)
    b.box(i===0?indicator:rubber,-.213,-.402-i*.46,.275,1.943,.044,.026)
    b.disc(nickel,1.669,.096+i*.547,.162,.126,.22,14)
  }
  for(let i=0;i<8;i++){
    b.box(nickel,-1.18,.095+i*.194,.151,.192,.141,.205)
    b.box(iron,1.326,-.662-i*.101,.128,.735,.066,.156)
  }
  for(let i=0;i<14;i++)b.box(gold,-1.145+i*.21,-1.532,.136,.076,.064,.159)
}
export function assembly(kind,mark,profile){
  const b=builder(mark),moving=[],labels=[]
  b.label=(text,x,y,z,w,h,color,face='front',angle=0,rotor=null)=>labels.push({text,x,y,z,w,h,color,face,angle,rotor})
  if(profile?.kind===kind){
    if(kind==='gpu')card(b,moving,profile)
    else if(kind==='cpu')processor(b,profile)
    else other(b,profile)
  }else ({gpu,cpu,ram,ssd,hdd,mb:board})[kind](b,moving)
  return {parts:[{geometry:b.finish(),origin:[0,0,0],speed:0,type:'body'},...moving],labels}
}
