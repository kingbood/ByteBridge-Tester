const assert=require('node:assert/strict')
const fs=require('node:fs'),path=require('node:path')
require('../Tester/ui/recovery.js')
const {resolve,entries}=globalThis.BBRecovery
assert.equal(new Set(entries.map(e=>e.id)).size,entries.length)
for(const entry of entries)assert.equal(entry.steps.length,3)
let checked=0
for(const folder of ['Core','Tester']){
 const dir=path.join(__dirname,'..',folder)
 for(const name of fs.readdirSync(dir).filter(n=>n.endsWith('.cs'))){
   const code=fs.readFileSync(path.join(dir,name),'utf8')
   for(const [,reason] of code.matchAll(/new Stop\([^;"\n]*"([^"]+)"/g)){
     if(!/[а-я]/i.test(reason))continue
     assert.notEqual(resolve({reason}).id,'unknown',reason)
     checked++
   }
 }
}
assert(checked>65)
for(const [reason,id] of [
 ['Некорректная подготовка к совместному запуску.','group-start'],
 ['Не удалось согласовать время старта группы.','group-start'],
 ['Процесс не успел к общему старту группы.','group-start'],
 ['Проба охлаждения · Недостаточный запас по температуре. Процессор · 53 °C.','coolingStart'],
 ['Достигнут температурный предел. Порог основного датчика 80 °C.','heat'],
 ['Нет свежей температуры.','sensor'],['Недостаточно свободной видеопамяти.','vram-space'],
 ['Недостаточно свободной памяти.','ram-space'],['Лимит 60 минут.','disk-time'],
 ['ОЗУ · Найдены несовпадения данных.','ram-data'],['VRAM · Найдены несовпадения данных.','vram-data'],
 ['Direct3D 11 · Найдены несовпадения данных.','frames'],['Неизвестный сбой','unknown']
])assert.equal(resolve({reason,errors:reason.includes('несовпадения')?1:0}).id,id,reason)
console.log(checked,'stop messages,',entries.length,'guides')
