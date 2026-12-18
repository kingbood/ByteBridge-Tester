// Offline point clouds in model space. No measurement or host access here.
;(()=>{
'use strict'
const pages=[
 ['GPU','Видеокарта','Железо','под нагрузкой',
  'На ByteBridge продавец показывает, как работает деталь, а покупатель видит результаты до сделки.',
  'Проверка занимает 20, 45 или 90 минут. Тестер сверяет видеопамять до и после нагрузки, вычисления OpenCL и пары кадров DirectX 11.'],
 ['CPU','Процессор','Стабильность','вычислений',
  'Тестер постепенно увеличивает нагрузку на ядра и сверяет результаты вычислений. В отчёт попадают частоты и пиковая температура.',
  'Если основной датчик недоступен, стресс-тест не запустится. При перегреве нагрузка прекратится.'],
 ['RAM','Оперативная память','Проверка','памяти',
  'Тестер записывает в свободную часть оперативной памяти известные данные и читает их обратно. Каждое несовпадение учитывается в отчёте.',
  'В отчёте виден объём выборки. Для проверки памяти вне работающей системы откройте диагностику Windows в локальном режиме.'],
 ['MB','Материнская плата','Что внутри','системы',
  'Тестер определяет модель платы, версию BIOS и доступные системе контроллеры. Так покупателю проще сверить конфигурацию.',
  'Тестер следит за состоянием устройств Windows без дополнительной нагрузки. Разъёмы нужно проверять отдельно.'],
 ['SSD','Твердотельный накопитель','Ресурс','и скорость',
  'Для SSD тестер запрашивает показатели SMART, включая доступные сведения об износе, и измеряет скорость чтения.',
  'Basic и Standard читают выборку. Pro отводит до 24 часов на полное чтение. Важные данные заранее сохраните на другом диске.'],
 ['HDD','Жёсткий диск','От теста','к сделке',
  'Тестер проверяет SMART и читает диск без записи. Basic и Standard проверяют выборку, Pro читает весь диск с лимитом в 24 часа.',
  'После получения товара покупатель может повторить проверку из заказа и сверить доступные признаки детали с паспортом продавца.'],
 ['Ноутбук','Ноутбук','Весь ноутбук','один паспорт',
  'Тестер по очереди проверяет плату, накопители, процессор, память и графику. Результаты всех этапов попадают в один паспорт.',
  'Экран, клавиши и тачпад проверьте вручную. В паспорте покупатель увидит, что вы проверили и где заметили неисправность.']
]
const poses=[ // pitch, yaw, roll, projected width and height in model units
 [.41,-.49,-.33,258,203],[.72,-.28,.48,211,197],[.40,-.48,.35,254,182],
 [.43,.39,-.27,221,238],[.42,-.49,.34,252,174],[.53,-.42,-.40,209,221],
 [.46,-.44,-.06,260,211]
]
const {sin,cos,random:rand,PI,abs,sqrt,hypot,min,max}=Math, TAU=2*PI
const white=[.90,.96,1],pale=[.58,.8,1],blue=[.21,.49,1],navy=[.09,.22,.52],
 gold=[1,.59,.19],sun=[1,.84,.52],copper=[.8,.33,.06]
function model(which,density){
 const data=[]
 // Fourth coordinate is the rotation centre of a moving fan, zero for fixed parts.
 function dot(x,y,z,c,l=1,rotor=0){
  const u=rand(),v=rand()
  const blur=u<.032?8:u<.21?1.9:.66
  l*=.29+.9*v*v
  data.push(x+(rand()-.5)*blur,y+(rand()-.5)*blur,z+(rand()-.5)*blur,rotor,
    c[0]*l,c[1]*l,c[2]*l,rand())
 }
 function line(x,y,z,X,Y,Z,c,n=1.1,l=1){
  const count=hypot(X-x,Y-y,Z-z)*n*density
  for(let i=0;i<count;i++){
   const t=(i+rand())/count
   dot(x+t*(X-x),y+t*(Y-y),z+t*(Z-z),c,l)
  }
 }
 function flat(x,y,z,w,h,c,n,l=1){
  for(let i=0;i<w*h*n*density;i++)dot(x+(rand()-.5)*w,y+(rand()-.5)*h,z,c,l)
 }
 function edge(x,y,z,w,h,c,n=1,l=1){
  for(let i of [-1,1]){
   line(x-w/2,y+i*h/2,z,x+w/2,y+i*h/2,z,c,n,l)
   line(x+i*w/2,y-h/2,z,x+i*w/2,y+h/2,z,c,n,l)
  }
 }
 function box(x,y,z,w,h,d,c,n=.5,sides=c){
  edge(x,y,z,w,h,c,n*1.6)
  flat(x,y,z,w,h,c,n*.36,.76)
  edge(x,y,z-d,w,h,sides,n,.55)
  for(let i of [-1,1]){
   for(let j of [-1,1])line(x+i*w/2,y+j*h/2,z,x+i*w/2,y+j*h/2,z-d,c,n*1.4)
   for(let k=0;k<(h+w)*d*n*.45*density;k++){
    const zz=z-rand()*d
    if(rand()<w/(w+h))dot(x+(rand()-.5)*w,y+i*h/2,zz,i>0?c:sides,i>0?1:.5)
    else dot(x+i*w/2,y+(rand()-.5)*h,zz,sides,.67)
   }
  }
 }
 function circle(x,y,z,r,c,n=1,w=.65,l=1){
  for(let i=0;i<TAU*r*n*density;i++){
   const a=TAU*rand(),rr=r+(rand()-.5)*w
   dot(x+cos(a)*rr,y+sin(a)*rr,z,c,l)
  }
 }
 function pins(x,y,z,count,w,h,gap){
  for(let i=0;i<count;i++){
   if(i===gap||i===gap+1)continue
   const a=x+i*w
   line(a,y,z,a,y-h,z,i%3?gold:sun,2.4,1.26)
   line(a+.5,y,z,a+.5,y-h,z,gold,1.4)
  }
 }
 function bolt(x,y,z,r=2){circle(x,y,z,r,white,1.9);line(x-r,y,z,x+r,y,z,gold,1.5)}
 function fan(x){
  for(const [r,z,c,w] of [[50,16,blue,2],[47,18,pale,.8],[45,17,gold,1.3],[43,15,copper,1.4],[12,20,sun,1],[10,21,blue,2],[8,22,pale,1]])
   circle(x,0,z,r,c,1.55,w,1.14)
  // Eleven curved, pitched blades with leading edges and open gaps.
  for(let k=0;k<11;k++)for(let i=0;i<605*density;i++){
   const f=sqrt(rand()),u=rand(),a=k*TAU/11+.6*f+.385*u-.1*sin(PI*f)
   const r=11+f*(31-2*u),dx=cos(a)*r,dy=sin(a)*r
   dot(x+dx,dy,13+5*u+1.6*sin(f*PI),u>.91?white:u>.56?pale:f>.88?blue:navy,.6+.49*u,x)
  }
  for(let i=0;i<210*density;i++){
   const a=TAU*rand(),r=7*sqrt(rand())
   dot(x+cos(a)*r,sin(a)*r,22,rand()<.52?gold:sun,1.2)
  }
 }
 if(which===0){
  // GPU PCB, two fans, perforated bracket, PCIe edge, fins and faceted shroud.
  box(0,0,-13,233,108,4,navy,.29)
  box(-121,-4,12,4,140,38,pale,.63,blue)
  for(const y of [-44,-18,8,34])edge(-124,y,14,6,16,gold,1.5)
  box(-113,64,10,19,3,35,white,.49)
  pins(-104,-55,-13,61,2.38,10,11)
  for(let x=-113;x<116;x+=2.6){
   line(x,52,-12,x,52,10,x%4>1?white:blue,1.19)
   line(x,-52,-12,x,-52,10,pale,.69)
   if(abs(x)<9||abs(x)>105)line(x,-50,1,x,50,1,blue,.56)
  }
  for(let y=-49;y<50;y+=2.6)line(116,y,-13,116,y,10,pale,.98)
  for(let s of [-1,1]){
   fan(56*s)
   for(let t of [-1,1]){
    const c=t===s?gold:pale
    line(0,t*31,19,22*s,t*53,19,c,2.7)
    line(22*s,53*t,19,103*s,53*t,19,white,2.2)
    line(105*s,52*t,19,117*s,t*39,19,c,2.3)
    line(s*117,39*t,19,s*117,0,19,blue,2.4)
    for(let n=0;n<6;n++)line(s*(75+n*4),49*t,20,s*(106+n*1.3),t*(33-n*4),20,n%3?pale:gold,1.22)
    bolt(104*s,42*t,21)
   }
  }
  for(let i=0;i<5700*density;i++){
   const x=(rand()-.5)*230,y=(rand()-.5)*104
   if(hypot(abs(x)-56,y)>49)dot(x,y,17,rand()<.5?blue:pale,.87)
  }
  for(let n=0;n<3;n++)line(-8+n*5,-8,22,-2+n*5,9,22,sun,2.8)
  for(let i=0;i<8;i++)box(68+i*4.5,53,-3,3.8,7,9,gold,.5)
 }else if(which===1){
  // Ceramic carrier, dense contact array, lid and chiplets.
  box(0,0,-4,146,146,7,blue,.76)
  for(let x=-68;x<=68;x+=4)for(let y=-68;y<=68;y+=4){
   if(abs(x)<54&&abs(y)<54)continue
   line(x,y,-4,x,y,4,gold,1.6)
   circle(x,y,4,1,sun,.65)
  }
  box(0,0,11,113,113,11,pale,.8,blue)
  edge(0,0,12,107,107,white,2)
  box(0,0,16,88,84,5,navy,.55)
  for(let i of [-1,1])for(let j of [-1,1]){
   box(21*i,20*j,20,37,35,4,i===j?blue:gold,1)
   for(let k=-15;k<16;k+=3)line(i*21+k,j*20-14,21,i*21+k,j*20+14,21,i===j?pale:sun,1)
  }
  for(let k=-36;k<=36;k+=3)for(let j of [-1,1]){
   line(k,43*j,16,k,54*j,13,gold,1.5)
   line(44*j,k,16,54*j,k,13,pale,1.4)
  }
 }else if(which===2){
  // Two offset DIMMs with separate edge contacts and memory packages.
  for(let s of [-1,1]){
   const y=34*s,x=10*s,z=-16*s
   box(x,y,z,223,51,3,blue,.7)
   pins(x-106,y-21,z+1,85,2.51,10,45)
   box(x,y+21,z+4,221,8,6,pale,.88)
   for(let k=0;k<8;k++){
    const a=x-92+k*26+(k>3?3:0)
    box(a,y-1,z+5,20,27,5,navy,1.3)
    edge(a,y-1,z+5,20,27,pale,1.4)
    for(let j=0;j<7;j++)line(a-8+j*2.7,y+13,z+4,a-8+j*2.7,y+17,z+1,gold,1.4)
    line(a-6,y+6,z+6,a+3,y+6,z+6,pale,1)
    line(a-6,y+2,z+6,a,y+2,z+6,blue,1)
   }
   for(let j=-104;j<106;j+=5)line(x+j,y+24,z+4,x+j+3,y+30,z,white,1.6)
  }
 }else if(which===3){
  box(0,0,0,163,193,5,navy,.73)
  edge(0,0,1,163,193,pale,1.45)
  for(let x of [-75,75])for(let y of [-90,0,90])bolt(x,y,2,3)
  for(let i=-16;i<=16;i++){
   const x=i*1.35
   line(x,26,1,x,-6,1,i%4?blue:gold,.7)
   line(x,-6,1,30+x,-36,1,blue,.7)
   line(14,50+x,1,72,50+x,1,i%3?blue:gold,.69)
  }
  box(-11,44,5,60,62,4,pale,.77)
  edge(-11,44,8,53,55,white,1.6)
  box(-11,44,10,43,43,4,blue,.91)
  for(let i=-19;i<=19;i+=2.3)line(i-11,24,11,i-11,64,11,sun,1.18)
  for(let i=0;i<4;i++){
   box(34+9*i,39,9,5,94,8,i%2?blue:pale,.78)
   line(34+9*i,-6,10,34+9*i,84,10,gold,1.34)
   box(-67,5+i*23,18,23,19,17,pale,.61,blue)
   box(-18,-21-i*19,9,i%2?68:104,7,8,i%2?blue:pale,.75)
   line(-57,-21-i*19,10,6,-21-i*19,10,gold,1.5)
  }
  for(let i=0;i<11;i++)box(-46,12+7*i,11,6,5,10,gold,.88)
  box(48,-45,10,41,43,9,blue,.77)
  for(let i=-14;i<16;i+=4)line(45+i,-61,11,55+i,-29,11,pale,1.2)
  pins(25,-81,3,20,2.2,6,6)
  circle(24,-7,7,10,sun,2)
 }else if(which===4){
  // M.2 storage, controller and NAND packages.
  box(-4,0,0,222,70,6,blue,.91)
  edge(-4,0,1,222,70,pale,1.6)
  for(let k=0;k<28;k++){
   if(k===5||k===6)continue
   line(106,k*2.28-31,0,122,k*2.28-31,0,k%3?gold:sun,3)
  }
  for(let i=0;i<4;i++){
   const a=-73+46*i
   box(a,1,8,39,48,8,i===3?gold:navy,1.3)
   edge(a,1,9,37,46,i===3?sun:pale,1.2)
   for(let j=-14;j<=14;j+=3)for(let k of [-1,1])line(a+j,1+24*k,7,a+j,1+30*k,2,gold,2)
   if(i===3)for(let j=-12;j<=12;j+=2)line(a-13,j,10,a+13,j,10,blue,1.2)
   else for(let j=-2;j<2;j++)line(a-11,5+j*4,9,a+8+j*2,5+j*4,9,pale,1.5)
  }
  circle(-108,0,2,9,sun,3,3)
  for(let i=0;i<10;i++)box(95,-23+i*5,6,11,3,4,i%2?pale:gold,1)
 }else if(which===6){
  // Open clamshell. The lid tilts back from the hinge in the XZ deck.
  const lid=y=>-52-(y+32)*.17
  const screen=(x,y,X,Y,c,n=2)=>line(x,y,lid(y),X,Y,lid(Y),c,n)
  function rim(w,lo,hi,c){
   for(const k of [-w,w])screen(k,lo,k,hi,c)
   for(const y of [lo,hi])screen(-w,y,w,y,c)
  }
  rim(93,-32,88,white);rim(87,-23,81,blue)
  for(let i=0;i<13000*density;i++){
   const x=rand()*186-93,y=rand()*120-32
   const frame=abs(x)>87||y>81||y< -23
   dot(x,y,lid(y),frame?pale:blue,frame?1.25:.55)
  }
  circle(0,84,lid(84),1.4,sun,3)
  // Live trace and reference grid on the display.
  for(let y=-10;y<=70;y+=20)screen(-77,y,77,y,pale,.48)
  const trace=[[-78,24],[-49,24],[-39,35],[-29,17],[-16,62],[-2,-3],[10,36],[19,24],[38,24],[46,32],[54,24],[78,24]]
  for(let i=1;i<trace.length;i++)for(let d=-1;d<=1;d++){
   const [x,y]=trace[i-1],[X,Y]=trace[i]
   screen(x,y+d,X,Y+d,d?gold:sun,3)
  }
  function deck(x,z,w,h,c,n=1){
   for(const a of [x,x+w])line(a,-32,z,a,-32,z+h,c,n)
   for(const b of [z,z+h])line(x,-32,b,x+w,-32,b,c,n)
  }
  deck(-93,-52,186,121,white,2)
  for(let i=0;i<8000*density;i++)dot(rand()*186-93,-33,rand()*121-52,blue,.83)
  for(const x of [-93,93]){
   line(x,-38,-52,x,-38,69,pale,2)
   line(x*.87,-31,-51,x*.56,-31,-51,gold,4)
   for(let z=-44;z<12;z+=17)line(x,-35,z,x,-35,z+10,gold,3)
  }
  line(-93,-38,69,93,-38,69,pale,2)
  for(let r=0;r<6;r++)for(let k=0;k<15;k++){
   const space=r===5&&k===4
   deck(-81+k*11,-42+r*11,space?64:9,8,space?gold:pale,1.15)
   if(space)k+=5
  }
  deck(-28,29,56,33,sun,1.6)
  line(-27,-32,55,27,-32,55,pale)
 }else{
  box(0,0,-4,143,190,20,navy,.62,blue)
  edge(0,0,1,139,186,white,2)
  for(let x of [-63,63])for(let y of [-87,0,87])bolt(x,y,2,3)
  for(let i=0;i<11700*density;i++){
   const r=12+sqrt(rand())*50,a=TAU*rand()
   dot(r*cos(a),23+r*sin(a),4,cos(a*3+1)>.55?pale:blue,.78)
  }
  for(let i=16;i<63;i+=4)circle(0,23,5,i,i%8?blue:pale,.7)
  for(let r of [7,11,15,62])circle(0,23,7,r,r===62?white:sun,2.4,1.3)
  for(let k=0;k<6;k++)bolt(10*cos(k*PI/3),23+10*sin(k*PI/3),8,1)
  box(35,-60,2,52,47,10,blue,.74)
  for(let i=0;i<15;i++)line(32+i,-54,11,2+i*.4,2,12,i%3?sun:gold,2)
  line(2,2,12,13,16,12,white,3)
  circle(38,-55,13,14,gold,3,3)
  circle(38,-55,14,8,white,2)
  pins(-57,-88,-4,30,2.6,8,10)
 }
 return new Float32Array(data)
}

// The pointer gently expands the surface. Displacement follows the offset
// vector itself so there is no hard hole at the centre or rim at the edge.
// Both renderers use a quartic falloff and the same model-relative limits.
// Area grows threefold. Scale the radius and retain the maximum displacement.
const reach=Math.sqrt(3), bend=.42/reach, drift=.076/reach
const vertex=`
attribute vec4 point, tint;
uniform vec3 angle;
uniform vec4 mouse;
uniform vec2 size, center, lag;
uniform float time, scale, pixel, pointSize, burst;
varying vec4 color;
vec2 rotate(vec2 v,float a){
 return vec2(v.x*cos(a)-v.y*sin(a),v.x*sin(a)+v.y*cos(a));
}
void main(){
 vec3 p=point.xyz;
 float seed=tint.w;
 if(point.w!=0.)p.xy=rotate(p.xy-vec2(point.w,0.),time*sign(point.w)*.58)+vec2(point.w,0.);
 float scatter=smoothstep(.0,1.,burst*(1.4-seed*.38));
 float theta=seed*892.19;
 vec3 jitter=vec3(cos(theta),sin(theta),sin(seed*211.));
 p+=jitter*(.32*sin(time*1.52+theta)+scatter*(42.+230.*fract(seed*17.)));
 p.yz=rotate(p.yz,angle.x);
 p.xz=rotate(p.xz,angle.y);
 p.xy=rotate(p.xy,angle.z+scatter*.57);
 float perspective=600./(600.-p.z);
 vec2 screen=center+scale*vec2(p.x,-p.y)*perspective;
 vec2 d=screen-mouse.xy-lag*fract(seed*17.);
 float falloff=max(0.,1.-dot(d,d)/(mouse.w*mouse.w));
 float touch=falloff*falloff*mouse.z;
 screen+=touch*(${bend}*d+${drift}*mouse.w*jitter.xy);
 float brightness=.78+.12*sin(2.*time+seed*300.)+.16*touch;
 gl_Position=vec4((screen/size*2.-1.)*vec2(1.,-1.),0.,1.);
 gl_PointSize=max(1.,pixel*pointSize*(.66+seed*.91)*perspective*(1.+touch*.14));
 color=vec4(tint.rgb*brightness*(.97+p.z*.002),1.-smoothstep(.25,1.,burst));
}`
const fragment=`
precision mediump float;
varying vec4 color;
void main(){
 vec2 uv=gl_PointCoord*2.-1.;
 float r=dot(uv,uv);
 gl_FragColor=vec4(color.rgb,color.a*(1.-smoothstep(.07,1.,r)));
}`
function gpu(canvas,gl){
 const program=gl.createProgram()
 for(const [type,src] of [[gl.VERTEX_SHADER,vertex],[gl.FRAGMENT_SHADER,fragment]]){
  const shader=gl.createShader(type)
  gl.shaderSource(shader,src);gl.compileShader(shader)
  if(!gl.getShaderParameter(shader,gl.COMPILE_STATUS))throw Error(gl.getShaderInfoLog(shader))
  gl.attachShader(program,shader);gl.deleteShader(shader)
 }
 gl.linkProgram(program)
 if(!gl.getProgramParameter(program,gl.LINK_STATUS))throw Error(gl.getProgramInfoLog(program))
 gl.useProgram(program)
 const buffer=gl.createBuffer()
 gl.bindBuffer(gl.ARRAY_BUFFER,buffer)
 for(const [name,offset] of [['point',0],['tint',16]]){
  const i=gl.getAttribLocation(program,name)
  gl.enableVertexAttribArray(i);gl.vertexAttribPointer(i,4,gl.FLOAT,false,32,offset)
 }
 const u={}
 for(const key of ['angle','mouse','lag','size','center','time','scale','pixel','pointSize','burst'])
  u[key]=gl.getUniformLocation(program,key)
 gl.enable(gl.BLEND);gl.blendFuncSeparate(gl.SRC_ALPHA,gl.ONE,gl.ONE,gl.ONE)
 let n=0
 return {
  set(points){n=points.length/8;gl.bufferData(gl.ARRAY_BUFFER,points,gl.STATIC_DRAW)},
  draw(v){
   gl.viewport(0,0,canvas.width,canvas.height)
   gl.clear(gl.COLOR_BUFFER_BIT)
   gl.uniform3f(u.angle,v.pitch,v.yaw,v.roll)
   gl.uniform4f(u.mouse,v.mx,v.my,v.power,v.radius)
   gl.uniform2f(u.lag,v.lagX,v.lagY)
   gl.uniform2f(u.size,v.w,v.h);gl.uniform2f(u.center,v.cx,v.cy)
   for(const key of ['scale','pixel','pointSize','time','burst'])gl.uniform1f(u[key],v[key])
   gl.drawArrays(gl.POINTS,0,n)
  },
  dispose(){
   gl.deleteBuffer(buffer);gl.deleteProgram(program)
   gl.getExtension('WEBGL_lose_context')?.loseContext()
  }
 }
}
// Older drivers without WebGL use the same positions and projection on Canvas2D.
function software(canvas){
 const ctx=canvas.getContext('2d')
 let a,colors
 return {
  set(points){
   a=points;colors=[]
   for(let i=0;i<a.length;i+=8)colors.push('rgb('+[a[i+4],a[i+5],a[i+6]].map(c=>min(255,Math.round(c*260))).join(',')+')')
  },
  draw(v){
   const {w,h,pixel,cx,cy,scale,time,burst,pitch,yaw,roll,power,mx,my,radius,lagX,lagY}=v
   ctx.setTransform(pixel,0,0,pixel,0,0);ctx.clearRect(0,0,w,h)
   ctx.globalCompositeOperation='lighter';ctx.globalAlpha=.87*(1-burst*burst)
   const a0=cos(pitch),a1=sin(pitch),b0=cos(yaw),b1=sin(yaw),c0=cos(roll),c1=sin(roll)
   const f0=cos(time*.58),f1=sin(time*.58),r2=radius*radius
   for(let i=0;i<a.length;i+=8){
    let x=a[i],y=a[i+1],z=a[i+2],fan=a[i+3],seed=a[i+7]
    if(fan){
     const x0=x-fan,s=fan>0?f1:-f1
     x=x0*f0-y*s+fan;y=y*f0+x0*s
    }
    if(burst){
     const r=burst*burst*(45+225*(seed*17%1))
     x+=cos(seed*892)*r;y+=sin(seed*892)*r
    }
    const Y=y*a0-z*a1,Z=y*a1+z*a0,X=x*b0-Z*b1,depth=x*b1+Z*b0
    const k=scale*600/(600-depth)
    let px=cx+(X*c0-Y*c1)*k,py=cy-(X*c1+Y*c0)*k
    let touch=0
    if(power){
     const lag=seed*17%1,dx=px-mx-lagX*lag,dy=py-my-lagY*lag
     const falloff=1-(dx*dx+dy*dy)/r2
     if(falloff>0){
      touch=power*falloff*falloff
      px+=touch*(bend*dx+drift*radius*cos(seed*892.19))
      py+=touch*(bend*dy+drift*radius*sin(seed*892.19))
     }
    }
    const size=v.pointSize*(.55+seed*.64)*(1+.18*touch)
    ctx.fillStyle=colors[i/8];ctx.fillRect(px,py,size,size)
   }
  },
  dispose(){a=colors=null}
 }
}
// A single still layer on software-rendered PCs. No particle updates in the
// CPU model loop. Reuse the two tiny transparent textures across theme flips.
const skies=new Map()
window.hardwareParticleSky=(element,dark,tour=false)=>{
 const key=(tour?'tour-':'')+(dark?'night':'day')
 if(skies.has(key)){element.style.backgroundImage=skies.get(key);return}
 const cv=document.createElement('canvas'),ctx=cv.getContext('2d')
 cv.width=tour?1260:720;cv.height=tour?800:400
 let seed=762
 const next=()=>((seed=Math.imul(seed,1664525)+1013904223>>>0)/4294967296)
 const palette=dark?['#8fc7ff','#e0f3ff']:['#101318','#50545a','#ae6014']
 for(let i=0;i<(tour?1250:640);i++){
  const u=next(),v=next()-.5,r=next()**3,x=u*cv.width
  const y=tour?(v+.5)*cv.height:(.5-.22*sin((u-.5)*5.8)+v*(.22+v*v))*cv.height
  ctx.globalAlpha=(.24+.38*r)*(tour&&u<.44?.5:1)
  const tone=next()
  ctx.fillStyle=palette[!dark&&tone>.86?2:tone<.5?0:1]
  ctx.beginPath();ctx.arc(x,y,.45+.86*r,0,TAU);ctx.fill()
 }
 const sky='url('+cv.toDataURL()+')'
 skies.set(key,sky);element.style.backgroundImage=sky
}
window.startPresentation=(tour,lowMemory)=>{
 const el=id=>document.getElementById(id)
 const ctrl=new AbortController()
 const on=(t,name,fn,opts={})=>t.addEventListener(name,fn,{...opts,signal:ctrl.signal})
 const motion=matchMedia('(prefers-reduced-motion: reduce)')
 const stage=el('tourStage'),copy=el('tourCopy'),tabs=el('tourTabs'),title=el('tourTitle'),next=el('tourNext')
 const light=lowMemory||navigator.deviceMemory<=4||innerWidth<700
 let renderer,canvas,basic=false,disposed=false,raf=0,scene=0,target=0
 let switchTime=-1,entryTime=performance.now(),last=0,tick=0,dirty=true,animation
 const v={power:0,mx:0,my:0,lagX:0,lagY:0,burst:0,time:0}
 let mouseX=-500,mouseY=-500,inside=false
 function geometry(){
  const [,,,w,h]=poses[scene],r=stage.getBoundingClientRect()
  v.cx=r.left+r.width*.5;v.cy=r.top+r.height*.5
  v.w=tour.clientWidth;v.h=tour.clientHeight
  v.scale=min(r.width/w,r.height/h)
  if(scene===0){
   // Perspective makes the left-hand bracket project beyond the PCB.
   const portrait=matchMedia('(max-aspect-ratio:11/10)').matches
   v.scale*=portrait?.88:.85
   v.cx+=v.scale*(portrait?15:19)
   v.cy+=v.scale*12
  }
  v.radius=reach*max(24,min(80,v.scale*19))
  v.pixel=min(devicePixelRatio,light||basic?1:1.75,2000/v.w,1500/v.h)
  v.pointSize=max(1.34,v.scale*.69+.65)*(basic?1.32:light?1.27:1)
  canvas.width=Math.round(v.w*v.pixel);canvas.height=Math.round(v.h*v.pixel)
  for(const span of title.children)span.style.transform='scaleX('+min(1,copy.clientWidth/span.offsetWidth)+')'
  dirty=true
 }
 function shape(){
  const density=basic?.27:light?.49:1
  const points=model(scene,density)
  renderer.set(points)
  canvas.dataset.part=pages[scene][0]
 }
 function create(forceCanvas){
  canvas=document.createElement('canvas')
  canvas.className='tour-cloud';canvas.setAttribute('aria-hidden','true')
  tour.insertBefore(canvas,copy)
  let gl
  try{
   gl=!forceCanvas&&canvas.getContext('webgl',{antialias:false,depth:false,stencil:false,alpha:true,powerPreference:'low-power'})
   if(gl)renderer=gpu(canvas,gl)
  }catch{gl?.getExtension('WEBGL_lose_context')?.loseContext();canvas.remove();return create(true)}
  if(!gl){basic=true;renderer=software(canvas)}
  else on(canvas,'webglcontextlost',e=>{
   e.preventDefault()
   if(disposed||basic)return
   canvas.remove();create(true);shape();geometry();schedule()
  })
  canvas.dataset.renderer=basic?'canvas':'webgl'
 }
 function describe(animate){
  const [,label,a,b,body,detail]=pages[scene]
  el('tourNum').textContent=String(scene+1).padStart(2,'0')+' / '+String(pages.length).padStart(2,'0')
  el('tourLabel').textContent=label
  title.replaceChildren(...[a,b].map(text=>{const s=document.createElement('span');s.textContent=text;return s}))
  title.setAttribute('aria-label',a+' '+b)
  el('tourBody').textContent=body;el('tourDetail').textContent=detail
  const end=scene===pages.length-1
  next.classList.toggle('last',end)
  next.querySelector('b').textContent=end?'Перейти к тестеру':'Листайте вниз'
  next.setAttribute('aria-label',end?'Перейти к тестеру':'Следующая сцена')
  Array.from(tabs.children).forEach((tab,i)=>i===scene?tab.setAttribute('aria-current','step'):tab.removeAttribute('aria-current'))
  geometry();shape()
  animation?.cancel()
  if(animate&&!motion.matches)animation=copy.animate([{opacity:0,translate:'0 24px'},{opacity:1,translate:'0 0'}],{duration:480,easing:'ease-out'})
 }
 const smooth=x=>x*x*(3-2*x)
 function frame(now){
  raf=0
  if(disposed||!tour.open||document.hidden)return
  const reduced=motion.matches
  const interval=basic?50:light?33:1000/48
  if(!dirty&&now-last<interval-1)return schedule()
  const dt=min(70,now-last);last=now;dirty=false
  tick+=dt*.001
  v.time=reduced?0:tick
  v.burst=0
  if(switchTime>=0){
   const t=reduced?1:max(0,min(1,(now-switchTime)/890))
   if(t>=.4&&scene!==target){scene=target;describe(true)}
   if(t===1)switchTime=-1
   else v.burst=t<.4?smooth(t/.4):1-smooth((t-.4)/.6)
  }else if(!reduced&&now-entryTime<1050)v.burst=1-smooth(max(0,(now-entryTime)/1050))
  const pull=inside&&!reduced
  if(pull){
   // Initialise at the actual entry point. A short, bounded lag lets each
   // particle settle in its own time as the pointer moves past it.
   const gain=v.power?1-Math.exp(-dt/26):1
   const lastX=v.mx,lastY=v.my
   v.mx+=(mouseX-v.mx)*gain;v.my+=(mouseY-v.my)*gain
   v.lagX+=lastX-v.mx;v.lagY+=lastY-v.my
   const decay=v.power?Math.exp(-dt/76):0
   const k=decay*min(1,v.radius*.68/max(1,hypot(v.lagX,v.lagY)))
   v.lagX*=k;v.lagY*=k
  }
  v.power+=((pull?1:0)-v.power)*(1-Math.exp(-dt/(pull?58:85)))
  if(reduced||(!pull&&v.power<.003))v.power=v.lagX=v.lagY=0
  const [pitch,yaw,roll]=poses[scene],t=v.time
  v.pitch=pitch+.052*sin(t*.71)+v.power*(v.my/v.h-.5)*.23
  v.yaw=yaw+.102*sin(t*.6)-v.power*(v.mx-v.cx)/v.w*.38
  v.roll=roll+.028*sin(t*.5)+.095*v.burst
  renderer.draw(v)
  if(!reduced||switchTime>=0)schedule()
 }
 function schedule(){
  if(!raf&&!disposed&&!document.hidden)raf=requestAnimationFrame(frame)
 }
 function move(i){
  if(i<0||i>=pages.length||i===target)return
  if(i===scene){
   animation?.cancel();target=scene;switchTime=-1;entryTime=-2000
   dirty=true;schedule();return
  }
  entryTime=-2000
  target=i
  switchTime=performance.now()
  animation?.cancel()
  if(!motion.matches)animation=copy.animate([{opacity:1},{opacity:0,translate:'0 -18px'}],{duration:315,fill:'forwards'})
  dirty=true;schedule()
 }
 function advance(){if(scene===pages.length-1&&target===scene)tour.close();else move(scene+1)}
 tabs.replaceChildren(...pages.map(([short,name],i)=>{
  const b=document.createElement('button')
  b.textContent=short;b.setAttribute('aria-label',name)
  on(b,'click',()=>move(i))
  return b
 }))
 on(next,'click',advance)
 let wheelTime=-1e4,delta=0,prev=-1e4
 on(tour,'wheel',e=>{
  if(e.ctrlKey)return
  e.preventDefault()
  const t=performance.now(),gap=t-prev
  prev=t
  if(gap>150)delta=0
  if(t-wheelTime<550||(gap<100&&t-wheelTime<910))return
  delta+=e.deltaY*(e.deltaMode===1?20:e.deltaMode===2?v.h:1)
  if(abs(delta)<25)return
  move(scene+Math.sign(delta));delta=0;wheelTime=t
 },{passive:false})
 on(tour,'keydown',e=>{
  if(e.altKey||e.ctrlKey||e.metaKey||e.repeat)return
  if(['PageDown','ArrowDown','ArrowRight'].includes(e.key))move(target+1)
  else if(['PageUp','ArrowUp','ArrowLeft'].includes(e.key))move(target-1)
  else if(e.key==='Home')move(0)
  else if(e.key==='End')move(pages.length-1)
  else if((e.key===' '||e.key==='Enter')&&e.target===tour)advance()
  else return
  e.preventDefault()
 })
 let start=null
 function pointer(e){
  mouseX=e.clientX;mouseY=e.clientY
  inside=abs(mouseX-v.cx)<stage.clientWidth*.55&&abs(mouseY-v.cy)<stage.clientHeight*.56
 }
 on(tour,'pointermove',pointer)
 on(tour,'pointerleave',()=>{inside=false})
 on(tour,'pointerdown',e=>{
  if(!e.isPrimary||e.target.closest('button'))return
  start=[e.clientX,e.clientY];pointer(e)
  tour.setPointerCapture(e.pointerId)
 })
 on(tour,'pointerup',e=>{
  if(e.pointerType!=='mouse')inside=false
  if(start){
   const x=start[0]-e.clientX,y=start[1]-e.clientY
   if(max(abs(x),abs(y))>42)move(scene+Math.sign(abs(x)>abs(y)?x:y))
  }
  start=null
 })
 on(tour,'pointercancel',()=>{start=null;inside=false})
 on(document,'visibilitychange',schedule)
 on(motion,'change',()=>{dirty=true;schedule()})
 on(window,'resize',()=>{geometry();schedule()})
 document.fonts.ready.then(()=>{if(!disposed){geometry();schedule()}})
 window.hardwareParticleSky(tour.querySelector('.sky'),document.documentElement.classList.contains('dark'),true)
 create(false);describe(false);schedule()
 return ()=>{
  disposed=true
  ctrl.abort();animation?.cancel();cancelAnimationFrame(raf)
  renderer.dispose();canvas.remove();tabs.replaceChildren()
  tour.querySelector('.sky').style.backgroundImage=''
 }
}
})()
