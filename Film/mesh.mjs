import {assembly,builder,rotor} from '../Scenes/parts.js'
import fs from 'node:fs'
fs.mkdirSync('cache',{recursive:true})
const list={}
function save(name,objects){
  list[name]=objects.map(({geometry:g,origin=[0,0,0],speed=0},i)=>{
    const a=g.attributes,n=a.position.count,data=new Float32Array(9*n)
    for (let j=0;j<n;j++)for (const [k,v] of [a.position,a.normal,a.color].entries())
      data.set(v.array.subarray(j*3,j*3+3),j*9+k*3)
    const file='cache/'+name+i+'.raw'
    fs.writeFileSync(file,Buffer.from(data.buffer))
    g.dispose()
    return {origin,speed,file}
  })
}
for (const kind of ['gpu','cpu','ram','mb','ssd','hdd'])save(kind,assembly(kind))
const dark=0x10151e,iron=0x303c49,steel=0x91a1b0,ice=0x62ffe0,gold=0xe28c45,black=0x070b13
{
 const b=builder(),fans=[]
 b.box(dark,0,0,-1.13,5.75,6.65,.17,.08)
 for(let s of [-1,1]){
   b.box(iron,s*2.85,0,0,.12,6.67,2.4,.048)
   b.box(iron,0,s*3.31,0,5.8,.14,2.4,.05)
   b.box(black,0,s*3.3,1.22,5.7,.064,.03)
   b.box(steel,s*2.84,0,1.202,.021,6.5,.02)
   b.box(black,s*2.24,-3.45,0,.58,.21,1.9,.05)
   for(let j=0;j<68;j++)b.box(black,0,3.368,-1.045+j*.031,4.93,.032,.019)
 }
 b.box(dark,0,-2.62,-.03,5.61,1.2,2.22,.04)
 b.box(ice,.35,-2.058,1.082,4.9,.023,.02)
 b.logo(1.86,-2.63,1.09,2.4)
 for(let i=0;i<32;i++)b.box(black,-2.56+i*.108,-2.62,1.09,.06,.74,.03,0,-.3)
 for(let i=0;i<3;i++){
   let x=1.91,y=2.28-i*1.7
   b.disc(black,x,y,-.572,.836,.19,80)
   b.ring(steel,x,y,-.31,.817,.022,90)
   b.ring(ice,x,y,-.29,.789,.023,90)
   fans.push({geometry:rotor(),origin:[x,y,-.374],speed:.89})
 }
 save('case',[{geometry:b.finish()},...fans])
}
let seed=23
function random(){seed=(1664525*seed+1013904223)>>>0;return seed/4294967296}
for(let k=0;k<6;k++){
 let b=builder()
 b.box(dark,0,-3,-.17,20,29,.28)
 for(let i=0;i<160;i++) {
   let x=(i-80)*.103,y=random()*14-8,h=random()*10+6
   b.box(i%11==0?ice:i%6?iron:gold,x,y,-.019,.018,h,.016)
   for(let m of [-1,1]) b.disc(i%4?steel:gold,x,y+m*h*.5,0,.035,.01,8)
 }
 for(let s of [-1,1])for(let i=0;i<13;i++){
   b.box(i%4==0?ice:i%3?steel:gold,s*(.083+i*.078),-9.2,.005,i%4==0?.02:.011,14,.019)
 }
 for(let y=-15;y<8;y+=1.29)for(let s of [-1,1])for(let i=0;i<5;i++){
   let x=s*(2.08+1.54*i),h=.14+random()*(i?.86:.41)
   if(Math.abs(y)<2.7&&i==0) continue
   b.box(black,x,y,h*.5,1.33,1.024,h,.032)
   b.box(i%2?dark:iron,x,y,h,1.24,.95,.055,.018)
   for(let j=0;j<9;j++)for(let d of [-1,1])b.box(j==0&&d>0?ice:steel,x+(j-4)*.143,y+d*.55,.043,.062,.157,.066)
   if((k+i)%3==0)for(let j=0;j<10;j++)b.box(j%3?iron:steel,x+(j-4.5)*.117,y,h+.12,.057,.96,.2)
   else {b.box(random()>.5?steel:gold,x-.23,y+.31,h+.034,.54,.038,.017);b.box(ice,x+.494,y-.32,h+.034,.074,.074,.02)}
 }
 b.box(black,0,0,.106,4.46,4.46,.21,.062)
 b.box(steel,0,0,.21,4.19,4.19,.062,.028)
 b.box(iron,0,0,.264,4.14,4.14,.083,.045)
 b.box(black,0,0,.31,3.81,3.81,.039)
 let nx=[7,4,10,3,6,6][k],ny=[7,4,4,3,6,6][k],w=3.63/nx,h=3.63/ny
 for(let i=0;i<nx;i++)for(let j=0;j<ny;j++){
   let x=w*(i-(nx-1)*.5),y=h*(j-(ny-1)*.5),z=.36+random()*.075
   b.box((i+j)%3==1?iron:dark,x,y,z,w*.94,h*.94,.12,.02)
   b.box((j+i)%2==0?ice:gold,x,y+h*.38,z+.067,w*.76,.019,.016)
   for(let n=0;n<6;n++)b.box(n%3?iron:steel,x+w*(n-2.5)*.136,y-h*.06,z+.062,w*.061,h*.59,.01)
 }
 for(let s of [-1,1])for(let n=0;n<44;n++){
   b.box(n%3?gold:ice,(n-21.5)*.093,s*2.24,.156,.046,.183,.16)
   b.box(n%3?gold:ice,s*2.24,(n-21.5)*.093,.156,.183,.046,.16)
 }
 if(k==5) for(let j=0;j<43;j++)b.ring(j%7?steel:ice,0,0,.522,.08+j*.044,.01,100)
 else b.logo(0,0,.55,4.8)
 save('die'+k,[{geometry:b.finish()}])
}
fs.writeFileSync('cache/mesh.json',JSON.stringify(list))
