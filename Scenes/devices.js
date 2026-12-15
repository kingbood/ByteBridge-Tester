import * as T from 'three'
const black=0x101215,ink=0x242729,grey=0x54585b,steel=0x99a3ae,al=0xc9cdd0,white=0xf5f7fc,pin=0xd5a64e
export function processor(b,m){
 const {part,poly,box,label,disc}=b
 const am4=m.socket==='AM4',am5=m.socket==='AM5',long=m.socket==='1700',intel=!am4&&!am5
 const Y=long?1.95:1.67
 box(0x104739,0,0,0,3.34,2*Y,.108,.031)
 box(0x133d30,0,0,.053,3.27,Y*2-.073,.012)
 poly(pin,[[-1.60,-Y+.06],[-1.41,-Y+.06],[-1.6,-Y+.25]],0,0,.064,.006,0)
 for(const s of [-1,1]){
  for(let i=0;i<31;i++){
   const x=(i-15)*.096
   if((i*7)%11<6)box(pin,x,s*(Y-.08),.065,.044,.035,.01)
   if(i%3===0)box(pin,s*1.6,x,.064,.044,.054,.01)
  }
  if(intel||am5)for(const y of long?[-1.33,1.33]:[.89]){
    disc(black,s*1.64,y,.061,.071,.013,16)
  }
 }
 if(am5){
  const edge=[[-1.48,-.41],[-1.48,.41],[-1.05,.41],[-1.05,1.02],[-1.48,1.02],[-1.48,1.48],[-1.02,1.48],[-1.02,1.05],[-.41,1.05],[-.41,1.48],[.41,1.48],[.41,1.05],[1.02,1.05],[1.02,1.48],[1.48,1.48],[1.48,1.02],[1.05,1.02],[1.05,.41],[1.48,.41],[1.48,-.41],[1.05,-.41],[1.05,-1.02],[1.48,-1.02],[1.48,-1.48],[1.02,-1.48],[1.02,-1.05],[.41,-1.05],[.41,-1.48],[-.41,-1.48],[-.41,-1.05],[-1.02,-1.05],[-1.02,-1.48],[-1.48,-1.48],[-1.48,-1.02],[-1.05,-1.02],[-1.05,-.41]]
  poly(steel,edge,0,0,.09,.181,.019)
  for(const s of [-1,1])for(const t of [-1,1])for(let i=0;i<4;i++){
   const x=(.53+.12*i)*s
   box(pin,x,1.28*t,.09,.072,.149,.046)
   box(steel,1.28*t,x,.09,.149,.072,.046)
  }
 }else{
  const w=intel?1.43:1.5
  box(black,0,0,.099,2*w,2*Y-.35,.081,.05)
  box(steel,0,0,.155,2*w,2*Y-.37,.16,.066)
  if(intel){
   for(const s of [-1,1]){
    box(grey,s*1.33,0,.221,.192,1.25,.04,.019)
    box(al,s*1.34,0,.25,.165,1.15,.019,.008)
    for(const t of [-1,1])box(al,s*1.26,t*(Y-.52),.25,.27,.54,.11,.047)
   }
  }
  box(al,0,0,.25,intel?2.45:2.87,2*Y-.46,.115,.063)
  if(!long)disc(grey,1.045,1.193,.312,.045,.009,18)
 }
 // Socket-side contact field, not a pinout or working interface.
 const grid=am4?38:long?40:am5?44:36,rows=long?46:grid
 for(let x=0;x<grid;x++)for(let y=0;y<rows;y++){
  const u=(x-(grid-1)/2)*3.11/grid,v=(y-(rows-1)/2)*(Y*2-.22)/rows
  if(Math.abs(u)<.48&&Math.abs(v)<.52)continue
  if(am4)part(new T.CylinderGeometry(.012,.017,.19,5),pin,u,v,-.147,Math.PI/2)
  else box(pin,u,v,-.061,.79*3.1/grid,.051,.011)
 }
 for(let x=-3;x<=3;x++)for(let y=-4;y<=4;y++){
  if((x+y)%3===0)continue
  box(steel,x*.117,y*.1,-.078,.08,.062,.047)
  box(ink,x*.117,y*.1,-.104,.042,.062,.01)
 }
 const z=am5?.296:.311
 if(intel){
  label('INTEL® CORE™ '+m.code.slice(0,2).toUpperCase(),0,.555,z,1.94,.232,grey)
  label(m.code,0,.216,z,1.38,.228,grey)
  label('LGA '+m.socket,0,-.116,z,.97,.135,grey)
  label('INTEL',0,-.81,z,.68,.13,grey)
 }else{
  label('AMD',0,.706,z,.73,.265,grey)
  label('RYZEN',0,.18,z,am5?1.88:2.35,.476,grey)
  label('AMD Ryzen '+m.code,0,-.36,z,1.76,.165,grey)
  label('SOCKET '+m.socket,0,-.72,z,.72,.088,grey)
 }
}
export function other(b,m){
 const {box,disc,ring,screw,label,poly}=b
 if(m.id==='beast'){
  box(black,0,0,0,5.83,1.36,.1,.041)
  for(const s of [-1,1]){
   box(ink,0,.126,.112*s,5.9,1.171,.15,.057)
   for(let j=0;j<7;j++)box(grey,s*(1.84+j*.138),.58,.19*s,.044,.22,.031,0,-.57)
   for(let j=0;j<5;j++)box(black,s*1.92,-.398+j*.069,.197*s,1.77,.027,.02)
   box(black,s*2.9,.13,.01,.17,.14,.402)
  }
  for(let i=0;i<144;i++)if(i!==67)box(pin,(i-71.5)*.0395,-.584,0,.028,.179,.12)
  for(let i=0;i<4;i++)box(i%2?black:grey,.05+i*.13,.09,.207,.074,1.33,.038,0,.68)
  label('FURY',-1.29,.047,.212,1.677,.45,al)
  label('KINGSTON',-1.64,.39,.212,.896,.106,steel)
  label('BEAST',1.82,.066,.213,1.027,.179,al)
  label('DDR4',2.52,.451,.215,.47,.108,white)
 }else if(m.id==='nv3'){
  box(0x16478a,0,0,0,6.1,1.677,.073,.02)
  for(let i=0;i<29;i++)if(i!==4&&i!==5)box(pin,2.947,(i-14)*.054,0,.229,.038,.083)
  ring(pin,-2.974,0,.04,.18,.035);disc(black,-2.98,0,.04,.155,.03)
  for(let i=0;i<7;i++)for(const s of [-1,1])box(steel,2.697,s*(.156+i*.09),.056,.123,.052,.04)
  for(let i=0;i<4;i++)box(black,-1.998+i*1.279,0,.093,1.16,1.27,.14,.024)
  box(white,-.066,0,.17,5.19,1.383,.023,.01)
  box(0x154886,-.066,.564,.19,5.18,.231,.01)
  label('Kingston',-1.83,.56,.201,1.261,.184,white)
  label('NV3',-1.94,.081,.21,1.09,.39,black)
  label('PCIe 4.0   NVMe   M.2',-.24,.085,.21,1.85,.173,black)
  label('CE    FCC    RoHS',1.43,-.445,.21,1.63,.197,black)
  for(let j=0;j<76;j++)box(black,-2.408+j*.037,-.423,.196,j%3?.012:.031,.257,.01)
 }else if(m.id==='a400'){
  box(ink,0,0,0,4.75,3.31,.32,.096)
  box(steel,0,0,.158,4.686,3.24,.03,.013)
  box(0x424343,0,0,.178,4.627,3.18,.025,.013)
  for(const x of [-1.77,1.77])for(const y of [-1.37,1.37]){
   disc(black,x,y,.203,.166,.035);screw(x,y,.228)
  }
  label('Kingston',.656,-.118,.203,2.72,.66,black)
  label('A400',-1.481,-.159,.205,.935,.342,ink)
  box(black,0,0,-.17,3.33,2.2,.03)
  label('Kingston   SATA  6Gb/s',0,0,-.193,2.86,.24,al,'back')
 }else if(m.id==='barracuda'){
  box(ink,0,0,0,3.32,4.65,.65,.128)
  box(steel,0,0,.326,3.31,4.62,.121,.057)
  box(white,0,.019,.394,3.07,4.13,.027,.012)
  box(0x66af34,0,1.46,.414,3.04,1.16,.025)
  disc(black,0,.624,.433,1.16,.036,80)
  label('Seagate',0,1.827,.457,1.29,.275,white)
  label('BARRACUDA',0,.73,.458,2.11,.29,white)
  label('COMPUTE',0,.251,.457,1.11,.17,0x93d952)
  label('SATA     6 Gb/s',0,-.94,.446,1.899,.234,ink)
  for(let i=0;i<60;i++)box(black,-1.29+i*.043,-1.55,.429,i%4?.012:.033,.359,.024)
  for(const s of [-1,1])for(const t of [-1,1])screw(1.48*s,2.13*t,.417)
  box(0x155041,0,-.9,-.35,3.1,2.6,.083,.05)
  for(let i=0;i<3;i++)box(ink,i-.89,-1.03,-.43,.57,.566,.09)
 }else{
  box(0x191b1d,0,0,0,3.93,3.93,.074,.034)
  for(let j=0;j<76;j++)box(j%5?ink:grey,-1.781+j*.047,0,.04,.006,3.77,.006)
  for(let x of [-1.36,-.79,.02])for(let i=0;i<7;i++){
   box(steel,x+i*.074,1.79,.113,.055,.164,.145)
   box(black,x+i*.074,1.541,.123,.058,.162,.148)
  }
  box(grey,-.313,.715,.111,1.104,1.104,.152)
  box(black,-.313,.715,.189,.504,.504,.016)
  for(let i=0;i<27;i++)for(let j=0;j<27;j++){
   if(Math.abs(i-13)<7&&Math.abs(j-13)<7)continue
   box(ink,-.313+(i-13)*.038,.715+(j-13)*.038,.191,.021,.021,.01)
  }
  for(let s of [-1,1]){
   box(black,-.313,.715+s*.699,.166,1.361,.171,.23,.022)
   for(let x of [-.837,.21])screw(x,.715+s*.699,.282)
  }
  for(let i=0;i<4;i++){
   box(ink,.745+i*.205,.773,.157,.157,2.13,.223)
   box(black,.745+i*.205,.773,.271,.063,2.03,.024)
   for(let s of [-1,1])box(steel,.745+i*.205,.773+s*1.062,.236,.13,.132,.127)
  }
  for(let j=0;j<6;j++){
   box(steel,-1.787,1.666-j*.435,.272,.375,.372,.451,.014)
   box(black,-1.981,1.666-j*.435,.27,.021,.254,.278)
  }
  for(let i=0;i<13;i++)box(ink,-1.233,.107+i*.123,.259,.499,.088,.413)
  box(ink,1.08,-1.01,.176,.914,.742,.229,.03)
  label('msi',1.08,-1.01,.302,.67,.26,steel)
  box(steel,-.411,-.713,.167,2.24,.183,.21)
  box(black,-.411,-.713,.271,2.112,.058,.027)
  box(ink,-.637,-.359,.14,1.68,.383,.18,.032)
  label('M.2 SHIELD',-.637,-.359,.24,1.178,.123,steel)
  for(let i=0;i<2;i++)box(black,-1.243,-1.172-i*.393,.149,.614,.161,.207)
  disc(steel,-.517,-1.322,.108,.208,.122)
  for(let i=0;i<24;i++)for(let j=0;j<2;j++)box(pin,-1.681+i*.137,-1.86+j*.07,.106,.031,.034,.127)
  for(let j=0;j<12;j++)for(let i=0;i<2;i++)box(black,1.655+i*.115,1.31-j*.106,.21,.103,.096,.313)
  for(let j=0;j<4;j++)box(black,1.777,-.7-j*.239,.162,.282,.206,.229)
  for(let x of [-1.79,.487,1.8])for(let y of [-1.611,1.831])ring(steel,x,y,.064,.052,.013,14)
 }
}
