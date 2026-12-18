import assert from 'node:assert/strict'
import fs from 'node:fs'
import {selectBody} from './notebook-match.js'
const models=JSON.parse(fs.readFileSync(new URL('./laptops.json',import.meta.url)))
const pick=info=>selectBody(models,info)
for(const m of models)assert.equal(pick({maker:m.maker,model:m.name}),m)
assert.equal(pick({maker:'Lenovo',model:'20L5ABC',display:{diagonal:17}}).name,'ThinkPad T480')
assert.match(pick({maker:'ASUSTeK COMPUTER INC.',model:'X550CC',gpu:'GT 720M'}).name,/X550/)
assert.match(pick({maker:'Lenovo',family:'Legion 5 17ACH6'}).name,/Legion/)
assert.match(pick({maker:'Dell Inc.',model:'XPS 13 9310',display:{diagonal:13.4,ratio:1.6}}).name,/XPS/)
assert(pick({maker:'Unknown',model:'Laptop',display:{diagonal:14}}).size[0]<350)
assert(pick({gpu:'GeForce RTX 4070'}).features.includes('game'))
assert(models.includes(pick({})))
console.log('50 exact matches and fallback cases passed')
