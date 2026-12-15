import rows from './gpu-index.json' with {type:'json'}
// Catalog dimensions and colourways inform the procedural casing. Never
// derive test limits, memory sizes or report fields from this table.
export function variants(){
 const used=new Set()
 return rows.map(([maker,chip,line,gb,mm,paint,boost,lhr])=>{
  const prefix=parseInt(chip,10)>=5500?'RX':'RTX'
  const has=re=>re.test(line.toUpperCase())
  const nameParts=[maker,prefix,chip,line,gb+' GB',lhr?'LHR':''].filter(Boolean)
  const base=nameParts.join(' ')
  let name=base
  for(const suffix of [paint,mm&&mm+' mm',boost&&boost+' MHz']){
   if(!used.has(name))break
   if(suffix)name+=' · '+suffix
  }
  used.add(name)
  const id=name.toLowerCase().replace(/[^a-z0-9]+/g,'-').replace(/-$/,'')
  const housing=maker==='NVIDIA'?'founders':has(/LIQUID|WATER|HYDRO|SEA HAWK|AQUA/)?'water':
   has(/TURBO|BLOWER|AERO 8G|AERO 11G/)||maker==='AMD'&&chip==='5700 XT'?'blower':
   has(/TUF/)?'tuf':has(/STRIX/)?'strix':has(/ASTRAL/)?'astral':
   has(/GAMEROCK/)?'rock':has(/JETSTREAM/)?'jet':has(/VENTUS/)?'ventus':
   has(/PULSE/)?'pulse':has(/NITRO/)?'nitro':has(/MECH/)?'mech':
   has(/DUAL/)&&maker==='ASUS'?'dual':has(/STEEL LEGEND/)?'legend':
   has(/CHALLENGER/)?'challenger':has(/AORUS/)?'aorus':maker.toLowerCase()
  let count=has(/STORMX|PHOENIX|ITX|AERO ITX|SOLO/ )||housing==='blower'||mm&&mm<184?1:
   has(/2X|DUAL|TWIN|CHALLENGER D/)?2:has(/3X|TRIO|INFINITY 3|TRIPLE|EX GAMER|ASTRAL|GAMEROCK/)?3:mm>=282?3:2
  if(housing==='founders')count=2
  if(housing==='jet'&&chip.startsWith('2'))count=2
  if(housing==='water')count=has(/WATERFORCE WB|AQUA|HYDRO/)?0:1
  if(maker==='AMD'&&housing!=='blower')count=/^(67[05]0 XT|6700|7800 XT|7600)$/.test(chip)?2:3
  if(housing==='challenger'&&chip==='6600')count=2
  if(housing==='astral')count=3 // fourth rear fan is on the other face
  const snow=/White|Snow|Ice|PURE|Steel Legend/i.test(line+' '+paint)
  return {id,name,kind:'gpu',maker,chip,line,prefix,gb,mm,paint,boost,housing,count,snow,
   blades:housing==='blower'?38:maker==='MSI'&&chip.startsWith('3')?14:maker==='Palit'||maker==='Sapphire'?9:11,
   thick:mm>=324?1.32:mm>=295?1.12:mm<218?.76:1}
 })
}
