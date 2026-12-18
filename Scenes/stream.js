import * as T from 'three'
export function stream(){
  let seed=762
  const rand=()=>((seed=Math.imul(seed,1664525)+1013904223>>>0)/4294967296)
  // One transparent draw behind the device. A fixed seed keeps the same
  // ribbons across theme changes, device switches and quality reductions.
  const data=new Float32Array(2100*3)
  for(let i=0;i<data.length;i++)data[i]=rand()
  const geo=new T.BufferGeometry()
  geo.setAttribute('position',new T.BufferAttribute(data,3))
  const mat=new T.ShaderMaterial({transparent:true,depthWrite:false,
    uniforms:{clock:{value:0},density:{value:1},light:{value:0}},
    vertexShader:`
    uniform float clock,density,light;
    varying vec3 tint;
    varying float alpha;
    void main(){
      float seed=position.z, t=clock*.18;
      float depth=fract(seed*83.), bend=position.y-.5;
      float x=fract(position.x+t*(.034+.044*depth))*2.08-1.04;
      float drift=sin(x*2.93-t+seed*.5);
      float y=.43*drift+.11*sin(x*5.7+t*.74)-.05;
      if(seed>.6)y=.45*cos(x*3.4+t*.57)-.08;
      y+=bend*(.18+.95*bend*bend+.19*depth)+.055*cos(t+seed*9.);
      if(seed>.83)y=1.65*bend+.085*drift;
      gl_Position=vec4(x,y,.99999,1.);
      float glow=depth*depth*depth;
      float pulse=.5+.5*sin(t*2.1+seed*187.);
      float clear=1.-smoothstep(.62,.86,abs(y));
      alpha=clear*(.27+.43*glow+.13*pulse);
      vec3 moon=mix(vec3(.40,.69,1.),vec3(.95,.98,1.),pulse);
      vec3 ink=mix(vec3(.04,.052,.075),vec3(.31,.325,.35),pulse);
      vec3 bronze=mix(vec3(.52,.265,.045),vec3(.8,.45,.12),pulse);
      tint=mix(moon,mix(ink,bronze,step(.86,fract(seed*337.))),light);
      gl_PointSize=clamp((2.3+glow*4.3+pulse*.5)*density,1.8,9.);
    }`,
    fragmentShader:`
    varying vec3 tint; varying float alpha;
    void main(){
      float r=length(gl_PointCoord-.5);
      float core=1.-smoothstep(.06,.25,r);
      float halo=1.-smoothstep(.09,.5,r);
      gl_FragColor=vec4(tint,alpha*(.78*core+.22*halo));
    }`})
  const m=new T.Points(geo,mat)
  m.frustumCulled=false
  return m
}
