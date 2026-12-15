import * as T from 'three'
import {builder,blade} from './parts.js'
const black=0x090c10, anth=0x20232a, steel=0x494e54, silver=0x979fa7, bright=0xdce1e6, gold=0xc9903b, copper=0xd47e40
const tau=2*Math.PI
function wheel(m,r){
 const {part,disc,ring,finish}=builder()
 const n=m.blades||11
 for(let i=0;i<n;i++)part(blade(n).scale(r/.82,r/.82,1),0x344354,0,0,0,0,0,tau*i/n)
 if(['tuf','dual','tuf30'].includes(m.housing))ring(anth,0,0,.048,r-.013,.025)
 disc(black,0,0,.046,r*.268,.13)
 ring(steel,0,0,.109,r*.245,.009)
 disc(anth,0,0,.111,r*.229,.015)
 for(let i=0;i<5;i++)ring(steel,0,0,.124,r*(.14+i*.017),.0019,36)
 return finish()
}
export function card(b,moving,m){
 const {part,disc,box,poly,ring,screw,label}=b
 const jet=m.housing==='jet',tuf=m.housing.startsWith('tuf'),dual=m.housing==='dual',msi=m.maker==='MSI'
 const pulse=m.housing==='pulse',xs=m.housing==='xs',radeon=m.prefix==='RX'
 const family=radeon?'RADEON RX':'GEFORCE '+m.prefix
 const n=m.count,pitch=n===3?2.08:jet?2.53:xs?2.18:2.46
 const w=pitch*n+.34,h=n===3?2.48:jet?2.78:xs?2.43:2.65,L=w*.5,H=h*.5
 const r=pitch*.456,top=.54*(m.thick||1),body=jet?0x17181c:tuf?0x393a3e:0x20232a
 const centers=Array.from({length:n},(_,i)=>(i-(n-1)/2)*pitch)
 // Open chamfered shroud with circular fan bores.
 function face(z,depth,paint,holes){
  const shape=new T.Shape()
  const corners=[[-L+.18,H],[L-.18,H],[L,H-.18],[L,-H+.18],[L-.18,-H],[-L+.18,-H],[-L,-H+.18],[-L,H-.18]]
  corners.forEach(([x,y],i)=>i?shape.lineTo(x,y):shape.moveTo(x,y))
  shape.closePath()
  if(holes)for(const x of centers){
   const hole=new T.Path();hole.absarc(x,0,r+.04,0,tau,false);shape.holes.push(hole)
  }
  part(new T.ExtrudeGeometry(shape,{depth,bevelSegments:1,bevelSize:.014,bevelThickness:.014,curveSegments:36}),paint,0,0,z)
 }
 face(top-.175,.146,body,true)
 face(-.52,.055,anth,false)
 box(0x10201e,-.06,0,-.39,w-.19,h-.15,.063)
 box(black,0,0,-.295,w-.12,h-.18,.105)
 for(let i=0;i<82;i++){
  const x=-L+.44+.036*i
  if(i===11||i===12)continue
  box(0x182628,x,-H-.042,-.39,.039,.266,.065)
  box(gold,x,-H-.078,-.39,.029,.175,.071)
 }
 box(black,-L+3.68,-H-.008,-.39,.42,.18,.063)
 // Bent copper heatpipes, fin stack, bolts, power and I/O shields.
 for(let j=0;j<4;j++){
  const d=(j-1.5)*.11
  const pts=[[-L+.25,-H+.14,d],[-L,-.74,d],[-L+.18,-.34,d],[0,-.3+d,d],[L-.1,.28+d,d],[L,.89,d],[L-.31,H-.1,d]]
  part(new T.TubeGeometry(new T.CatmullRomCurve3(pts.map(p=>new T.Vector3(...p))),36,.051,8,false),jet?copper:silver)
 }
 for(let i=0;i<124;i++){
  const x=(i/123-.5)*(w-.41)
  box(i%4?steel:silver,x,0,(top-.53)/2,.019,h-.14,top+.035)
 }
 for(const s of [-1,1]){
  box(black,-L+.57,s*(H-.17),0,.87,.067,top+.57)
  box(steel,0,s*(H-.05),top-.15,w-.36,.09,.26,.026)
  for(const x of [-L+.19,0,L-.19])screw(x,s*(H-.18),top+.027)
  for(const x of [-L+.24,-1.25,1.25,L-.24])disc(silver,x,s*(H-.19),-.532,.031,.023,12)
 }
 box(black,L-1,H-.03,-.21,.78,.28,.399,.02)
 for(let j=0;j<2;j++)for(let i=0;i<4;i++)box(steel,L-1.265+i*.173,H+.104,-.30+j*.175,.125,.02,.116)
 box(silver,-L-.088,-.03,-.02,.051,h+.06,1.06,.02)
 box(silver,-L-.20,H,-.02,.26,.05,1.06)
 for(let j=0;j<4;j++){
  const y=.7-j*.497
  box(steel,-L-.137,y,-.273,.105,.38,.177,.024)
  box(black,-L-.179,y,-.273,.04,.32,.115,.008)
  box(gold,-L-.201,y,-.273,.01,.256,.018)
 }
 for(let j=0;j<4;j++)for(let i=0;i<14;i++)part(new T.CylinderGeometry(.076,.076,.01,6),black,-L-.116,-1+i*.15+(j%2)*.07,.009+.136*j,0,0,Math.PI/2)
 const rim=msi&&m.housing!=='black'&&n===2?silver:jet?bright:steel
 for(let i=0;i<n;i++){
  const x=centers[i]
  ring(black,x,0,top-.037,r+.031,.021,80)
  ring(tuf?steel:rim,x,0,top-.014,r+.071,.012,80)
  moving.push({geometry:wheel(m,r),origin:[x,0,top-.128],speed:i===1&&n===3?-1:1,type:'fan'})
  if(pulse||xs)ring(pulse?0xd83621:0x9aca31,x,0,top+.003,r*.266,.012)
  const symbol=tuf&&i!==1?'TUF':pulse?'PULSE':m.maker.toUpperCase()
  label(symbol,x,0,top+.006,.36,symbol.length>5?.096:.133,bright)
  if(xs||m.housing==='mech')ring(rim,x,0,top-.009,r+.084,.038)
 }
 for(const s of [-1,1]){
  const y=s*H
  if(jet){
   poly(bright,[[-L+.10,y-s*.15],[-L+.32,y], [L-.24,y],[L-.06,y-.16*s],[L-.07,y-.83*s],[L-.66,y-.21*s],[.44,y-.16*s],[0,y-.49*s],[-.43,y-.16*s],[-L+.78,y-.21*s],[-L+.1,y-.82*s]],0,0,top,.048,.009,0)
   for(let j=0;j<3;j++)box(black,s*(L-.24-.128*j),-s*(H-.29),top+.061,.067,.39,.014,0,.68)
   for(let j=0;j<3;j++)box(steel,0,s*(H-.57-.1*j),top,.68-.13*j,.056,.03)
  }else if(pulse){
   box(steel,0,y-s*.072,top,w-.26,.095,.044)
   box(0xe74421,0,y-s*.136,top+.028,w-.31,.021,.025)
   for(let j=0;j<4;j++)box(m.chip==='7600'?0xdb3117:steel,(j-1.5)*.084,s*(H-.332),top+.015,.031,.472,.027,0,-.55)
  }else if(msi){
   for(const x of [-L+.13,...(n===3?[-pitch/2,pitch/2]:[0]),L-.13]){
    const sign=x<0?-1:1
    poly(rim,[[0,y],[sign*-.8,y],[sign*-.4,y-.226*s],[0,y-.67*s],[.122*sign,y-.50*s]],x,0,top,.058)
    for(let i=0;i<4;i++)box(black,x-sign*(.085+.08*i),s*(H-.2),top+.079,.035,.23,.016,0,-.62*sign*s)
   }
  }else{
   for(let j=1;j<n;j++){
    const x=(j-n/2)*pitch
    poly(dual?steel:body,[[-.55,y],[.51,y],[.26,y-s*.4],[0,y-s*.79],[-.23,y-s*.4]],x,0,top,.035)
    for(let i=0;i<4;i++)box(black,x,y-s*(.18+i*.102),top+.048,.54-.106*i,.022,.015)
   }
   for(const d of [-1,1]){
    poly(tuf?steel:anth,[[L*d-.14*d,y],[d*(L-.94),y],[d*(L-.54),y-s*.27],[d*(L-.07),y-s*.78],[d*L,y-s*.52]],0,0,top,.041)
    for(let k=0;k<4;k++)box(black,d*(L-.16-.061*k),s*(H-.33),top+.057,.023,.34,.015,0,s*d*.69)
   }
  }
 }
 if(tuf){
  poly(steel,[[L-1.89,H],[L-1.72,H+.156],[L-.31,H+.156],[L-.14,H]],0,0,top-.29,.25)
  box(m.housing==='tuf30'?0xff9a22:0xd08b2c,L-1,H+.103,top-.018,1.37,.036,.03)
  label('TUF GAMING',0,H-.104,top+.088,1.04,.17,bright)
 }else if(dual){
  for(const s of [-1,1]){
   box(silver,s*.24,s*.91,top+.06,.024,1.05,.022,0,.54)
   box(steel,s*(L-.24),s*.918,top+.06,.34,.154,.018,0,.52)
  }
 }
 for(let i=0;i<12;i++)box(black,L-1+i*.076,0,-.539,.048,1.55,.026,0,-.32)
 for(const x of [-1,1])for(const y of [-1,1])disc(silver,-.68+x*.51,y*.51,-.548,.067,.028,12)
 box(steel,-.68,0,-.54,.87,.88,.036,.025)
 box(black,-.68,0,-.565,.695,.695,.028)
 for(let j=0;j<4;j++)for(let i=0;i<6;i++)box(nickelTone(i),-1+i*.123,-.25+j*.156,-.584,.052,.10,.018)
 label(family+' '+m.chip,-.53,.91,-.55,2.54,.21,bright,'back')
 box(anth,-.52,H+.008,.025,3.15,.053,.462)
 label(jet?'JETSTREAM   /   PALIT':family,-.52,H+.039,.025,2.36,.29,bright,'top')
}
function nickelTone(i){return i%2?steel:silver}
