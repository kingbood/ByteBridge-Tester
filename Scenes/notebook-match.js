const clean=s=>String(s||'').toLowerCase().replace(/[^a-z0-9]/g,'')
const series=['ideapadgaming','paviliongaming','aspire5','aspire3','thinkpadx1','thinkpadt','thinkpad','legion','ideapad','loq','tuf','rog','zephyrus','strix','vivobook','zenbook','aspire','nitro','predator','elitebook','pavilion','victus','omen','inspiron','xps','katana','gf63','modern','matebook']
const gaming=/gaming|legion|loq|tuf|rog|zephyrus|strix|nitro|predator|victus|omen|katana|gf6|geforce(?:rtx|gtx)|radeonrx/
const slim=/zenbook|swift|xps|carbon|matebook|elitebook|ultrabook|spectre|yoga|gram|bookpro/
const sizeFromName=s=>{
 const n=s.match(/(?:^|[^0-9])(13|14|15|16|17)(?:[.,]([0-9]))?(?![0-9])/)
 return n?Number(n[1]+'.'+(n[2]||({13:3,15:6,17:3}[n[1]]||0))):null
}
export function selectBody(models,{maker,model,family,display={},gpu}={}){
 const vendor=clean(maker),codes=[clean(model),clean(family)]
 const same=p=>vendor.includes(p.maker)||p.maker==='hp'&&vendor.includes('hewlettpackard')||p.maker==='msi'&&vendor.includes('microstar')
 const matches=models.filter(p=>same(p)&&codes.some(c=>c===clean(p.name)||c===p.maker+clean(p.name)||p.aliases.some(a=>p.maker==='lenovo'?c.startsWith(a):c.includes(a))))
 if(matches.length===1)return matches[0]
 const name=codes.join(' '),known=series.filter(s=>name.includes(s))
 const diagonal=display?.diagonal||sizeFromName([model,family].join(' '))
 const ratio=display?.ratio
 const game=gaming.test(name+' '+clean(gpu)),thin=!game&&slim.test(name)
 // Physical panel size is more useful than desktop resolution or Windows scaling.
 const ideal=diagonal|| (thin?14:15.6)
 const width=ideal*25.4*Math.cos(Math.atan(1/(ratio||1.77)))
 let winner,best=-Infinity
 for(const p of models){
  const n=clean(p.name),flags=p.features,[w,d,h]=p.size
  const aspect=flags.includes('tall')?1.6:16/9
  const panel=(w-2*p.shape[4])*Math.hypot(1,1/aspect)/25.4
  const familyMatch=known.some(s=>n.includes(s))
  let score=(same(p)?42:0)+(familyMatch?36:0)
  score-=Math.abs(panel-ideal)*(diagonal?11:4)+Math.abs(w-width-19)/6
  if(ratio)score-=Math.abs(ratio-aspect)*45+Math.abs(d-width/ratio-38)/6
  if(game!==flags.includes('game'))score-=game?32:22
  if(thin)score-=Math.max(0,h-16)*2
  if(diagonal&&flags.includes('num')!==(diagonal>=15.3))score-=6
  const tokens=p.name.toLowerCase().split(/[^a-z0-9]+/)
  for(const t of tokens.filter(t=>t.length>=4&&/[0-9]/.test(t))){
   if(name.includes(t))score+=20
   else if(name.includes(t.slice(0,3)))score+=10
  }
  if(score>best){best=score;winner=p}
 }
 return winner||models[0]
}
