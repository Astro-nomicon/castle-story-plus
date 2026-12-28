// node cycles.js <lab> [baseline-id] [candidate-id]
const fs = require('fs')
const path = require('path')
const assert = require('assert/strict')
const [lab,base='A1',test='B1'] = process.argv.slice(2)
const read = file=>fs.readFileSync(path.join(lab,file),'utf8').trim()
assert.equal(read('results/baseline.txt'),'1.2.9')
assert.match(base,/^A\d+$/)
assert.match(test,/^B\d+$/)
const mib = n => +(n/1048576).toFixed(1)
function trial(id){
  const log = read('logs/'+id+'.log')
  assert.match(log,/\[Cycle\] PASS/)
  assert.doesNotMatch(log,/\[Cycle\] FAIL/)
  const lines=log.split(/\r?\n/).filter(s=>s.startsWith('[Cycle] '))
  if(id===test){
    assert.doesNotMatch(log,/NetworkLobbyPlayer\.OnSceneLoaded|InvalidProgramException|MissingMethodException|MethodAccessException/)
    assert.deepEqual(lines.filter(x=>x.startsWith('[Cycle] stale lobby callbacks ')),
      Array(3).fill('[Cycle] stale lobby callbacks 0'))
    assert.deepEqual(lines.filter(x=>x.startsWith('[Cycle] retired server objects ')),
      Array(3).fill('[Cycle] retired server objects 0'))
  }
  const names=lines.filter(x=>x.startsWith('[Cycle] start ')).map(x=>x.split(' ')[3].split('_')[0])
  assert.deepEqual(names,['PlateauMont-Royal','Colibri','PlateauMont-Royal'])
  const index=lines.filter(x=>x.startsWith('[Cycle] index ')).map(x=>Number(x.split(' ')[4]))
  assert.ok(index.length===3 && index.every(n=>n>0))
  const samples=read('results/'+id+'-process.csv').split(/\r?\n/).map(x=>x.split(',').map(Number))
  assert.ok(samples.length>150 && samples.every(([time,privateBytes,rss])=>time>0 && privateBytes>0 && rss>0))
  const rows=[]
  for(const s of lines.filter(x=>x.includes(' snapshot '))){
    const [, ,n,stage,scene,...items]=s.split(' ')
    const at=k=>{const i=items.indexOf(k);assert.notEqual(i,-1);return items[i+1]}
    const menu=scene==='SceneMenu'
    assert.equal(scene,['initial','returned','settled'].includes(stage)?'SceneMenu':'ScenePrincipale')
    assert.equal(+at('workers'),menu?0:100)
    const flags=[...s.matchAll(/map(\d+) ([01]{8}) (\d+)/g)]
    assert.equal(flags.length,stage==='initial'?0:+n)
    if(!menu){
      assert.equal(flags.at(-1)[2],'11111111')
      assert.equal(+flags.at(-1)[3],100)
    }
    const old=menu?flags:flags.slice(0,-1)
    const row={id,map:+n,name:names[n-1],stage,orders:+at('orders'),nodes:stage==='initial'?0:index[n-1],
      beforeMiB:mib(+at('before')),afterMiB:mib(+at('after')),
      locators:+at('locators'),dead:+at('dead'),iterator:+at('iterator'),current:at('current')==='True',
      oldIndexes:old.filter(m=>m[2][3]==='1').length,oldWorkers:old.reduce((x,m)=>x+Number(m[3]),0),
      oldNodeSamples:old.filter(m=>m[2][4]==='1').length,oldCameras:old.filter(m=>m[2][7]==='1').length,
      meshes:+at('meshes'),materials:+at('materials'),objects:+at('objects')}
    rows.push(row)
  }
  assert.deepEqual(rows.map(r=>r.map+' '+r.stage),[
    '1 initial','1 loaded','1 played','1 returned','1 settled',
    '2 loaded','2 played','2 returned','2 settled',
    '3 loaded','3 moving','3 moving','3 played','3 returned','3 settled'])
  assert.deepEqual(rows.filter(r=>['played','moving'].includes(r.stage)).map(r=>r.orders),[4,4,10,20,30])
  const peak=col=>mib(Math.max(...samples.map(s=>s[col])))
  console.log(id, 'peak private',peak(1),'peak working set',peak(2),'MiB. Crash after capture',log.slice(log.indexOf('[Cycle] PASS')).includes('Crash!!!'))
  return rows
}
const a=trial(base),b=trial(test)
assert.deepEqual(a.map(r=>r.nodes),b.map(r=>r.nodes))
const rows=[...a,...b], keys=Object.keys(rows[0])
fs.writeFileSync(path.join(lab,'results','cycles.csv'),[keys.join(','),...rows.map(r=>keys.map(k=>r[k]).join(','))].join('\n')+'\n')
for(const r of rows.filter(r=>['loaded','played','settled'].includes(r.stage)))
  console.log(r.id,r.map,r.stage,r.afterMiB,'MiB, dead',r.dead,'old indexes',r.oldIndexes,'old workers',r.oldWorkers)
for(const r of b){
  assert.equal(r.dead,0,'Destroyed locator owners in '+r.stage)
  if(['loaded','moving','played'].includes(r.stage)){
    assert.ok(!r.iterator || (r.current && r.iterator===r.nodes),'Stale map iterator')
  }else assert.equal(r.iterator,0,'Iterator retained in menu')
}
const played=b.find(r=>r.map===3 && r.stage==='played')
assert.ok(played.oldIndexes<a.find(r=>r.map===3 && r.stage==='played').oldIndexes,
  'No improvement in retained navigation indexes')
assert.ok(played.oldWorkers<a.find(r=>r.map===3 && r.stage==='played').oldWorkers,
  'No improvement in retained worker wrappers')
