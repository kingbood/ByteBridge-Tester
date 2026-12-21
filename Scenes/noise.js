import * as T from 'three'

// Capture the actual transformed meshes, including fan rotation, once. Sampling
// triangle area avoids turning dense bevels into solid lines of particles.
function surface(root,camera,count,random){
 root.updateWorldMatrix(true,true)
 camera.updateMatrixWorld()
 const faces=[],a=new T.Vector3(),b=new T.Vector3(),c=new T.Vector3(),normal=new T.Vector3()
 let total=0
 root.traverseVisible(o=>{
  if(!o.isMesh)return
  const p=o.geometry.attributes.position,index=o.geometry.index
  const read=(i,v)=>v.fromBufferAttribute(p,index?index.getX(i):i).applyMatrix4(o.matrixWorld)
  for(let i=0;i<(index?.count??p.count)-2;i+=3){
   read(i,a);read(i+1,b).sub(a);read(i+2,c).sub(a)
   const area=normal.crossVectors(b,c).length()
   if(!area||normal.z<0)continue
   total+=area
   faces.push([total,a.x,a.y,a.z,b.x,b.y,b.z,c.x,c.y,c.z])
  }
 })
 if(!faces.length)throw Error('No visible surfaces')
 const out=new Float32Array(count*3)
 for(let i=0,j=0;i<count;i++){
  const at=total*(i+random())/count
  while(j<faces.length-1&&faces[j][0]<at)j++
  const f=faces[j],u=Math.sqrt(random()),v=u*random()
  a.set(f[1]+(u-v)*f[4]+v*f[7],f[2]+(u-v)*f[5]+v*f[8],f[3]+(u-v)*f[6]+v*f[9])
  a.applyMatrix4(camera.matrixWorldInverse)
  // Camera-relative depth drives the expansion and parallax of each point.
  const depth=-a.z/camera.position.z
  a.applyMatrix4(camera.projectionMatrix)
  out.set([a.x,a.y,depth],3*i)
 }
 return out
}

function letters(){
 const canvas=document.createElement('canvas')
 canvas.width=480;canvas.height=224
 const ctx=canvas.getContext('2d',{willReadFrequently:true})
 ctx.textAlign='center';ctx.textBaseline='middle'
 for(const [text,y,width] of [['ЩАС БУДЕТ',46,410],['ШУМНО!',153,452]]){
  ctx.font='700 100px Oswald, sans-serif'
  ctx.font='700 '+Math.min(132,100*width/ctx.measureText(text).width)+'px Oswald, sans-serif'
  ctx.fillText(text,240,y)
 }
 const pixels=ctx.getImageData(0,0,480,224).data,points=[]
 for(let y=0;y<224;y+=2)for(let x=0;x<480;x+=2)
  if(pixels[(y*480+x)*4+3]>80)points.push((x-240)/240,(112-y)/240)
 return points
}

// The same front cuts through the visible metal and releases surface samples.
// Evaluate in viewport coordinates so rotors, labels and housing share the cut.
const fracture=`
 float grain(vec2 cell){
  vec3 p=fract(vec3(cell.xyx)*vec3(.1031,.1030,.0973));
  p+=dot(p,p.yzx+33.33);
  return fract((p.x+p.y)*p.z);
 }
 float detachAt(vec2 xy){
  vec2 p=floor(xy*vec2(180.,106.));
  float fleck=grain(p)-.5;
  float chip=grain(floor(p*.33))-.5;
  float wave=.12*sin(xy.y*9.+xy.x*4.)+.06*sin(xy.y*19.-xy.x*12.);
  return clamp(1.86-1.83*xy.x+.24*xy.y+wave+.44*fleck+.28*chip,.06,3.98);
 }
`

// Scope the effect to this rig. The original materials and label textures
// may also be used by other previews, and must survive cancellation.
function erode(root,uniforms){
 const saved=new Map(),copies=new Map()
 function restore(){
  for(const [mesh,material] of saved)mesh.material=material
  for(const copy of copies.values())copy.dispose()
 }
 function cut(material){
  if(copies.has(material))return copies.get(material)
  const copy=material.clone()
  copies.set(material,copy)
  copy.onBeforeCompile=shader=>{
   shader.uniforms.bbTime=uniforms.clock
   shader.uniforms.bbDay=uniforms.light
   shader.uniforms.bbSize=uniforms.size
   const body=shader.fragmentShader
   shader.fragmentShader=`
    uniform float bbTime,bbDay;
    uniform vec2 bbSize;
    ${fracture}
    ${body.slice(0,body.lastIndexOf('}'))}
    float ahead=detachAt(gl_FragCoord.xy/bbSize*2.-1.)-bbTime;
    if(ahead<0.)discard;
    vec3 spark=mix(vec3(.44,.8,1.),vec3(.95,.55,.16),bbDay);
    gl_FragColor.rgb=mix(gl_FragColor.rgb,spark,1.-smoothstep(0.,.14,ahead));
   }`
  }
  return copy
 }
 try{
  root.traverseVisible(mesh=>{
   if(!mesh.isMesh)return
   saved.set(mesh,mesh.material)
   mesh.material=Array.isArray(mesh.material)?mesh.material.map(cut):cut(mesh.material)
  })
 }catch(e){restore();throw e}
 return restore
}

function cloud(root,camera){
 let seed=762
 const random=()=>((seed=Math.imul(seed,1664525)+1013904223>>>0)/4294967296)
 const points=letters(),count=points.length/2
 if(!count)throw Error('No glyphs')
 const geo=new T.BufferGeometry(),target=new Float32Array(count*3)
 geo.setAttribute('position',new T.BufferAttribute(surface(root,camera,count,random),3))
 for(let i=0;i<count;i++){
  const j=i+Math.floor(random()*(count-i))
  target.set([points[2*j]+(random()-.5)*.003,points[2*j+1]+(random()-.5)*.003,random()],3*i)
  points[2*j]=points[2*i];points[2*j+1]=points[2*i+1]
 }
 geo.setAttribute('target',new T.BufferAttribute(target,3))
 const mat=new T.ShaderMaterial({transparent:true,depthWrite:false,depthTest:false,
  uniforms:{size:{value:new T.Vector2()},clock:{value:0},light:{value:0},density:{value:1},box:{value:new T.Vector4()}},
  vertexShader:`
   attribute vec3 target;
   uniform float clock,light,density;
   uniform vec2 size;
   uniform vec4 box;
   varying vec3 tint; varying float alpha;
   ${fracture}
   void main(){
    float s=target.z, a=6.283185*fract(171.2*s);
    float when=detachAt(position.xy);
    float age=clock-when;
    if(age<0.){
     gl_Position=vec4(2.,2.,2.,1.);gl_PointSize=1.;return;
    }
    float t=clamp(age/(4.8-.74*when+1.1*s),0.,1.);
    float settle=smoothstep(.22,1.,t);
    float burst=sin(3.141593*t);
    float depth=mix(position.z,1.,settle);
    vec2 destination=box.xy+target.xy*box.zw;
    vec2 p=mix(position.xy,destination,settle);
    // Initial momentum carries chips away from the fracture. They roll
    // through the dust stream in depth before settling into the type.
    float swirl=a+3.4*t;
    vec2 wind=vec2(.16-.31*position.x,.065+.19*sin(position.x*5.+t*4.));
    p+=burst*(wind+vec2(.56*cos(swirl),sin(swirl))*(.11+.37*s));
    p*=depth/max(.35,depth-burst*.19*sin(27.*s));
    // Round the flight path back into the viewport, away from the countdown.
    p.x-=burst*.22*smoothstep(.72,1.22,p.x);
    p.y+=burst*.19*(1.-smoothstep(-.77,-.32,p.y))*smoothstep(-.08,.32,p.x);
    p+=.002*settle*vec2(cos(clock+65.*s),sin(clock+42.*s));
    gl_Position=vec4(p,0.,1.);
    float pulse=.5+.5*sin(clock*1.6+s*187.);
    vec3 moon=mix(vec3(.40,.69,1.),vec3(.95,.98,1.),pulse);
    vec3 ink=mix(vec3(.04,.052,.075),vec3(.31,.325,.35),pulse);
    vec3 bronze=mix(vec3(.52,.265,.045),vec3(.8,.45,.12),pulse);
    tint=mix(moon,mix(ink,bronze,step(.86,fract(s*337.))),light);
    alpha=mix(.52+.28*pulse,.95,settle)+.27*(1.-smoothstep(0.,.22,age));
    float glyphScale=max(1.,box.z*size.x/(420.*density));
    gl_PointSize=clamp((3.0+1.2*pulse+burst*1.6+4.*s*(1.-smoothstep(0.,.8,age)))*density*mix(1.,glyphScale,settle),2.,9.);
   }`,
  fragmentShader:`
   varying vec3 tint; varying float alpha;
   void main(){
    float r=length(gl_PointCoord-.5);
    float core=1.-smoothstep(.06,.25,r),halo=1.-smoothstep(.09,.5,r);
    gl_FragColor=vec4(tint,alpha*(.78*core+.22*halo));
   }`})
 const obj=new T.Points(geo,mat)
 obj.frustumCulled=false;obj.renderOrder=10
 return obj
}

// The diagnostic clock owns this cue. It never schedules a draw in the
// stress renderer or delays the handoff to the first real preview frame.
export function noiseWarning(canvas,renderer,world,camera,model,redraw){
 const host=canvas.closest('.scene')
 let overlay,particles,root,restore,start,frame,remaining,previous=0,timer
 function clear(){
  clearTimeout(timer)
  if(!overlay)return
  cancelAnimationFrame(frame)
  overlay.remove();overlay=null
  if(particles){
   world.remove(particles)
   particles.geometry.dispose();particles.material.dispose()
   particles=null
  }
  restore?.();restore=null
  if(root)root.visible=true
  root=null;redraw()
 }
 function paint(now){
  if(!overlay||!particles)return
  frame=requestAnimationFrame(paint)
  if(now-previous<40||document.hidden)return
  previous=now
  const u=particles.material.uniforms
  u.clock.value=(now-start)/1000
  u.light.value=document.documentElement.classList.contains('dark')?0:1
  // The model canvas extends beyond its column. Place the 480 × 224
  // letter field inside the unobstructed space above the countdown,
  // preserving its aspect ratio even after a resize or DPI change.
  const {left,top,width:w,height:h}=canvas.getBoundingClientRect()
  if(!w||!h)return
  const area=overlay.getBoundingClientRect()
  const available=Math.max(0,overlay.lastElementChild.getBoundingClientRect().top-area.top)
  const width=Math.min(area.width*.96,available*2)
  u.box.value.set((2*(area.left-left)+area.width)/w-1,1-(2*(area.top-top)+available)/h,width/w,width/h)
  u.density.value=canvas.width/w
  u.size.value.set(canvas.width,canvas.height)
  root.visible=u.clock.value<4
  renderer.render(world,camera)
 }
 function update(seconds,still=false){
  if(!host||!Number.isFinite(seconds)||seconds>10||seconds<0){clear();return}
  if(!overlay){
   overlay=document.createElement('div')
   overlay.className='bb-noise'
   overlay.setAttribute('role','status')
   overlay.innerHTML='<strong>Щас будет шумно!</strong><span aria-live="off"></span>'
   host.append(overlay)
   start=performance.now()-(10-seconds)*1000
   root=model()
   if(root&&renderer&&!still){
    try{
     particles=cloud(root,camera)
     restore=erode(root,particles.material.uniforms)
     world.add(particles);overlay.classList.add('particles')
    }catch{
     particles?.geometry.dispose();particles?.material.dispose();particles=null
    }
   }
   if(root)root.visible=!!particles
   redraw()
   if(particles)paint(performance.now())
  }
  remaining=Math.ceil(seconds)
  overlay.lastElementChild.textContent=remaining?'До 3D · '+remaining+' с':'Запускаем 3D'
  overlay.style.setProperty('--until',remaining/10)
 }
 function sync(left,still=false){
  clearTimeout(timer)
  if(!Number.isFinite(left)||left>12||left<0){clear();return}
  const deadline=performance.now()+left*1000
  function tick(){
   const rest=Math.max(0,(deadline-performance.now())/1000)
   if(rest<=10)update(rest,still)
   if(rest>0)timer=setTimeout(tick,Math.max(20,(rest-Math.min(10,Math.ceil(rest)-1))*1000))
  }
  tick()
 }
 return {sync,clear,get active(){return !!overlay}}
}
