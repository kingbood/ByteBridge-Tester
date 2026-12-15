import {variants} from './variants.js'
import ids from './pci.json' with {type:'json'}
// Display-only profiles. No seller input, report fields or diagnostic decisions.
const prefix=chip=>chip.startsWith('1')?'GTX':/^[67]/.test(chip)?'RX':'RTX'
const gpu=(id,maker,board,chip,housing,count,details={})=>({
 id,kind:'gpu',name:maker+' '+board+' '+prefix(chip)+' '+chip,prefix:prefix(chip),maker,chip,housing,count,...details
})
export const models=[
 gpu('jet2060s','Palit','JetStream','2060 SUPER','jet',2,{blades:9}),
 gpu('dual4060','ASUS','Dual','4060','dual',2),
 gpu('tuf4060ti','ASUS','TUF Gaming','4060 Ti','tuf',3),
 gpu('tuf4070','ASUS','TUF Gaming','4070','tuf',3,{thick:1.13}),
 gpu('tuf3070','ASUS','TUF Gaming','3070','tuf30',3,{blades:11}),
 gpu('ventus3060','MSI','Ventus 2X','3060','ventus',2,{blades:14}),
 gpu('ventus3060ti','MSI','Ventus 2X','3060 Ti','ventus',2,{blades:14,thick:1.12}),
 gpu('ventus4060','MSI','Ventus 2X Black','4060','black',2,{blades:9}),
 gpu('gaming3060','Gigabyte','Gaming OC','3060','gaming',3,{blades:11}),
 gpu('ventus3090','MSI','Ventus 3X','3090','ventus',3,{blades:14,thick:1.26}),
 gpu('xs1660s','MSI','Ventus XS','1660 SUPER','xs',2,{blades:14}),
 gpu('xs1650','MSI','Ventus XS','1650','xs',2,{blades:14}),
 gpu('mech6600','MSI','Mech 2X','6600','mech',2,{blades:14}),
 gpu('mech6600xt','MSI','Mech 2X','6600 XT','mech',2,{blades:14}),
 gpu('pulse6600','Sapphire','Pulse','6600','pulse',2,{blades:9}),
 gpu('pulse6600xt','Sapphire','Pulse','6600 XT','pulse',2,{blades:9}),
 gpu('pulse7600','Sapphire','Pulse','7600','pulse',2,{blades:9}),
 ...[
  ['1200','i5-10400F','i5-10400','i5-11400F','i3-10100F'],
  ['1700','i5-12400F','i5-12400','i5-13400F','i5-14400F','i3-12100F'],
  ['AM4','5 3600','5 5600','5 5600X','7 5700X','7 5800X3D'],
  ['AM5','5 7500F','5 7600','7 7700','7 7800X3D']
 ].flatMap(([socket,...codes])=>codes.map(code=>({
   id:code.replace(/[- ]/g,'').toLowerCase(),kind:'cpu',name:(socket.startsWith('AM')?'AMD Ryzen ':'Intel Core ')+code,socket,code
 }))),
 {id:'beast',kind:'ram',name:'Kingston FURY Beast DDR4',match:/\bKF4\d{2}C\d{2}BB(?:1|K\d|1K\d)?\/\d+\b/i},
 {id:'nv3',kind:'ssd',name:'Kingston NV3 · M.2 2280',match:/\bSNV3S(?:\/)?(?:500G|1000G|2000G|4000G|1T|2T|4T)\b/i},
 {id:'a400',kind:'ssd',name:'Kingston A400 · SATA 2.5″',match:/\bSA400S37\/?(?:120|240|480|960|1920)G\b/i},
 {id:'barracuda',kind:'hdd',name:'Seagate BarraCuda · 3.5″',match:/\bST(?:1000DM010|2000DM008|4000DM004|8000DM004)\b/i},
 {id:'b550m',kind:'mb',name:'MSI B550M PRO-VDH WIFI',match:/\bB550M PRO-VDH WIFI(?: \(MS-7C95\))?$/i}
]
models.push(...variants())
const named=new Map(models.filter(m=>m.kind==='gpu').map(m=>[m.name.toUpperCase(),m]))
const amd={'731F':/^(56|57)/,'7340':/^55/,'73A5':/^6950/,'73AF':/^6900/,'73BF':/^6[89]/,'73DF':/^67/,'73EF':/^6650/,'73FF':/^6600/,'743F':/^6[45]/,'744C':/^7900/,'747E':/^7[78]/,'7480':/^7600/,'7550':/^9070/,'7590':/^9060/}
const makers={'1849':'ASRock','1043':'ASUS','1462':'MSI','1458':'Gigabyte','1569':'Palit','1DA2':'Sapphire'}
const devices={...ids,
 '1F06':'2060 SUPER','1F42':'2060 SUPER','1F47':'2060 SUPER','2882':'4060','2808':'4060',
 '2803':'4060 TI','2805':'4060 TI','2788':'4060 TI','2503':'3060','2504':'3060','2487':'3060',
 '2509':'3060','2486':'3060 TI','2489':'3060 TI','248E':'3060 TI','2484':'3070','2488':'3070',
 '248D':'3070','2786':'4070','21C4':'1660 SUPER','1F82':'1650','2204':'3090'
}
// Windows orders the subsystem device before its manufacturer. The AMD
// device 73FF is shared with XT and mobile parts, so it alone is insufficient.
const boards={'1002:73FF:50221462':'mech6600','1002:73FF:50211462':'mech6600xt',
 '1002:73FF:448E1DA2':'pulse6600xt','10DE:2204:38811462':'ventus3090'}
const series={jet:/JETSTREAM/,dual:/\bDUAL\b/,tuf:/\bTUF\b/,tuf30:/\bTUF\b/,
 black:/VENTUS 2X BLACK/,ventus:/VENTUS [23]X/,gaming:/GAMING OC/,xs:/VENTUS XS/,mech:/MECH 2X/,pulse:/PULSE/}
export function resolve(kind,{model='',facts={},vendor=''}={}){
 const text=String(model).toUpperCase().replace(/\(R\)|\(TM\)|™|®/g,'').replace(/\s+/g,' ').trim()
 const list=models.filter(x=>x.kind===kind)
 const none={item:null,options:[],source:'generic'}
 if(kind==='gpu'){
  if(/LAPTOP|MOBILE|MAX.Q|NOTEBOOK|\d{4}M\b/.test(text))return none
  const pci=/VEN_([0-9A-F]{4})&DEV_([0-9A-F]{4})(?:&SUBSYS_([0-9A-F]{4})([0-9A-F]{4}))?/.exec(String(facts['PCI ID']).toUpperCase())
  const id=pci&&boards[pci[1]+':'+pci[2]+':'+pci[3]+pci[4]]
  const board=list.find(x=>x.id===id)
  const exact=named.get(text)
  const chip=text.match(/(RTX|GTX|RX)[ -]?(\d{4})\s*(TI SUPER|TI|SUPER|XTX|XT|GRE)?\b/)
  const key=exact?exact.chip.toUpperCase():chip?[chip[2],chip[3]].filter(Boolean).join(' '):board?.chip.toUpperCase()||(pci&&devices[pci[2]])
  if(!key||board&&key!==board.chip.toUpperCase())return none
  if(pci){
   if(pci[1]==='1002'){
    if(!amd[pci[2]]?.test(key))return none
   }else if(pci[1]!=='10DE'||devices[pci[2]]!==key)return none
  }
  const brand=exact?.maker||list.find(x=>!['AMD','NVIDIA'].includes(x.maker)&&(text+' '+vendor).toUpperCase().includes(x.maker.toUpperCase()))?.maker
  const maker=makers[pci?.[4]]
  if(brand&&maker&&brand!==maker)return none
  const options=list.filter(x=>x.chip.toUpperCase()===key&&(!chip||x.prefix===chip[1])&&(!(maker||brand)||x.maker===(maker||brand)))
  if(board&&options.includes(board))return {item:board,options,source:'pci'}
  if(exact&&options.includes(exact))return {item:exact,options,source:'series'}
  const family=options.find(x=>!x.line&&series[x.housing]?.test(text))
  if(family&&(maker||brand))return {item:family,options,source:'series'}
  if(/\b(TUF|DUAL|VENTUS|STRIX|GAMING|JETSTREAM|AERO|EAGLE|WINDFORCE|PULSE|NITRO|MECH|PHOENIX|STORMX)\b/.test(text))return none
  const candidate=options.find(x=>!x.line)||options.find(x=>x.housing!=='water')
  if((brand||maker)&&candidate)return {item:candidate,options,source:'example'}
  return {...none,options}
 }
 if(kind==='cpu'){
  const code=text.match(/\bI[3579][ -]\d{4,5}[A-Z]*\b/)?.[0]?.replace(' ','-')||text.match(/RYZEN ([3579] \d{4}[A-Z0-9]*)\b/)?.[1]
  const item=list.find(x=>x.code.toUpperCase()===code)
  return item?{item,options:[],source:'model'}:none
 }
 const modules=Object.entries(facts).filter(([k])=>/^Модуль \d+$/.test(k)).map(([,v])=>v)
 const item=list.find(x=>kind==='ram'?modules.length&&modules.every(m=>x.match.test(m)):x.match.test(text))
 return item?{item,options:[],source:'series'}:none
}
