import {test} from 'node:test'
import assert from 'node:assert/strict'
import * as T from 'three'
import {models} from './catalog.js'
import {assembly} from './parts.js'
import {design} from './signature.js'

const ids=['jet2060s','dual4060','tuf4060ti','tuf4070','ventus3060','ventus4060','pulse6600']
test('Board designs apply to matching variants only',()=>{
  const keys=models.filter(m=>design(m))
  assert.deepEqual(new Set(keys.map(design)),new Set(ids))
  for(const key of ids)assert.ok(keys.some(m=>m.id!==key&&design(m)===key))
  for(const m of models.filter(m=>m.snow||m.line?.includes('EVO')||m.line?.includes('LITE')))assert.ok(!design(m),m.name)
})
test('Front shell clears each spinning blade path',()=>{
  for(const id of ids){
    const profile=models.find(m=>m.id===id)
    const {parts:[body,...fans],labels}=assembly('gpu',null,profile)
    assert.equal(fans.length,profile.count)
    assert.ok(labels.some(l=>l.face==='rear'))
    assert.ok(labels.some(l=>l.face==='top'))
    const mesh=new T.Mesh(body.geometry,new T.MeshBasicMaterial({side:T.DoubleSide}))
    const ray=new T.Raycaster()
    for(const {geometry,origin} of fans){
      geometry.computeBoundingBox()
      const [x,y,z]=origin
      const r=geometry.boundingBox.max.x
      // Only test the volume above the impeller. Fins below it are intentional.
      ray.far=3-z
      for(let j=0;j<24;j++){
        const a=j*Math.PI/12
        ray.set(new T.Vector3(x+.88*r*Math.cos(a),y+.88*r*Math.sin(a),3),new T.Vector3(0,0,-1))
        assert.ok(!ray.intersectObject(mesh).length,id+' fan at '+x+' sample '+j)
      }
      geometry.dispose()
    }
    mesh.geometry.dispose()
    mesh.material.dispose()
  }
})
