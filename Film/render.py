"""Offline film renderer. All camera movement and geometry are 3-D."""
import numpy as np, moderngl as gl, json, os, sys, time, subprocess
from math import sin,cos,tan,pi
from functools import lru_cache
from PIL import Image,ImageDraw,ImageFont
W,H,FPS,D=1280,720,24,49
ctx=gl.create_standalone_context(backend="egl")
screen=ctx.simple_framebuffer((W,H),components=3)
tex=ctx.texture((W,H),4)
depth=ctx.depth_texture((W,H))
depth.compare_func=''
fbo=ctx.framebuffer([tex],depth)
vs="""#version 330
uniform mat4 M,VP;in vec3 pos,nor,col;
out vec3 c,n,p;
void main(){
 vec4 v=M*vec4(pos,1);p=v.xyz;n=mat3(M)*nor;c=col;
 gl_Position=VP*v;
}"""
p=ctx.program(vertex_shader=vs,fragment_shader="""#version 330
in vec3 c,n,p;
uniform vec3 eye,hue;
uniform float time,inside;
out vec4 outColor;
void main(){
 vec3 N=normalize(n),V=normalize(eye-p);
 if(dot(V,N)<0.)N=-N;
 vec3 R=reflect(-V,N);
 float top=max(0.,dot(N,normalize(vec3(-.6,.6,.8))));
 float f=pow(1.-clamp(dot(N,V),0.,1.),3.);
 float wave=sin(time*1.72);
 float key=1.-smoothstep(.0,.41,abs(dot(R,normalize(vec3(1.,.32,-.54+.38*wave)))));
 float rim=1.-smoothstep(.0,.12,abs(dot(R,normalize(vec3(-.56,1.,.12+.32*wave)))));
 float kick=pow(max(0.,dot(R,normalize(vec3(.74,-.62,.45)))),12.);
 float bright=smoothstep(.008,.53,max(c.r,c.b));
 vec3 base=pow(c,vec3(.48));
 base=mix(base,vec3(dot(base,vec3(.21,.72,.07))),.43);
 vec3 light=vec3(.85,.91,1.)*key*key+.44*hue*rim+vec3(1.,.61,.39)*kick;
 vec3 rgb=base*(.32+.58*top+.17*N.y+.18*wave*N.x)+light*(.084+bright*.62+.4*f);
 rgb+=f*(.17+.38*bright)*mix(vec3(1.,.92,.88),hue,.64);
 float scan=sin(.8*p.x+1.6*p.y+time*3.);
 rgb+=.29*pow(max(scan,0.),22.)*bright*hue;
 if(c.g>.91 && c.r<.37)rgb=mix(hue,vec3(1.),.24)+.23*scan;
 if(c.r>.4 && c.g<.35)rgb+=vec3(.27,.095,.03);
 if(inside>.5){
   rgb*=.86+min(.23,p.z*.5);
   rgb+=hue*.1*exp(-abs(p.x)*1.57);
   rgb=mix(rgb,vec3(.044,.075,.106)+.086*hue,smoothstep(5.,17.,length(p-eye)));
 }
 outColor=vec4(rgb,1.);
}""")
quad="""#version 330
out vec2 uv;
void main(){
 uv=vec2((gl_VertexID<<1)&2,gl_VertexID&2);
 gl_Position=vec4(uv*2.-1.,0.,1.);
}"""
post=ctx.program(vertex_shader=quad,fragment_shader="""#version 330
in vec2 uv;
out vec4 color;
uniform sampler2D frame,dep;
uniform vec3 hue;
uniform float flash,shade,hit;
void main(){
 vec2 d=vec2(1./1280.,1./720.),v=uv-vec2(.65,.55);
 vec3 c=texture(frame,uv).rgb;
 float z=texture(dep,uv).r;
 vec3 sum=vec3(0.);
 float ao=0.;
 vec3 near=c*4.;
 for(int i=0;i<8;i++){
   float t=float(i)*2.39996;
   vec2 r=vec2(cos(t),sin(t))*d;
   float dz=z-texture(dep,uv+r*(2.+float(i)*1.5)).r;
   ao+=smoothstep(.000005,.00009,dz)*(1.-smoothstep(.001,.0035,dz));
   vec3 a=texture(frame,uv+r*(float(i)*.83+2.)).rgb;
   vec3 b=texture(frame,uv+r*(float(i)*2.1+7.)).rgb;
   sum+=max(a-.62,vec3(0.))+.62*max(b-.68,vec3(0.));
   if(i<4) near+=texture(frame,uv+r*.82).rgb;
 }
 c=(near*.125)*(1.-ao*.073);
 vec3 bg=vec3(.03,.041,.063)+exp(-dot(v,v)*5.)*(vec3(.15,.168,.185)+.068*hue)+vec3(.12,.1,.086)*uv.y*uv.y;
 if(z>=.999999)c+=bg;
 c+=sum*.126;
 c*=1.-.52*dot(uv-.5,uv-.5);
 c*=mix(1.,smoothstep(.18,.69,uv.x)*.89+.11,shade);
 c+=vec3(.41,.62,.7)*flash*exp(-1.6*dot(uv-.5,uv-.5));
 c+=hue*.47*hit*exp(-abs(uv.y-.5)*140.);
 color=vec4(c,1.);
}""")
postvao=ctx.vertex_array(post,[])
post['frame']=0;post['dep']=1
dust=ctx.program(vertex_shader="""#version 330
uniform mat4 VP;
uniform vec3 hue;
uniform float time,flare;
in vec4 pt; out vec3 tint;
void main(){
 vec3 v=pt.xyz;
 float n=pt.w,ang=time*.54+v.z*1.8;
 v.x+=.6*sin(ang);v.y+=.36*cos(ang);
 vec3 knot=vec3(2.4*sin(ang),1.46*cos(ang*1.48),1.3*sin(ang*.5));
 v=mix(v,knot+v*.056,flare);
 vec4 r=VP*vec4(v,1);
 gl_Position=r;
 gl_PointSize=clamp(12.*(n+.25)/r.w,.8,4.);
 tint=(n<.43?vec3(1.,.61,.29):hue)*(.31+.27*sin(n*76.+time*1.3)+.88*flare);
}""",fragment_shader="""#version 330
in vec3 tint;out vec4 color;
void main(){color=vec4(tint*max(0.,1.-2.*length(gl_PointCoord-.5)),1.);}""")
rng=np.random.default_rng(42)
pts=rng.uniform([-10,-6,-10,0],[10,6,3,1],(17000,4)).astype('f')
star=ctx.vertex_array(dust,[(ctx.buffer(pts),'4f','pt')])
assets={}
for name,meshes in json.load(open('cache/mesh.json')).items():
    assets[name]=[(ctx.vertex_array(p,[(ctx.buffer(open(o['file'],'rb').read()),'3f 3f 3f','pos','nor','col')]),o['origin'],o['speed']) for o in meshes]
def T(x=0,y=0,z=0,s=1):
    return np.array([[s,0,0,x],[0,s,0,y],[0,0,s,z],[0,0,0,1.]])
def R(x=0,y=0,z=0):
    a,b,c,d,e,f=cos(x),sin(x),cos(y),sin(y),cos(z),sin(z)
    return np.array([[e*c,e*b*d-f*a,e*d*a+f*b,0],[f*c,f*b*d+e*a,f*d*a-e*b,0],[-d,c*b,c*a,0],[0,0,0,1.]])
def unit(a):return a/np.linalg.norm(a)
def mat(a):return a.T.astype('f').tobytes()
def view(cam,target=(0,0,0),roll=0,shift=0,up=(0,1,0)):
    z=unit(np.subtract(cam,target));x=unit(np.cross(up,z));y=np.cross(z,x)
    mv=T();mv[:3,:3]=[x,y,z]
    # fixed film gate, with lens shift to preserve perspective off centre
    proj=np.array([[1.36,0,-shift,0],[0,2.418,0,0],[0,0,-1.0006,-.04001],[0,0,-1.,0]])
    vp=mat(proj@R(z=roll)@mv@T(*np.negative(cam)))
    p['VP'].write(vp);p['eye'].value=tuple(cam);dust['VP'].write(vp)
def draw(kind,m,t):
    for mesh,pos,speed in assets[kind]:
        p['M'].write(mat(m@T(*pos)@R(z=t*speed*5.87)))
        mesh.render()
def clamp(x):return min(1.,max(0.,x))
def ease(x):
    v=clamp(x);return v*v*(3.-2*v)
def window(t,a,b,d=.35):return ease((t-a)/d)*ease((b-t)/d)
def tower(t):
    for i,(name,x,y,z,s,angle) in enumerate([
      ('case',0,0,0,1,0),('mb',-.87,.78,-.874,.985,0),('cpu',-1.17,1.43,-.445,.313,0),
      ('ram',.21,1.34,-.275,.303,pi/2),('ssd',-1.39,.47,-.36,.253,0),
      ('hdd',-.7,-1.55,-.39,.29,0),('gpu',-.31,-.42,.51,.71,0)]):
        a=1-ease((t-.18-i*.596)/1.62)
        if a<1:
            draw(name,T(x+(-1 if i%2 else 1)*a*4.85,y+(2-i%3)*a,z+a*4.44,s)@R(.82*a,-1.8*a,angle+a*.4),t)
kinds=['gpu','cpu','ram','mb','ssd','hdd']
palette=[(.24,1.,.88),(1.,.59,.23),(.3,.73,1.),(.35,1.,.81),(.65,.54,1.),(1.,.67,.31)]
targets=[(0,.01,.51),(0,0,.46),(-.98,-.66,.56),(-.31,.662,.36),(1.647,0,.22),(-.71,0,.42)]
def frame(t):
    k=int((t-7)//6); u=(t-7)%6
    interior=0<=k<6 and u>=2.64
    hue=palette[k] if 0<=k<6 else palette[0]
    flash=0;flare=0;sh=.91
    fbo.use();fbo.clear();ctx.enable_only(gl.DEPTH_TEST|gl.PROGRAM_POINT_SIZE)
    p['time']=t;p['hue']=hue;p['inside']=float(interior)
    if t<7:
        dive=ease((t-5.62)/1.54)**2
        flare=1-ease(t/2.12)
        cam=np.array([6.7*cos(.36*t),1.65+.86*sin(t*.71),11.84-.26*t])
        view(cam*(1-dive)+np.array([-.31,-.42,1.74])*dive,(-.31*dive,-.42*dive,0),-.18+.049*t,.34*(1-dive))
        tower(t);sh=window(t,.23,6.42,.57)
        flash=ease((t-6.78)/.23)
    elif k<6:
        if not interior:
            a=ease(u/1.8); d=ease((u-1.52)/1.22)**2
            focus=np.array(targets[k])*d
            dist=[6.69,5.91,6.19,6.02,6.34,5.72][k]*(1.14-.06*a+.49*(1-ease(u/.84)))
            side=(1 if k%2==0 else -1)
            cam=np.array([side*dist*(.89-.83*a),dist*(.36-.18*a),dist*(.63+.32*a)])*(1-d)+focus+[0,0,.15*d]
            view(cam,focus,side*(-.54+.79*a+.43*d),.367*(1-d))
            draw(kinds[k],R(0,side*(1-ease(u/.8))*1.41,0),t)
            flash=.77*(1-ease(u/.24))+.89*ease((u-2.40)/.235)
            sh=window(u,-.28,2.38)
        else:
            w=(u-2.64)/3.36;a=1-(1-w)**3
            # A low fly-through along the traces lifts to reveal the die.
            orbit=sin(k*3.71+2.7*w)*2.87
            target=(-.48*(1-w),-6.9+7.13*a,.29)
            view((orbit*a,-13.7+10.14*a,.48+4.56*ease(w*1.14)),target,.29*cos(k*2.+3.45*w),.308*ease(w*4),(0,0,1))
            draw('die'+str(k),T(),t)
            sh=window(u,2.65,5.99,.28);flash=.88*(1-ease((u-2.64)/.2))+.7*ease((u-5.83)/.18)
    else:
        u=t-43;a=ease(u/2.1)
        flash=.67*(1-ease(u/.26))
        cam=(3.6-5.6*ease(u/6),1.39,2.04+9.34*a)
        view(cam,(0,0,0),.21*(1-a),.354)
        tower(t);flare=ease((u-3.5)/2.4)* .84
    ctx.enable(gl.BLEND);ctx.blend_func=gl.ONE,gl.ONE
    dust['time']=t;dust['hue']=hue;dust['flare']=flare
    star.render(gl.POINTS,vertices=17000 if flare>0 else 3400)
    ctx.enable_only(0);screen.use()
    tex.use(0);depth.use(1);post['hue']=hue;post['flash']=flash;post['shade']=sh;post['hit']=flash
    postvao.render(vertices=3)
    img=Image.frombytes("RGB",(W,H),screen.read(), "raw","RGB",0,-1)
    titles(img,t,k,u,hue)
    if t<.4 or t>D-.65:img=Image.blend(Image.new("RGB",(W,H)),img,window(t,0,D,.58))
    return img
data=[
 ('GPU','Видеокарта',['Температура','Видеопамять','Частота ядра'],['62 °C','12 ГиБ','2 490 МГц'],'В объявлении нажмите «Проверить комплектующее».'),
 ('CPU','Процессор',['Температура','Ядра / потоки','Частота ядра'],['58 °C','8 / 16','4 800 МГц'],'Закройте игры и подключите компьютер к сети питания.'),
 ('RAM','Память',['Температура DIMM','Объём ОЗУ','Скорость'],['41 °C','32 ГиБ','5 600 МТ/с'],'Сверьте тип устройства. Подтвердите проверку и нажмите «Запустить».'),
 ('MB','Плата',['Модель платы','Версия BIOS','Слоты памяти'],['B650M','F32','4'],'Для платы соберём данные Windows. Разъёмы проверьте вручную.'),
 ('SSD','SSD',['Температура','Износ','Чтение выборки'],['44 °C','3 %','2 850 МиБ/с'],'Для дисков сначала сохраните резервную копию. Запись на SSD по желанию.'),
 ('HDD','Жёсткий диск',['Температура','Наработка','Чтение выборки'],['36 °C','1 470 ч','151 МиБ/с'],'Следите за тестом. При необычном шуме нажмите «Остановить».')]
@lru_cache(None)
def font(size,bold=650):
    f=ImageFont.truetype('../Tester/ui/manrope.ttf' if bold else '/usr/share/fonts/truetype/dejavu/DejaVuSansMono.ttf',size)
    if bold:f.set_variation_by_axes([bold])
    return f
white='#f6fafc';silver='#c1ccd7';mint='#65f7db'
@lru_cache(300)
def typeface(text,size,weight,color):
    f=font(size,weight);l,t,r,b=f.getbbox(text,anchor='lm')
    stamp=Image.new('RGBA',(r-l+12,b-t+12))
    ImageDraw.Draw(stamp).text((6-l,6-t),text,font=f,anchor="lm",fill=color,stroke_width=1 if size>=69 else 0,stroke_fill=color)
    return stamp,t-6
def titles(img,t,k,u,hue):
    g=ImageDraw.Draw(img,'RGBA')
    def txt(x,y,text,size,weight=650,color=white,a=1):
        if a<.002:return
        stamp,dy=typeface(text,size,weight,color)
        mask=stamp.getchannel('A')
        if a<.999:mask=mask.point(lambda p:p*a)
        img.paste(stamp,(round(x-6),round(y+dy)),mask)
    accent=tuple(round(q*243) for q in hue)
    for i in range(3):
        x=63+i*10
        g.polygon([(x,60),(x+8,37),(x+14,37),(x+6,60)],fill=mint if i==2 else white)
    txt(108,47,'ByteBridge',24,800)
    txt(271,49,'HARDWARE TESTER',14,0,silver)
    txt(1117,48,'0'+str(max(0,min(6,k+1)))+'  /  06',17,0)
    g.line((62,674,1218,674),(205,235,255,65),2)
    g.line((62,674,63+int(1155*t/D),674),accent,2)
    if k<0:
        a=window(t,.14,6.48,.61);x=62-42*(1-a)
        txt(x,218,'ЗНАКОМСТВО  /  49 СЕКУНД',16,0,accent,a)
        txt(x,302,'Что внутри',76,800,white,a)
        txt(x,385,'вашего ПК?',76,800,accent,a)
        txt(x,489,'Шесть проверок для объявления',24,600,silver,a)
        txt(x,529,'на ByteBridge',24,650,silver,a)
    elif k<6:
        code,name,labels,vals,helptext=data[k]
        a=window(u,-.03,2.44,.35)
        x=63-48*(1-a)
        txt(x,262,'0'+str(k+1)+'   /   '+code,21,0,accent,a)
        txt(x,342,name,56 if len(name)>10 else 68,800,white,a)
        txt(x,421,['Память и вычисления','Стабильность под нагрузкой','Запись и сверка шаблонов','BIOS и контроллеры','SMART и скорость','Выборочное чтение'][k],24,550,silver,a)
        a=window(u,2.74,5.96,.29)
        txt(63,154,code+'   /   ПРИМЕР ПОКАЗАНИЙ',17,0,accent,a)
        for j in range(3):
            b=window(u,2.75+j*.143,5.96,.28)
            y=224+j*112+15*(1-b)
            txt(62,y,labels[j],21,600,silver,b)
            txt(62,y+48,vals[j],43,780,white,b)
            g.line((66,int(y+88),385,int(y+88)),(221,246,255,round(46*b)))
        b=window(u,.3,5.94,.37)
        g.rounded_rectangle((56,593,round(94+font(22).getlength(helptext)),650),12,fill=(4,9,16,round(214*b)))
        txt(75,620,helptext,22,650,white,b)
    else:
        a=window(u,.33,6,.47)
        txt(62,190,'BYTEBRIDGE  /  ОТЧЁТ',17,0,accent,a)
        txt(62,273,'Результат',73,800,white,a)
        txt(62,352,'в объявлении',67,800,accent,a)
        txt(62,450,'Откройте сводку в том же профиле',23,650,white,a)
        txt(62,487,'браузера, где создали черновик.',23,650,white,a)
        txt(62,551,'При локальном запуске сохраните JSON.',20,600,silver,a)
if __name__=='__main__':
    start=time.time()
    if 'preview' in sys.argv:
        sheet=Image.new('RGB',(480*3,270*5))
        for i,t in enumerate([1.3,3.8,5.57,7.53,8.48,9.42,9.9,10.8,12.41,14.2,20.23,26.35,32.19,38.17,46.6]):
            im=frame(t);sheet.paste(im.resize((480,270)),((i%3)*480,(i//3)*270))
            if i in (4,8):im.save('cache/shot%d.png'%i)
        sheet.save('cache/sheet.jpg',quality=93)
    else:
        sink=subprocess.Popen('ffmpeg -v error -y -f rawvideo -pix_fmt rgb24 -s 1280x720 -r 24 -i pipe:0 -an -c:v libx264 -threads 3 -preset veryfast -crf 17 -maxrate 4M -bufsize 7M -pix_fmt yuv420p cache/tour.mp4'.split(),stdin=subprocess.PIPE)
        for i in range(FPS*D):
            sink.stdin.write(frame(i/FPS).tobytes())
            if i%48==0:print(i,round(time.time()-start,1),flush=True)
        sink.stdin.close()
        assert sink.wait()==0
    print(time.time()-start)
