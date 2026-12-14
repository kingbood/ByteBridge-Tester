// Apply to a local checkout, never publish or replace the home page.
import {readFileSync,writeFileSync,mkdirSync,copyFileSync,existsSync,constants} from 'node:fs'
import {resolve,join} from 'node:path'
if(!process.argv[2])throw Error('node Adapter/apply.mjs PATH_TO_BYTEBRIDGE')
const root=resolve(process.argv[2]),page=join(root,'app/details.jsx')
const marker='{p.cat === "gpu" && mine && <TestConnection id={p.id} purpose="sale" db={db} update={update} busy={busy} toast={toast} />}'
const orig=readFileSync(page,'utf8')
if(!orig.includes(marker)||orig.includes('TesterConnect'))throw Error('Ожидается исходная версия app/details.jsx. Примените изменения вручную для другой версии.')
const files=[['Connect.jsx','app/TesterConnect.jsx'],['route.js','app/api/tester/route.js'],['proxy.js','app/api/tester/proxy.js']]
for(const [,file] of files)if(existsSync(join(root,file)))throw Error('Файл уже существует: '+file)
const patched='import { Connect as TesterConnect, testerTypes } from "./TesterConnect";\n'+orig.replace(marker,'{mine && testerTypes.includes(p.cat) && <TesterConnect key={p.id} lot={p} />}').replace('PassportLink, TestConnection, ReportFacts','PassportLink, ReportFacts')
mkdirSync(join(root,'app/api/tester'),{recursive:true})
for(const [name,file] of files)copyFileSync(new URL('./site/'+name,import.meta.url),join(root,file),constants.COPYFILE_EXCL)
writeFileSync(page,patched)
console.log("Кнопка добавлена в черновик продавца. Публикация не выполнялась.")
