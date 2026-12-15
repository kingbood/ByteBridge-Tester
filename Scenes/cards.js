import {signature} from './signature.js'
import * as T from 'three'
import {builder,blade} from './parts.js'
const black=0x090c10, anth=0x20232a, steel=0x494e54, silver=0x979fa7, bright=0xdce1e6, gold=0xc9903b, copper=0xd47e40
const tau=2*Math.PI
function wheel(m,r){
 const {part,disc,ring,box,finish}=builder()
 const n=m.blades||11
 if(m.housing==='blower'){
  disc(anth,0,0,.01,r,.04)
  for(let j=0;j<n;j++)box(steel,.72*r*Math.cos(tau*j/n),.72*r*Math.sin(tau*j/n),.05,.46*r,.031,.091,0,tau*j/n+.17)
 }else for(let i=0;i<n;i++)part(blade(n).scale(r/.82,r/.82,1),m.snow?0xdbdee3:m.housing==='kfa2'?0x939fae:0x344354,0,0,0,0,0,tau*i/n)
 if(['tuf','dual','tuf30'].includes(m.housing))ring(anth,0,0,.048,r-.013,.025)
 disc(black,0,0,.046,r*.268,.13)
 ring(steel,0,0,.109,r*.245,.009)
 disc(anth,0,0,.111,r*.229,.015)
 for(let i=0;i<5;i++)ring(steel,0,0,.124,r*(.14+i*.017),.0019,36)
 return finish()
}
export function card(b,moving,m){
 if(signature(b,moving,m))return
 const {part,disc,box,poly,ring,screw,label}=b
 const jet=m.housing==='jet',tuf=m.housing.startsWith('tuf'),dual=m.housing==='dual',msi=m.maker==='MSI'
 const pulse=m.housing==='pulse',xs=m.housing==='xs',radeon=m.prefix==='RX'
 const family=radeon?'RADEON RX':'GEFORCE '+m.prefix
 const n=m.count,fe=m.housing==='founders',edition20=fe&&m.chip.startsWith('2')
 const reverseOnly=fe&&!edition20&&!m.chip.startsWith('5')&&!/^(3060|3070$)/.test(m.chip)
 const factor=m.mm?T.MathUtils.clamp(m.mm/(n===3?320:n===1?184:251),.88,1.055):1
 const pitch=(n===3?2.08:jet?2.53:xs?2.18:2.46)*factor
 const w=fe?6.24:n<2?m.housing==='blower'||m.housing==='water'?5.41:4.15:pitch*n+.34
 const h=n===3?2.48:jet?2.78:xs?2.43:2.65,L=w*.5,H=h*.5
 const r=n===1?.945:Math.min(pitch*.456,H-.20),top=.54*(m.thick||1)
 const body=m.snow?0xe0e4ea:jet?0x17181c:tuf?0x393a3e:fe?0x0d0e10:0x20232a
 const centers=Array.from({length:n},(_,i)=>n===1?(w>5?1.321:.52):(i-(n-1)/2)*(fe?3.554:pitch))
 // Open chamfered shroud with circular fan bores.
 function face(z,depth,paint,holes){
  const shape=new T.Shape()
  const corners=[[-L+.18,H],[L-.18,H],[L,H-.18],[L,-H+.18],[L-.18,-H],[-L+.18,-H],[-L,-H+.18],[-L,H-.18]]
  corners.forEach(([x,y],i)=>i?shape.lineTo(x,y):shape.moveTo(x,y))
  shape.closePath()
  if(holes)for(const x of centers){
   if(fe&&(holes===2?x>0||!reverseOnly:reverseOnly&&x<0))continue
   const hole=new T.Path();hole.absarc(x,0,r+.04,0,tau,false);shape.holes.push(hole)
  }
  part(new T.ExtrudeGeometry(shape,{depth,bevelSegments:1,bevelSize:.014,bevelThickness:.014,curveSegments:36}),paint,0,0,z)
 }
 face(top-.175,.146,body,true)
 face(-.52,.055,m.snow?silver:anth,fe?2:0)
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
 // Power socket and upper contact row
 const hp=m.prefix==='RTX'&&parseInt(m.chip)>=4070&&!/^(5050|5060)/.test(m.chip)
 const pins=hp?6:4
 box(black,L-1,H-.03,-.21,.78,.28,.399,.02)
 if(hp)for(let i=0;i<4;i++)box(gold,L-1.12+i*.079,H+.122,-.04,.034,.03,.046)
 for(let j=0;j<2;j++)for(let i=0;i<pins;i++){const x=L-1+(i-(pins-1)/2)*.69/pins;box(steel,x,H+.104,-.30+j*.175,.53/pins,.02,.116);box(black,x,H+.114,-.30+j*.175,.37/pins,.012,.081)}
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
  if(i===0&&reverseOnly){
   const geo=wheel(m,r);geo.rotateY(Math.PI)
   moving.push({geometry:geo,origin:[x,0,-.56],speed:-1,type:'fan'})
   ring(silver,x,0,-.55,r+.046,.039)
   continue
  }
  ring(black,x,0,top-.037,r+.031,.021,80)
  ring(tuf?steel:rim,x,0,top-.014,r+.071,.012,80)
  moving.push({geometry:wheel(m,r),origin:[x,0,top-.128],speed:i===1&&n===3?-1:1,type:'fan'})
  if(pulse||xs)ring(pulse?0xd83621:0x9aca31,x,0,top+.003,r*.266,.012)
  const symbol=fe?'RTX':tuf&&i!==1?'TUF':pulse?'PULSE':m.maker.toUpperCase()
  label(symbol,x,0,top+.006,.36,symbol.length>5?.096:.133,bright)
  if(xs||m.housing==='mech')ring(rim,x,0,top-.009,r+.084,.038)
 }
 for(const s of [-1,1]){
  const y=s*H
  if(fe||m.housing==='water'||m.housing==='challenger')continue
  if(jet){
   poly(bright,[[-L+.10,y-s*.15],[-L+.32,y], [L-.24,y],[L-.06,y-.16*s],[L-.07,y-.83*s],[L-.66,y-.21*s],[.44,y-.16*s],[0,y-.49*s],[-.43,y-.16*s],[-L+.78,y-.21*s],[-L+.1,y-.82*s]],0,0,top,.048,.009,0)
   for(let j=0;j<3;j++)box(black,s*(L-.24-.128*j),-s*(H-.29),top+.061,.067,.39,.014,0,.68)
   for(let j=0;j<3;j++)box(steel,0,s*(H-.57-.1*j),top,.68-.13*j,.056,.03)
  }else if(pulse){
   box(steel,0,y-s*.072,top,w-.26,.095,.044)
   box(0xe74421,0,y-s*.136,top+.028,w-.31,.021,.025)
   for(let j=0;j<4;j++)box(m.chip==='7600'?0xdb3117:steel,(j-1.5)*.084,s*(H-.332),top+.015,.031,.472,.027,0,-.55)
  }else if(msi&&n>1){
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
 // Distinctive shroud construction and anodized highlights.
 const style=m.housing,red=0xcd2031,ice=0x75dafa
 const trim=m.snow?0xbcc4cc:style==='kfa2'?0x999ba3:steel
 if(fe){
  const rail=m.chip.startsWith('2')?bright:m.chip.startsWith('5')?silver:0xa99e8d
  for(const s of [-1,1]){
   box(rail,0,s*(H-.057),top,w-.19,.135,.11,.046)
   box(rail,s*(L-.065),0,top,.131,h-.18,.11,.045)
   if(edition20)continue
   for(let j=0;j<2;j++){
    const alt=j?-1:1
    box(rail,s*.6,alt*H*.46,top+.018,.136,1.79,.124,.046,-s*alt*.78)
    if(!reverseOnly)box(rail,s*.6,alt*H*.46,-.57,.14,1.8,.121,.043,-s*alt*.78)
   }
  }
  for(let i=0;i<18;i++)for(const side of [-1,1]){
   const y=(i-8.5)*.11
   box(steel,side*(L-.206),y,top-.008,.257,.027,.014)
  }
  if(edition20){
   box(silver,0,0,top+.018,.85,h-.15,.063,.029)
   label('RTX',0,.156,top+.059,.6,.26,black)
   label(m.chip,0,-.17,top+.059,.65,.178,black)
  }else{
   for(let j=0;j<67;j++){
    const x=(j-33)*.036
    for(const s of [-1,1]){
     const height=Math.max(.012,H-.13-Math.abs(x))
     box(steel,x,s*(H-.1-height/2),top-.011,.012,height,.017)
    }
   }
   if(reverseOnly)label('RTX '+m.chip,centers[0],0,top+.02,1.4,.242,silver)
  }
 }else if(style==='water'){
  const x=n?-.94:0
  box(steel,x,0,top,1.59,1.59,.18,.08)
  for(let i=0;i<36;i++)box(i%3?copper:gold,x-.69+i*.039,0,top+.103,.021,1.41,.03)
  disc(black,x,0,top+.152,.615,.141)
  ring(ice,x,0,top+.22,.59,.024)
  label(m.maker.toUpperCase(),x,0,top+.235,.94,.171,bright)
  for(const s of [-1,1]){
   part(new T.CylinderGeometry(.123,.123,.33,16),silver,x+s*.23,H+.061,.066)
   part(new T.CylinderGeometry(.097,.097,.18,16),black,x+s*.23,H+.254,.066)
  }
 }else if(style==='rock'){
  for(const s of [-1,1])for(let i=0;i<64;i++){
   const x=(i-31.5)*(w-.34)/64
   const c=[0x287ad6,0x4535a7,0x94d3ff,0x5d559e,0x1386bc,0xc0adff]
   const near=Math.min(...centers.map(t=>Math.abs(t-x)))
   const ht=Math.min(.57,H-Math.sqrt(Math.max(0,(r+.12)**2-near**2)))
   poly(c[(i*5+Math.floor(i/7))%6],[[-.055,0],[.055,0],[.026,s*ht]],x,-s*(H-.03),top,.015+.009*(i%4),.002)
  }
 }else if(style==='strix'||style==='astral'){
  for(const s of [-1,1]){
   for(let i=0;i<15;i++){
    const d=.076*i
    box(style==='astral'?silver:s>0?0x3057bd:red,s*(1.93-d),s*(H-.15),top+.082,.042,.28,.022,0,-.78)
   }
   box(silver,s*(L-.07),0,top,.1,h-.32,.124,.032)
  }
  for(let i=0;i<38;i++)box(new T.Color().setHSL(i/47,.94,.61),L+.024,-H+.2+i*(h-.4)/38,.1,.041,.061,.64)
  if(style==='astral'){
   const geo=wheel(m,.78);geo.rotateY(Math.PI)
   moving.push({geometry:geo,origin:[L-1.11,0,-.659],speed:-1,type:'fan'})
   disc(black,L-1.11,0,-.585,.948,.038,60)
   ring(silver,L-1.11,0,-.674,.84,.025)
  }
  label(style==='astral'?'ROG ASTRAL':'ROG STRIX',-1.91,H-.125,top+.097,1.33,.183,bright)
 }else if(style==='nitro'||style==='sapphire'||style==='amd'){
  for(const s of [-1,1]){
   box(style==='amd'?red:ice,0,H*s,top-.034,w-.43,.047,.07)
   for(let j=0;j<26;j++)box(trim,s*(L-.086),-.94+.074*j,top,.116,.032,.032)
  }
  label(style==='amd'?'RADEON':'SAPPHIRE',0,H-.117,top+.103,1.08,.14,bright)
 }else if(style==='challenger'&&n===2){
  for(const s of [-1,1]){
   const Y=s*(H-.01)
   poly(black,[[-.912,Y],[0,Y-.42*s],[.813,Y],[.45,Y],[0,Y-.17*s],[-.52,Y]],0,0,top+.018,.062)
   poly(steel,[[-.91,Y],[0,Y-.41*s],[-.41,Y]],0,0,top+.088,.016,.005,0)
   for(const t of [-1,1]){
    poly(anth,[[L*t,.54*s],[L*t,s*1.14],[t*(L-.21),Y],[t*(L-.82),Y],[t*(L-.42),s*1.02]],0,0,top+.02,.091)
    screw(t*(L-.126),s*.82,top+.116)
   }
  }
 }else if(style==='legend'||style==='asrock'){
  for(const s of [-1,1])for(let i=0;i<8;i++){
   box(i%3?trim:style==='challenger'?0xf0af32:ice,s*(.52+i*.113),s*(H-.127),top+.082,.074,.283,.032,0,-.44)
  }
 }else if(style==='msi'||style==='aorus'||style==='gigabyte'){
  for(const s of [-1,1])for(let j=0;j<3;j++){
   box([0xed3194,0xff9832,0x71c8fc][j],s*(.87+.164*j),s*(H-.128),top+.102,.066,.329,.037,0,-.728)
  }
 }else if(style==='palit'||style==='kfa2'){
  for(const s of [-1,1])for(let i=0;i<10;i++){
   box(trim,s*(L-.115),-.72+.16*i,top,.132,.065,.037,0,.39)
  }
 }
 // Rear components and board traces, kept in the same static mesh.
 if(!fe){
  for(const edge of [-1,1]){
   for(let i=0;i<18;i++){
    const x=(i-9)*.157
    box(i%2?steel:anth,x,edge*.761,-.542,.099,.022,.012)
    box(steel,x+.051,edge*.792,-.54,.011,.078,.012,0,-.52*edge)
   }
   for(const x of [-L+.33,L-.33]){
    disc(black,x,edge*.82,-.549,.068,.025,12)
    disc(silver,x,edge*.82,-.563,.041,.018,8)
    box(black,x,edge*.82,-.574,.052,.009,.006,0,.785)
   }
  }
  if(m.line)label(m.maker.toUpperCase()+'   /   '+m.gb+' GB',0,-.957,-.56,1.71,.143,bright,'back')
 }
 if(!fe&&m.line)label(m.line.toUpperCase().slice(0,20),0,-H+.122,top+.114,1.31,.123,m.snow?black:bright)
 for(let i=0;i<12;i++)box(black,L-1+i*.076,0,-.539,.048,1.55,.026,0,-.32)
 if(!fe){
 for(const x of [-1,1])for(const y of [-1,1])disc(silver,-.68+x*.51,y*.51,-.548,.067,.028,12)
 box(steel,-.68,0,-.54,.87,.88,.036,.025)
 box(black,-.68,0,-.565,.695,.695,.028)
 for(let j=0;j<4;j++)for(let i=0;i<6;i++)box(nickelTone(i),-1+i*.123,-.25+j*.156,-.584,.052,.10,.018)
 label(family+' '+m.chip,-.53,.91,-.55,2.54,.21,bright,'back')
 }
 box(anth,-.52,H+.008,.025,3.15,.053,.462)
 label(jet?'JETSTREAM   /   PALIT':family,-.52,H+.039,.025,2.36,.29,bright,'top')
}
function nickelTone(i){return i%2?steel:silver}
