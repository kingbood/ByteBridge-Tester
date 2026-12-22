'use strict'
// Test the same presenter as the Windows WebView without opening any drives.
const test=require('node:test')
const assert=require('node:assert/strict')
const path=require('node:path')
const {readFileSync}=require('node:fs')
const {runInNewContext}=require('node:vm')
const js=readFileSync(path.join(__dirname,'../Tester/ui/passport.js'),'utf8')
const view=runInNewContext(js+'\nPassportView',{crypto:require('node:crypto')})
const data={model:'Fixture',plan:{kind:'ssd',level:1},state:'completed',errors:0,elapsed:300,severity:'warning',samples:[{temp:28},{temp:32},{temp:29}],
 missing:['Проверка записи SSD не входит в этот уровень','Проверка всей поверхности и всех повреждённых секторов'],
 results:{readErrors:0,readOps:1024,readUniqueMiB:1024,readCoveragePct:1.034511,ataLifeRemainingPct:92,ataKingstonE7:1,smartBinding:2,disk4kIOPS:1105,disk4kP99Ms:1.5},
 facts:{SMART:'Good'}}
const values=(report,receipt)=>Object.fromEntries(view.data(report,'Test',receipt).fields)
test('Basic separates scope, coverage, SMART estimate and missing counters',()=>{
 const p=values(data)
 assert.equal(p['Весь диапазон'],'Не проверен')
 assert.equal(p['Покрытие диска'],'1,034511%')
 assert.equal(p['Остаток по SMART E7'],'92%')
 assert.equal(p['Ошибки носителя'],'Нет данных')
 assert.equal(p['Пик температуры'],'32 °C')
 assert.equal(p['Запись'],'Не проверена')
 assert(view.scopeOnly(data))
 assert(!view.scopeOnly({...data,missing:['Серийный номер накопителя']}))
 assert(!view.scopeOnly({...data,results:{...data.results,slowReads:1}}))
 assert.match(view.data(data,'Test').note,/участках/)
})
test('HDD and isolated test never acquire an SSD estimate or sale badge',()=>{
 const disk={...data,state:'diagnostic',plan:{kind:'hdd',localTask:'surface'},results:{...data.results,extendedComplete:1,readCoveragePct:100}}
 const p=values(disk,'ignored')
 assert.equal(p['Весь диапазон'],'Прочитан')
 assert.equal(p['Нестабильные секторы'],'Нет данных')
 assert.equal(p['Остаток по SMART E7'],undefined)
 assert.equal(view.data(disk,'Test','ignored').verified,false)
})
test('Catalogue evidence in signed passports must come from the server',()=>{
 const gpu={...data,plan:{kind:'gpu',level:1},results:{vbiosReferenceMatch:1},facts:{VBIOS:'1.0'},missing:[],severity:'ok'}
 assert.equal(values(gpu)['VBIOS · образ'],'Подлинность не подтверждена')
 assert.equal(values(gpu,'old')['VBIOS · образ'],'Подлинность не подтверждена')
 const signed=vbios=>values({...gpu,passportFace:{vbios,sessionBound:true}},'receipt')
 assert.equal(signed('unknown')['VBIOS · образ'],'Подлинность не подтверждена')
 assert.equal(signed('different')['Возможная причина'],'Обновление прошивки')
 assert.equal(signed('match')['VBIOS · образ'],'Совпадает с эталоном')
 assert.equal(signed('match')['Сверка с первым замером'],'Подтверждена')
})
