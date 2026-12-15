import test from 'node:test'
import assert from 'node:assert/strict'
import {models,resolve} from './catalog.js'
import {assembly} from './parts.js'
const card=(model,pci)=>resolve('gpu',{model,facts:{'PCI ID':pci}})
test('model names, SKUs and independent drawings',()=>{
 assert.equal(new Set(models.map(m=>m.id)).size,models.length)
 for(const m of models){
  if(['cpu','gpu'].includes(m.kind))assert.equal(resolve(m.kind,{model:m.name}).item?.id,m.id,m.name)
 }
})
test('GPU device, vendor and product series are separate signals',()=>{
 assert.equal(card('NVIDIA GeForce RTX 2060 SUPER','VEN_10DE&DEV_1F06&SUBSYS_00001569').source,'example')
 assert.equal(card('NVIDIA GeForce RTX 2060 SUPER').item,null)
 assert.equal(card('Palit RTX 2060 SUPER Dual').item,null)
 assert.equal(card('Palit RTX 2060 SUPER JetStream').item.id,'jet2060s')
 assert.equal(card('ASUS TUF Gaming RTX 4060').item,null)
 assert.equal(card('ASUS TUF Gaming RTX 4060 Ti').item.id,'tuf4060ti')
 assert.equal(card('ASUS TUF Gaming RTX 4060 Ti','VEN_10DE&DEV_2882&SUBSYS_00001043').item,null)
 assert.equal(card('RTX 4060 Laptop GPU','VEN_10DE&DEV_28A0&SUBSYS_00001043').item,null)
 assert.equal(card('NVIDIA GeForce RTX 4060','VEN_10DE&DEV_2882&SUBSYS_00001043').source,'example')
 assert.equal(card('GeForce RTX 3090','VEN_10DE&DEV_2204&SUBSYS_38811462').source,'pci')
 assert.equal(card('AMD Radeon RX 6600','VEN_1002&DEV_73FF&SUBSYS_50221462').item.id,'mech6600')
 assert.equal(card('AMD Radeon RX 6600 XT','VEN_1002&DEV_73FF&SUBSYS_50221462').item,null)
 assert.equal(card('Radeon RX 6600M','VEN_1002&DEV_73FF&SUBSYS_50221462').item,null)
 assert.equal(card('AMD Radeon Graphics','VEN_1002&DEV_73FF').item,null)
 assert.equal(card('NVIDIA GeForce GT 720M').item,null)
})
test('CPU suffixes, storage SKU, SMBIOS and mixed RAM',()=>{
 assert.equal(resolve('cpu',{model:'Intel(R) Core(TM) i5-10400F CPU @ 2.90GHz'}).item.id,'i510400f')
 assert.equal(resolve('cpu',{model:'Intel(R) Core(TM) i5-10400T'}).item,null)
 assert.equal(resolve('cpu',{model:'AMD Ryzen 5 5600G with Radeon Graphics'}).item,null)
 assert.equal(resolve('cpu',{model:'AMD Ryzen 7 7800X3D 8-Core Processor'}).item.id,'77800x3d')
 assert.equal(resolve('ssd',{model:'KINGSTON SNV3S1000G'}).item.id,'nv3')
 assert.equal(resolve('ssd',{model:'KINGSTON SA400S37480G'}).item.id,'a400')
 assert.equal(resolve('ssd',{model:'KINGSTON SNV3SM3/1T0'}).item,null)
 assert.equal(resolve('hdd',{model:'ST2000DM008-2FR102'}).item.id,'barracuda')
 assert.equal(resolve('mb',{model:'B550M PRO-VDH WIFI (MS-7C95)'}).item.id,'b550m')
 const facts={'Модуль 1':'Kingston KF432C16BB/16 · DDR4 · 16384 МиБ'}
 assert.equal(resolve('ram',{facts}).item.id,'beast')
 facts['Модуль 2']='Unknown DIMM'
 assert.equal(resolve('ram',{facts}).item,null)
})
test('all profile geometries and rotors are finite',()=>{
 for(const item of models){
  const built=assembly(item.kind,null,item)
  assert.equal(built.parts.length,1+(item.count||0)+(item.housing==='astral'?1:0))
  assert.ok(built.labels.length)
  for(const {geometry} of built.parts){
   geometry.computeBoundingSphere()
   assert.ok(geometry.boundingSphere.radius>0&&geometry.boundingSphere.radius<6)
   geometry.dispose()
  }
 }
})
