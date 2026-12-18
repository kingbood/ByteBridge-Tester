import * as T from 'three'
import {RoundedBoxGeometry} from 'three/examples/jsm/geometries/RoundedBoxGeometry.js'
import {mergeGeometries} from 'three/examples/jsm/utils/BufferGeometryUtils.js'
import models from './laptops.json'

const clean=s=>String(s||'').toLowerCase().replace(/[^a-z0-9]/g,'')
function identify({maker,model,family}){
 const vendor=clean(maker),codes=[clean(model),clean(family)]
 const hits=models.filter(p=>(vendor.includes(p.maker)||p.maker==='hp'&&vendor.includes('hewlettpackard'))&&
  codes.some(c=>c===clean(p.name)||c===p.maker+clean(p.name)||p.aliases.some(a=>p.maker==='lenovo'?c.startsWith(a):c.includes(a))))
 return hits.length===1?hits[0]:null
}
const palette={silver:0xc2c6cd,white:0xe1e5ef,black:0x282932,blue:0x495975,gray:0x626671}
function build(p){
 const [w,d,h]=p.size,[span,hinge,offset,pad,side,rear]=p.shape,has=f=>p.features.includes(f)
 const deck=palette[p.color],ink=0x10121a,metal=0xa4adbc,t=h*.72,z=-d/2+rear+6
 const accent=has('red')?0xff3046:has('green')?0x83ef40:has('amber')?0xffac29:has('cyan')?0x52ceff:has('gold')?0xe9bb7c:metal
 const all=new T.Group(),lid=new T.Group()
 all.add(lid);lid.position.set(0,0,z);lid.rotation.x=-.31
 const parts=new Map()
 function box(color,x,y,z,a,b,c,r=0,parent=all){
  const geo=r?new RoundedBoxGeometry(a,b,c,1,r):new T.BoxGeometry(a,b,c).toNonIndexed()
  geo.translate(x,y,z)
  if(!parts.has(parent))parts.set(parent,new Map())
  const map=parts.get(parent)
  if(!map.has(color))map.set(color,[])
  map.get(color).push(geo)
 }
 box(deck,0,-t/2,0,w,t,d,4)
 box(ink,0,-t,0,w-6,1,d-6,1)
 for(const x of [-1,1]){
  for(const s of [-1,1])box(ink,x*w*.34,-t-1.6,s*d*.4,48,2,6,1)
  for(let i=0;i<3;i++)box(ink,x*w/2,-t*.47,-d*.24+i*24,.6,4,i===1?14:10)
  for(let i=0;i<17;i++)box(ink,x*(w*.14+i*4),-t-1,-d*.2,1,1,has('game')?47:23)
  if(has('game'))for(let i=0;i<18;i++)box(ink,x*(w*.27+i*4),-t*.5,-d/2,2,t*.58,1)
  if(has('sides'))for(let i=0;i<27;i++)box(ink,x*(w/2-9),.25,i*3-63,9,.5,1)
 }
 if(has('optical'))box(ink,w/2,-t*.48,35,.6,7,125)
 if(has('grill'))for(let i=-48;i<=48;i++)box(ink,i*w/115,.25,z+16,1,.5,9)
 if(has('rgb'))for(let i=0;i<12;i++)box(new T.Color().setHSL(i/12,.9,.55).getHex(),(i-5.5)*w/13,-t*.6,d/2,w/13,2,1)
 for(const x of span?[-1,1]:[0])box(has('red')?accent:ink,x*span*w/200,1,z,w*hinge/100,7,10,3)
 const width=w-side*2,height=width/(has('tall')?1.6:16/9),top=has('nocam')?5:Math.max(7,side*.8)
 const H=Math.max(height+top+10,d-rear-7),th=h*.28
 const back=has('silverlid')?palette.silver:has('darklid')?ink:deck
 const panel=(col,x,y,z,a,b,c,r=0)=>box(col,x,y,z,a,b,c,r,lid)
 panel(back,0,H/2,-th/2,w,H,th,3)
 panel(ink,0,H/2,.1,w-2,H-2,.6)
 if(!has('nocam'))panel(0x424e62,0,has('chin')?6:H-top/2,.7,3,3,1,1)
 if(has('point')){panel(metal,-w*.36,H-22,-th,44,6,1);panel(0xef303b,-w*.36+13,H-17,-th,2,2,1)}
 else panel(accent,0,H/2,-th,has('game')?19:31,has('game')?18:5,1,1)
 const screen=new T.PlaneGeometry(width,height)
 // The texture is local and static, with no background rendering loop.
 const texture=document.createElement('canvas')
 texture.width=768;texture.height=has('tall')?480:432
 const ctx=texture.getContext('2d'),bg=ctx.createLinearGradient(0,0,768,420)
 bg.addColorStop(0,'#030912');bg.addColorStop(.7,'#102446');bg.addColorStop(1,'#0c101b')
 ctx.fillStyle=bg;ctx.fillRect(0,0,768,480)
 for(let j=0;j<52;j++){
  ctx.beginPath();ctx.moveTo(-20,240+j*4)
  ctx.bezierCurveTo(180,530-j*4,460,20+j*11,790,45+j*2)
  ctx.strokeStyle=j%7?'#539fff79':'#d5eaff99';ctx.stroke()
 }
 ctx.fillStyle='#f8f6f1';ctx.font='bold 46px sans-serif';ctx.fillText('ByteBridge',46,84)
 ctx.font='19px sans-serif';ctx.fillText('H A R D W A R E    T E S T E R',48,120)
 const map=new T.CanvasTexture(texture);map.colorSpace=T.SRGBColorSpace
 const display=new T.Mesh(screen,new T.MeshBasicMaterial({map}))
 display.position.set(0,H-top-height/2,.7);lid.add(display)
 // Keyboard rows use differing key widths, with a separate numeric block.
 const pitch=Math.min((w-(has('sides')?36:20))/(has('num')?19.5:15),19),step=Math.min(19,(d-rear-91)/6)
 const left=-pitch*(has('num')?9.75:7.5),start=z+(has('grill')?35:25)
 const key=(x,row,units,mark)=>{
  const y=start+step*row,kw=units*pitch-2
  box(has('pale')?metal:0x1b1c22,x,1,y,kw,2,step-2,1)
  box(mark?accent:has('pale')?ink:0xcbd1e8,x,2.1,y,mark?9:3,.35,mark?6:1)
 }
 ;[[15,1],[13,1,2],[13,1.5,.5],[11,1.8,2.2],[10,2.3,2.7],[3,1.25,1.25,1.25,5.75,1,1,1]].forEach(([n,...extra],row)=>{
  const units=Array(n).fill(1)
  if(extra.length>1)units.unshift(extra.shift())
  if(row)units.push(...extra)
  let x=left
  units.forEach((v,i)=>{key(x+pitch*v/2,row,v,has('game')&&(row===2&&i===2||row===3&&i>=1&&i<=3));x+=v*pitch})
  if(has('num'))for(let j=0;j<4;j++)key(left+(16+j)*pitch,row,1,false)
 })
 const front=d/2-8,available=front-(start+5.6*step)-(has('buttons')?11:0),depth=Math.min(pad*.63,available)
 box(ink,offset,.3,front-depth/2,pad,.7,depth,1)
 box(deck,offset,.75,front-depth/2,pad-2,.4,depth-2)
 if(has('buttons'))for(let i=-1;i<=1;i++)box(ink,offset+i*pad/3,1,front-depth-6,pad/3-1,2,9,1)
 if(has('point'))box(0xe80d31,0,3,start+step*3.5,6,5,6,2)
 for(const [parent,map] of parts)for(const [color,geos] of map){
  parent.add(new T.Mesh(mergeGeometries(geos),new T.MeshStandardMaterial({color,roughness:.55,metalness:.25})))
  geos.forEach(g=>g.dispose())
 }
 return all
}
function viewer(canvas){
 const renderer=new T.WebGLRenderer({canvas,alpha:true,antialias:true}),scene=new T.Scene(),camera=new T.PerspectiveCamera(36,1,1,3000)
 const light=new T.DirectionalLight(0xfffaff,2.3);light.position.set(-2,4,3)
 scene.add(light,new T.HemisphereLight(0xffffff,0x96a6cf,2))
 let item,drag,yaw=-.48,pitch=.38
 function draw(){
  if(!item||!canvas.clientWidth)return
  const w=canvas.clientWidth,h=canvas.clientHeight
  renderer.setSize(w,h,false);camera.aspect=w/h;camera.position.z=Math.max(675,850/camera.aspect)
  camera.updateProjectionMatrix();item.rotation.set(pitch,yaw,0,'XYZ');renderer.render(scene,camera)
 }
 function clear(){
  item?.traverse(o=>{o.geometry?.dispose();o.material?.map?.dispose();o.material?.dispose()})
  if(item)scene.remove(item)
  item=null;renderer.clear()
 }
 canvas.onpointerdown=e=>{canvas.setPointerCapture(e.pointerId);drag=e}
 canvas.onlostpointercapture=()=>drag=null
 canvas.onpointermove=e=>{if(drag){yaw+=(e.clientX-drag.clientX)*.013;pitch=Math.max(-1.5,Math.min(1.5,pitch+(e.clientY-drag.clientY)*.012));drag=e;draw()}}
 new ResizeObserver(draw).observe(canvas)
 return p=>{clear();if(p){item=build(p);item.position.y=-65;scene.add(item);draw()}}
}
window.Laptop3D={models,identify,viewer,build}
