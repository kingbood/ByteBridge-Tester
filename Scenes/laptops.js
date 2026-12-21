import {noiseWarning} from './noise.js'
import {stream} from './stream.js'
import {decal,keyboard,lidArt,sockets,wallpaper} from './notebook-art.js'
import * as T from 'three'
import {RoundedBoxGeometry} from 'three/examples/jsm/geometries/RoundedBoxGeometry.js'
import {mergeGeometries} from 'three/examples/jsm/utils/BufferGeometryUtils.js'
import models from './laptops.json'

import {selectBody} from './notebook-match.js'
const identify=info=>selectBody(models,info)
const palette={ink:0x282931,alu:0xc2c6cd,frost:0xe9ebf2,graphite:0x464954,carbon:0x202129,navy:0x465573,sky:0x92a6ba,slate:0x656a74,charcoal:0x4c4a4b,silver:0xc2c6cd,white:0xe1e5ef,black:0x282932,blue:0x495975,gray:0x626671}
function build(p){
 const [w,d,h]=p.size,[span,hinge,offset,pad,side,rear]=p.shape,has=f=>p.features.includes(f)
 const deck=palette[p.finish],ink=0x10121a,metal=0xa4adbc,t=h*.72,z=-d/2+rear+6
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
 box(deck,0,-t/2,0,w,t,d,p.design==='xps'?5:has('game')?2:3.5)
 box(has('game')?ink:metal,0,-t*.77,0,w+.08,.45,d+.08,.2)
 for(const x of [-1,1])decal(all,x*(w/2+.18),-t/2,0,d,t,x===-1?'left':'right',(c,w,h)=>sockets(p,c,w,h,x===-1?0:1))
 if(p.ports[2]!=='-')decal(all,0,-t/2,-d/2-.2,w,t,'back',(c,w,h)=>sockets(p,c,w,h,2))
 if(['legion','legionY','loq'].includes(p.design)){
  for(const x of [-1,1])box(p.design==='loq'?0x2997c2:ink,x*w*.372,-t*.82,-d/2,76,2,2)
 }
 box(ink,0,-t,0,w-6,1,d-6,1)
 for(const x of [-1,1]){
  for(const s of [-1,1])box(ink,x*w*.34,-t-1.6,s*d*.4,48,2,6,1)

  for(let i=0;i<17;i++)box(ink,x*(w*.14+i*4),-t-1,-d*.2,1,1,has('game')?47:23)
  if(has('game'))for(let i=0;i<18;i++)box(ink,x*(w*.27+i*4),-t*.5,-d/2,2,t*.58,1)
  if(has('sides'))for(let i=0;i<27;i++)box(ink,x*(w/2-9),.25,i*3-63,9,.5,1)
 }
 if(has('optical'))box(ink,w/2,-t*.48,35,.6,7,103)
 if(has('grill'))for(let i=-48;i<=48;i++)box(ink,i*w/115,.25,z+16,1,.5,9)
 if(p.design==='rog')for(let i=0;i<12;i++)box(new T.Color().setHSL(i/12,.9,.55).getHex(),(i-5.5)*w/13,-t*.6,d/2,w/13,2,1)
 for(const x of span?[-1,1]:[0])box(has('red')?accent:ink,x*span*w/200,1,z,w*hinge/100,7,10,3)
 const width=w-side*2,height=width/(has('tall')?1.6:16/9),top=has('nocam')?5:Math.max(7,side*.8)
 const H=Math.max(height+top+10,d-rear-7),th=h*.28
 const back=has('silverlid')?palette.silver:has('darklid')?ink:p.design==='spin'?0x525460:deck
 const panel=(col,x,y,z,a,b,c,r=0)=>box(col,x,y,z,a,b,c,r,lid)
 panel(back,0,H/2,-th/2,w,H,th,3)
 panel(ink,0,H/2,.1,w-2,H-2,.6)
 if(!has('nocam'))panel(0x424e62,0,has('chin')?6:H-top/2,.7,3,3,1,1)
 decal(lid,0,H/2,-th-.15,w,H,'back',(c,w,h)=>lidArt(p,c,w,h))
 const chin=H-top-height
 const label=({think:'ThinkPad',carbon:'ThinkPad',legion:'LEGION',legionY:'LEGION',zephyrus:'ROG ZEPHYRUS',rog:'ROG STRIX',nitro:'acer',nitro2:'acer',omen:'OMEN',victus:'V',zen:'ASUS ZenBook',predator:'PREDATOR',vivo:'ASUS Vivobook'})[p.design]||p.maker.toUpperCase()
 if(chin>=7)decal(lid,0,chin/2,.67,82,chin,'front',(c,w,h)=>{
  c.textAlign='center';c.textBaseline='middle';c.font='bold '+Math.min(h*.57,6)+'px Arial';c.fillStyle='#b8bcc3';c.fillText(label,w/2,h/2)
 },384)
 const screen=new T.PlaneGeometry(width,height)
 // The texture is local and static, with no background rendering loop.
 const texture=document.createElement('canvas')
 texture.width=768;texture.height=has('tall')?480:432
 wallpaper(p,texture.getContext('2d'),texture.width,texture.height)
 const map=new T.CanvasTexture(texture);map.colorSpace=T.SRGBColorSpace
 const display=new T.Mesh(screen,new T.MeshBasicMaterial({map}))
 display.position.set(0,H-top-height/2,.7);lid.add(display)
 const {start,step}=keyboard(p,box,all,w,d,z,t,ink,accent)
 const front=d/2-8,available=front-(start+5.6*step)-(has('buttons')?11:0),depth=Math.min(pad*.63,available)
 box(['nitro','zen','g3'].includes(p.design)?new T.Color(p.tint).getHex():ink,offset,.3,front-depth/2,pad,.7,depth,1)
 box(deck,offset,.75,front-depth/2,pad-2,.4,depth-2)
 if(has('buttons'))for(let i=-1;i<=1;i++)box(ink,offset+i*pad/3,1,front-depth-6,pad/3-1,2,9,1)

 for(const [parent,map] of parts)for(const [color,geos] of map){
  parent.add(new T.Mesh(mergeGeometries(geos),new T.MeshStandardMaterial({color,roughness:.55,metalness:.25})))
  geos.forEach(g=>g.dispose())
 }
 return all
}
// Render only the shared particle layer on idle frames, never the detailed mesh.
function notebookSky(canvas){
 const renderer=new T.WebGLRenderer({canvas,alpha:true,antialias:false,depth:false,powerPreference:'low-power'})
 const sky=new T.Scene(),camera=new T.Camera(),dust=stream()
 sky.add(dust)
 const reduce=matchMedia('(prefers-reduced-motion: reduce)')
 let frame,visible=false,last=-1000
 function paint(now){
  if(!visible||document.hidden||!canvas.clientWidth)return
  const load=canvas.closest('#nb')?.classList.contains('testing')
  if(now-last>=(load?64:31)){
   last=now
   const ratio=Math.min(1.5,Math.max(1.15,devicePixelRatio))
   const w=Math.round(canvas.clientWidth*ratio),h=Math.round(canvas.clientHeight*ratio)
   if(canvas.width!==w||canvas.height!==h)renderer.setSize(w,h,false)
   dust.geometry.setDrawRange(0,load?1050:2100)
   dust.material.uniforms.clock.value=reduce.matches?0:now/1000
   dust.material.uniforms.density.value=ratio
   dust.material.uniforms.light.value=document.documentElement.classList.contains('dark')?0:1
   renderer.render(sky,camera)
  }
  if(!reduce.matches)frame=requestAnimationFrame(paint)
 }
 function resume(){cancelAnimationFrame(frame);last=-1000;if(visible&&!document.hidden)frame=requestAnimationFrame(paint)}
 new IntersectionObserver(([entry])=>{visible=entry.isIntersecting;resume()}).observe(canvas)
 new ResizeObserver(resume).observe(canvas)
 new MutationObserver(resume).observe(document.documentElement,{attributes:true,attributeFilter:['class']})
 document.addEventListener('visibilitychange',resume)
 reduce.addEventListener('change',resume)
 canvas.addEventListener('webglcontextrestored',resume)
}
function viewer(canvas){
 const renderer=new T.WebGLRenderer({canvas,alpha:true,antialias:true}),scene=new T.Scene(),camera=new T.PerspectiveCamera(36,1,1,3000)
 const light=new T.DirectionalLight(0xfffaff,2.35);light.position.set(-2,4,3)
 const rim=new T.DirectionalLight(0xcde3ff,2);rim.position.set(1,1,-1)
 scene.add(light,rim,new T.HemisphereLight(0xffffff,0x96a6cf,2))
 const sky=document.getElementById('nbSky')
 if(sky)try{notebookSky(sky)}catch{window.hardwareParticleSky?.(sky,document.documentElement.classList.contains('dark'))}
 let corners
 let item,drag,yaw=-.48,pitch=.38,angle="front"
 function draw(){
  if(!item||!canvas.clientWidth)return
  const w=canvas.clientWidth,h=canvas.clientHeight
  renderer.setPixelRatio(Math.min(2,window.devicePixelRatio||1));renderer.setSize(w,h,false);camera.aspect=w/h;camera.position.z=Math.max(720,885/camera.aspect)
  const side=angle==='left'||angle==='right'
  // Keep the chassis edge visible at high magnification.
  const bias=side?Math.min(1,(camera.zoom-1)*1.6):0
  item.position.y=angle==='front'?24:angle==='keys'?-15:side?13+bias*88:0
  item.rotation.set(pitch,yaw,0,'XYZ')
  if(sky){
   // Fit the rotated chassis at neutral zoom, reserving room for both overlays.
   item.position.y=0
   const top=Math.min(.29,(canvas.parentElement.querySelector('.scenehead').offsetHeight+6)/h)
   const bottom=Math.min(.24,(canvas.parentElement.querySelector('.scenebottom').offsetHeight+6)/h)
   const tangent=Math.tan(camera.fov*Math.PI/360)
   let distance=0
   const v=new T.Vector3()
   for(const point of corners){
    v.copy(point).applyQuaternion(item.quaternion)
    distance=Math.max(distance,v.z+Math.max(Math.abs(v.x)/(.93*camera.aspect),Math.abs(v.y)/(.96-top-bottom))/tangent)
   }
   camera.position.z=distance
   camera.setViewOffset(w,h,0,(top-bottom)*h/2,w,h)
  }
  camera.updateProjectionMatrix();renderer.render(scene,camera)
 }
 function clear(){
  item?.traverse(o=>{o.geometry?.dispose();o.material?.map?.dispose();o.material?.dispose()})
  if(item)scene.remove(item)
  item=null;renderer.clear()
 }
 canvas.onpointerdown=e=>{canvas.setPointerCapture(e.pointerId);drag=e}
 canvas.onlostpointercapture=()=>drag=null
 canvas.onpointermove=e=>{if(drag){angle="orbit";yaw+=(e.clientX-drag.clientX)*.013;pitch=Math.max(-1.5,Math.min(1.5,pitch+(e.clientY-drag.clientY)*.012));drag=e;draw()}}
 new ResizeObserver(draw).observe(canvas)
 const select=p=>{select.warning.clear();angle='front';yaw=-.48;pitch=.38;camera.zoom=1;clear();if(p){const model=build(p)
  item=new T.Group()
  model.position.copy(new T.Box3().setFromObject(model,true).getCenter(new T.Vector3())).negate()
  item.add(model);scene.add(item)
  // Separate height bands avoid fitting the empty volume above the keyboard.
  if(sky){
   model.updateMatrixWorld(true)
   const bands=new Map(),point=new T.Vector3()
   model.traverse(o=>{
    const pos=o.geometry?.attributes.position
    if(!pos)return
    for(let i=0;i<pos.count;i++){
     point.fromBufferAttribute(pos,i).applyMatrix4(o.matrixWorld)
     const band=Math.floor(point.y/16)
     if(!bands.has(band))bands.set(band,new T.Box3())
     bands.get(band).expandByPoint(point)
    }
   })
   corners=[]
   for(const {min,max} of bands.values())for(const x of [min.x,max.x])for(const y of [min.y,max.y])for(const z of [min.z,max.z])
    corners.push(new T.Vector3(x,y,z))
  }
  draw()}}
 select.view=key=>{
  const view={front:[-.48,.38,1],lid:[Math.PI,.19,1.14],left:[Math.PI/2,.08,1.17],right:[-Math.PI/2,.08,1.17],keys:[0,1.48,1.18]}[key]
  if(view){angle=key;[yaw,pitch,camera.zoom]=view;draw()}
 }
 select.zoom=factor=>{camera.zoom=Math.max(.65,Math.min(2.4,camera.zoom*factor));draw()}
 canvas.onwheel=e=>{if(item){e.preventDefault();select.zoom(e.deltaY<0?1.12:1/1.12)}}
 canvas.ondblclick=()=>select.view('front')
 select.warning=noiseWarning(canvas,renderer,scene,camera,()=>item,draw)
 return select
}
window.Laptop3D={models,identify,viewer,build}
