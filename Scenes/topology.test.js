import {test} from 'node:test'
import assert from 'node:assert/strict'
import generic from './vane.json' with {type:'json'}
import family from './impellers.json' with {type:'json'}
import trim from './detailing.json' with {type:'json'}
import {assembly} from './parts.js'
import {models} from './catalog.js'

function continuousFace(name,vertices,faces,front=1){
  assert.ok(vertices.every(Number.isFinite)&&vertices.length%3===0)
  assert.ok(faces.every(i=>Number.isInteger(i)&&i>=0&&i*3<vertices.length))
  assert.equal(faces.length%3,0)
  const used=new Set(faces)
  assert.equal(used.size,vertices.length/3)
  const edges=new Map()
  for(let f=0;f<faces.length;f+=3){
    const t=faces.slice(f,f+3)
    const [a,b,c]=t.map(i=>vertices.slice(3*i,3*i+3))
    const z=(b[0]-a[0])*(c[1]-a[1])-(c[0]-a[0])*(b[1]-a[1])
    assert.ok(z*front>0,name+' inverted or degenerate face '+f/3)
    for(let i=0;i<3;i++){
      const u=t[i],v=t[(i+1)%3]
      assert.ok(!edges.has(u+'/'+v),name+' duplicate edge')
      edges.set(u+'/'+v,true)
    }
  }
  let boundary=0
  for(const key of edges.keys())if(!edges.has(key.split('/').reverse().join('/')))boundary++
  return boundary
}
test('Blades have a single perimeter, no flipped faces and no dangling vertices',()=>{
  for(const key of ['swept9','swept11','swept14'])
    assert.equal(continuousFace(key,generic[key],generic.faces),22)
  for(const [key,shape] of Object.entries(family.blades)){
    assert.equal(continuousFace(key,shape,family.faces),20)
    assert.equal(continuousFace(key,shape,family.reverseFaces,-1),20)
  }
  assert.equal(continuousFace('etching',trim.etching.positions,trim.etching.faces),64)
})
test('Keep geometry budgets independent of the selected display resolution',()=>{
  for(const [name,max] of [['generic',18000],['tuf4070',30000],['77800x3d',6500],['b550m',6500]]){
    const profile=models.find(m=>m.id===name)
    if(name!=='generic')assert.ok(profile)
    const model=assembly(profile?.kind||'gpu',null,profile)
    let triangles=0
    for(const {geometry} of model.parts){
      triangles+=(geometry.index?.count||geometry.attributes.position.count)/3
      geometry.dispose()
    }
    assert.ok(triangles>0&&triangles<=max,name+' triangle count '+triangles)
  }
})
