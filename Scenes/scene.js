import {models,resolve} from './catalog.js'
window.bbModels={models,resolve}
import * as T from 'three'
import {assembly} from './parts.js'
import {SVGLoader} from 'three/addons/loaders/SVGLoader.js'
import wordmark from '../Tester/ui/wordmark.svg'

// Reuse the header vector, including the two cutouts and the twelve fan blades.
const paths=new SVGLoader().parse(wordmark).paths
const mark=new T.ShapeGeometry(paths.flatMap(path=>SVGLoader.createShapes(path)),5)
mark.translate(-50,-37,0).rotateX(Math.PI)
mark.setIndex(Array.from(mark.index.array).reverse())
mark.computeVertexNormals()
const blue=0x1f73c2
const accent=new T.Color(blue)

// The virtual light strips are sampled analytically. No HDR texture, postprocess
// buffer or network request is needed, even for the metallic edges.
const metal=new T.ShaderMaterial({
  vertexColors:true,uniforms:{accent:{value:accent},brandBlue:{value:new T.Color(blue)}},
  vertexShader:`
  varying vec3 base,N,V;
  varying float vane,logo;
  uniform vec3 brandBlue;
  void main(){
    vec4 p=modelViewMatrix*vec4(position,1.);
    N=normalMatrix*normal; V=-p.xyz; base=color;
    vane=1.-step(.002,distance(color,vec3(.03434,.05613,.08866)));
    logo=1.-step(.001,distance(color,brandBlue));
    gl_Position=projectionMatrix*p;
  }`,
  fragmentShader:`
  varying vec3 base,N,V;
  varying float vane,logo;
  uniform vec3 accent;
  float lamp(vec3 r,vec3 axis,float w){
    float t=abs(dot(r,normalize(axis))-.33)*w;
    return 1./(1.+t+t*t*.85);
  }
  void main(){
    vec3 n=normalize(N),v=normalize(V),r=reflect(-v,n);
    float rim=1.-max(0.,dot(n,v)),edge=rim*rim*rim;
    float key=.28+.73*max(0.,dot(n,normalize(vec3(-.4,.88,.68))));
    vec3 panel=vec3(.78,.89,1.)*lamp(r,vec3(-.35,1.,.04),10.)+
      vec3(.41,.51,.64)*lamp(r,vec3(-1.,-.12,.04),13.)+
      vec3(1.,.59,.23)*lamp(r,vec3(.88,.02,.1),15.);
    vec3 col=base*key+panel*(base*.58+sqrt(base)*.41)+edge*vec3(.15,.19,.24);
    float strip=max(0.,dot(r,normalize(vec3(.21,-.37,.91))));
    strip*=strip;strip*=strip;float narrow=strip;strip*=strip;strip*=strip;strip*=narrow;
    col=mix(col,col*(.27+.79*key)+vec3(.39,.44,.51)*strip,vane);

    col=mix(col,accent,logo);
    gl_FragColor=vec4(max(col,vec3(0.)),1.);
    #include <colorspace_fragment>
  }`
})
function stream(){
  let seed=762
  const rand=()=>((seed=Math.imul(seed,1664525)+1013904223>>>0)/4294967296)
  const data=new Float32Array(21000*3)
  for(let i=0;i<data.length;i++)data[i]=rand()
  const geo=new T.BufferGeometry()
  geo.setAttribute('position',new T.BufferAttribute(data,3))
  const mat=new T.ShaderMaterial({transparent:true,blending:T.AdditiveBlending,depthWrite:false,
    uniforms:{clock:{value:0},power:{value:0},density:{value:1}},
    vertexShader:`
    uniform float clock,power,density;
    varying vec3 tint;
    varying float alpha;
    void main(){
      float seed=position.z, arm=step(.51,seed), x=position.x*16.-8.;
      float t=clock*(.39+power*.22), a=x*.87-t*(1.+arm*.24)+arm*3.1416;
      float c=position.y-.5;
      float s=sin(a*.79+seed*3.)+cos(x*.61+arm*2.+t*.42);
      float y=1.48*sin(a*.74+.96)+.85*c+sin(x*1.4-t*.66+c*4.)*.52;
      float z=1.14*cos(a*.74+.96)+s*c*1.45-1.6;
      y+=.29*sin(3.2*x+c*5.+t)+.19*cos(x*2.7+c*12.-t*.72);
      float dispersion=pow(fract(seed*12.23),4.)*2.;
      y+=dispersion*(fract(seed*87.)-.5); z+=dispersion*(fract(seed*49.)-.53);
      if(seed>.935){y=position.y*7.-3.5;z=fract(seed*123.)*5.-3.;}
      vec4 mv=modelViewMatrix*vec4(x+.25*sin(t*1.2+c*2.),y,z,1.);
      gl_Position=projectionMatrix*mv;
      // The spark field belongs behind the device, including in an edge view.
      gl_Position.z=gl_Position.w*.99999;
      float spark=pow(fract(seed*301.),7.);
      float flash=pow(.5+.5*cos(x*2.5-seed*7.-t*3.),4.);
      alpha=(.22+.67*spark+.32*flash)*(1.+.63*power)*(1.-smoothstep(5.,8.,abs(x)));
      tint=mix(mix(vec3(.09,.39,1.),vec3(.91,.95,1.),position.y),mix(vec3(1.,.27,.05),vec3(1.,.87,.45),position.y),arm);
      tint=mix(tint,vec3(.93,.99,1.),spark*.5+flash*.17);
      gl_PointSize=clamp((1.28+spark*2.95+flash*.79)*density*12./-mv.z,1.,5.5);
    }`,
    fragmentShader:`
    varying vec3 tint; varying float alpha;
    void main(){
      float a=1.-smoothstep(.06,.5,length(gl_PointCoord-.5));
      gl_FragColor=vec4(tint,alpha*a);
    }`})
  const m=new T.Points(geo,mat)
  m.frustumCulled=false
  return m
}
function links(){
  const nodes=new T.Group(),edges=[],p=new T.Vector3(),q=new T.Vector3()
  const cubes=new T.InstancedMesh(new T.BoxGeometry(1,1,1),new T.MeshBasicMaterial({transparent:true,opacity:.8}),30)
  const matrix=new T.Matrix4()
  for(let i=0;i<30;i++){
    const u=i*.532, x=Math.cos(u)*4.41, y=2.315*Math.sin(u)+.33*Math.sin(u*5.5),z=Math.cos(u*2.)*1.63-1.1
    p.set(x,y,z)
    if(i>0&&i%5!==0)edges.push(q.clone(),p.clone())
    q.copy(p)
    const s=i%4===0?.139:.055
    if(i%4===0){
      const a=.219
      const corners=[[-a,-a],[a,-a],[a,a],[-a,a],[-a,-a]].map(([dx,dy])=>new T.Vector3(x+dx,y+dy,z))
      for(let j=0;j<4;j++)edges.push(corners[j],corners[j+1])
    }
    cubes.setMatrixAt(i,matrix.makeScale(s,s,s).setPosition(p))
    cubes.setColorAt(i,new T.Color(i%3===1?0xffac51:blue))
  }
  nodes.add(cubes)
  nodes.add(new T.LineSegments(new T.BufferGeometry().setFromPoints(edges),new T.LineBasicMaterial({color:0xa2b4cb,transparent:true,opacity:.19})))
  return nodes
}
// For WebView installations without WebGL2, retain the same 3D geometry,
// camera, depth sorting, drag controls and rotor transforms in a point view.
function software(canvas){
  const ctx=canvas.getContext('2d',{alpha:true}),cache=new WeakMap()
  return function draw(rig,camera){
    rig.updateMatrixWorld(true)
    const eye=new T.Matrix4().multiplyMatrices(camera.projectionMatrix,camera.matrixWorldInverse)
    const x=canvas.width/2,y=canvas.height/2,pt=new T.Vector3()
    ctx.clearRect(0,0,x*2,y*2)
    const dots=[]
    for(const obj of rig.children){
      const m=new T.Matrix4().multiplyMatrices(eye,obj.matrixWorld)
      if(!cache.has(obj)){
        const attr=obj.geometry.attributes,pts=[]
        for(let i=0;i<attr.position.count;i+=Math.max(1,Math.floor(attr.position.count/8000))){
          const col=new T.Color().fromBufferAttribute(attr.color,i)
          pts.push([new T.Vector3().fromBufferAttribute(attr.position,i),col.getHex()===blue?null:col.getStyle()])
        }
        cache.set(obj,pts)
      }
      for(const [v,c] of cache.get(obj)){
        pt.copy(v).applyMatrix4(m);dots.push([pt.z,(pt.x+1)*x,(1-pt.y)*y,c])
      }
    }
    dots.sort((a,b)=>b[0]-a[0])
    for(const [,u,v,c] of dots){ctx.fillStyle=c??accent.getStyle();ctx.fillRect(u,v,1.8,1.8)}
  }
}
function engraving({text,x,y,z,w,h,color,face,angle}){
  const c=document.createElement('canvas')
  c.width=Math.min(1024,Math.ceil(w/h*96));c.height=96
  const g=c.getContext('2d')
  g.font='900 88px Arial, sans-serif';g.textAlign='center';g.textBaseline='middle'
  g.fillStyle=new T.Color(color).getStyle()
  g.fillText(text,c.width/2,50,c.width)
  const map=new T.CanvasTexture(c);map.colorSpace=T.SRGBColorSpace;map.anisotropy=4
  const mesh=new T.Mesh(new T.PlaneGeometry(w,h),new T.MeshBasicMaterial({map,transparent:true,depthWrite:false}))
  mesh.position.set(x,y,z)
  if(face==='top')mesh.rotation.x=-Math.PI/2
  if(face==='back')mesh.rotation.y=Math.PI
  if(face==='rear')mesh.rotation.x=Math.PI
  if(angle)mesh.rotateZ(angle)
  return mesh
}
function create(host){
  let canvas=document.createElement('canvas'),renderer,fallback
  canvas.setAttribute('aria-label','3D-модель. Вращение мышью или стрелками, двойной щелчок возвращает исходный ракурс.')
  canvas.tabIndex=0;host.replaceChildren(canvas)
  const world=new T.Scene(),camera=new T.PerspectiveCamera(26,1,.1,80),rig=new T.Group()
  const dust=stream(),web=links()
  world.add(rig,dust,web)
  try {
    const gl=canvas.getContext('webgl2',{alpha:true,antialias:true,powerPreference:'low-power'})
    if(!gl)throw Error('WebGL2')
    renderer=new T.WebGLRenderer({canvas,context:gl,alpha:true,antialias:true})
    renderer.setClearColor(0,0);canvas.dataset.renderer='webgl2'
  }catch{
    if(canvas.getContext('2d')===null){canvas=canvas.cloneNode();host.replaceChildren(canvas)}
    fallback=software(canvas);canvas.dataset.renderer='software3d'
  }
  let constrained=false,slow=false,lateFrames=0,kind,rotors=[],time=0,last=0,spin=0,energy=0,load=0,paused=false,drag=null,
    turn=0,tilt=0,zoom=1,dirty=true,started=false,timer,frame,contextLost=false
  let fixed=false
  const views={front:[0,0],rear:[Math.PI,0],top:[Math.PI/2,0],bottom:[-Math.PI/2,0],ports:[0,Math.PI/2],end:[0,-Math.PI/2]}
  function view(name){
    fixed=Object.hasOwn(views,name)
    ;[tilt,turn]=views[name]||[0,0]
    zoom=1
    canvas.dataset.view=fixed?name:'orbit'
    canvas.dispatchEvent(new CustomEvent('bbview',{detail:canvas.dataset.view,bubbles:true}))
    invalidate()
  }
  const reset=()=>view('orbit')
  const fit=()=>{
    canvas.dataset.quality=constrained?"reduced":"full"
    const w=host.clientWidth,h=host.clientHeight
    if(!w||!h)return
    const still=paused&&!drag&&!load
    const ratio=still?Math.min(1.5,Math.max(1.32,devicePixelRatio),Math.sqrt((constrained?410000:790000)/(w*h))):
      constrained?Math.min(1,Math.sqrt((slow?145000:225000)/(w*h))):
      Math.min(1.5,Math.max(1.15,devicePixelRatio),Math.sqrt(650000/(w*h)))
    dust.geometry.setDrawRange(0,slow?900:constrained?2500:10500)
    if(renderer)renderer.setSize(Math.floor(w*ratio),Math.floor(h*ratio),false)
    else {canvas.width=w;canvas.height=h}
    dust.material.uniforms.density.value=ratio
    camera.aspect=w/h
    camera.updateProjectionMatrix();invalidate()
  }
  const clamp=T.MathUtils.clamp
  let profile
  function select(key,item=null){
    if(key===kind&&profile===item){reset();return}
    const built=assembly(key,mark,item)
    kind=key;profile=item
    rig.traverse(o=>{
      if(!o.isMesh)return
      o.geometry.dispose()
      if(o.material!==metal){o.material.map?.dispose();o.material.dispose()}
    })
    rig.clear()
    rotors=built.parts.map(({geometry,origin,speed})=>{
      const mesh=new T.Mesh(geometry,metal)
      mesh.position.fromArray(origin);rig.add(mesh)
      return {mesh,speed}
    }).filter(o=>o.speed)
    if(renderer)for(const d of built.labels){
      const label=engraving(d),rotor=rotors[d.rotor]?.mesh
      if(rotor){label.position.sub(rotor.position);rotor.add(label)}
      else rig.add(label)
    }
    canvas.dataset.profile=profile?.id||'generic'
    canvas.dataset.kind=kind;canvas.dataset.rotors=rotors.length
    reset();fit()
  }
  function draw(dt){
    if(!kind)return
    time+=dt;energy+=(load-energy)*Math.min(1,dt*2.7)
    spin+=dt*(.54+energy*6.6)
    for(const {mesh,speed} of rotors)mesh.rotation.z=spin*speed
    const wide=['gpu','ssd','ram'].includes(kind),ang=wide?.175:.34
    const base=wide?[.328,-.421,ang]:[.535,-.28,ang]
    const height=profile&&kind==='hdd'?Math.max(7.5,6.6/camera.aspect):profile&&kind==='mb'?Math.max(7,6.7/camera.aspect):wide?Math.max(5.25,8.52/camera.aspect):Math.max(6.11,5.8/camera.aspect)
    camera.position.z=height/Math.tan(camera.fov*Math.PI/360)/2/zoom
    camera.updateMatrixWorld()
    if(fixed)rig.rotation.set(tilt,turn,0,'YXZ')
    else rig.rotation.set(base[0]+tilt+.049*Math.sin(time*.49),base[1]+turn+(.115+.24*energy)*Math.sin(time*.382),base[2]+.025*Math.sin(time*.32),'YXZ')
    if(fixed)rig.position.set(0,0,0)
    else rig.position.set(.085,-.146+.046*Math.sin(time*.83),0)
    web.rotation.set(.052*Math.cos(time*.215),.143*Math.sin(time*.255)+turn*.08,time*.028)
    dust.rotation.set(tilt*.073,.084*Math.sin(time*.23)+turn*.072,-.164)
    dust.material.uniforms.clock.value=time;dust.material.uniforms.power.value=energy
    if(renderer)renderer.render(world,camera)
    else fallback(rig,camera)
  }
  function schedule(){
    if(document.hidden||contextLost||started||(paused&&!dirty))return
    started=true
    // Bound the visual workload independently of the test clock.
    // Keep stress measurements independent from idle/interactive animation.
    // Do not limit a low-memory computer to eight frames during manipulation.
    const fps=load>0?(constrained||fallback?8:16):drag?(fallback?24:60):fallback?14:constrained?24:30
    timer=setTimeout(()=>{frame=requestAnimationFrame(now=>{
      started=false
      if(document.hidden||contextLost)return
      if(!paused&&!load&&!slow&&last>0){
        lateFrames=now-last>(constrained?98:73)?lateFrames+1:Math.max(0,lateFrames-1)
        if(lateFrames>=5){
          slow=constrained;constrained=true;lateFrames=0
          fit()
        }
      }
      const dt=paused||!last?0:Math.min(.13,(now-last)/1000)
      last=now;dirty=false
      draw(dt);schedule()
    })},Math.max(0,1000/fps-(performance.now()-last)-6))
  }
  function invalidate(){dirty=true;schedule()}
  function suspend(){clearTimeout(timer);cancelAnimationFrame(frame);last=0;started=false}
  canvas.onpointerdown=e=>{
    drag=[e.clientX,e.clientY,turn,tilt];canvas.setPointerCapture(e.pointerId)
    if(!load){suspend();if(paused)fit();else invalidate()}
  }
  canvas.onpointermove=e=>{if(drag){turn=drag[2]+(e.clientX-drag[0])*.012;tilt=drag[3]+(e.clientY-drag[1])*.011;invalidate()}}
  canvas.onlostpointercapture=()=>{drag=null;if(paused&&!load)fit()}
  canvas.ondblclick=reset
  canvas.onkeydown=e=>{
    if(e.key==='Home')reset()
    else if(e.key.startsWith('Arrow')){turn+=(e.key==='ArrowRight')*.15-(e.key==='ArrowLeft')*.15;tilt+=(e.key==='ArrowDown')*.15-(e.key==='ArrowUp')*.15;invalidate()}
    else return
    e.preventDefault()
  }
  canvas.addEventListener('webglcontextlost',e=>{e.preventDefault();suspend();contextLost=true})
  canvas.addEventListener('webglcontextrestored',()=>{contextLost=false;invalidate()})
  document.addEventListener('visibilitychange',()=>document.hidden?suspend():invalidate())
  new ResizeObserver(fit).observe(host)
  function setTheme(dark){
    accent.setHex(dark?0xffffff:blue)
    const cubes=web.children[0]
    for(let i=0;i<cubes.count;i++)if(i%3!==1)cubes.setColorAt(i,accent)
    cubes.instanceColor.needsUpdate=true
    invalidate()
  }
  setTheme(document.documentElement.classList.contains('dark'))
  return {select,reset,view,setTheme,lowMemory:()=>{
    constrained=true;fit();invalidate()
  },zoom:()=>{zoom=zoom>1?1:1.34;invalidate()},update(stop,active,value){
    const changed=paused!==stop
    if(changed)last=0
    paused=stop;load=active?clamp(.24+(Number.isFinite(value)?value:57)*.0076,0,1):0
    if(changed)fit()
    else if(!paused)invalidate()
  }}
}
window.createHardwareScene=create
