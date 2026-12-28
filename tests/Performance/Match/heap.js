// Compare managed snapshots and Windows process samples separately.
const fs = require('fs')
const path = require('path')
const assert = require('assert/strict')
const dir = process.argv[2]
const read = file => fs.readFileSync(path.join(dir, file), 'utf8').trim()
assert.equal(read('baseline.txt'), '1.2.8')
const mode = read('heap.txt')
assert.ok(['heap', 'inventory'].includes(mode))
const ids = fs.readdirSync(dir).filter(f => /^[AB]\d+-process\.csv$/.test(f)).map(f => f.split('-')[0])
assert.ok(ids.length, 'No process samples')
const mib = x => Math.round(x / 1048576 * 10) / 10
const median = xs => {
  const sorted = xs.slice().sort((a,b) => a-b)
  assert.ok(sorted.length)
  return (sorted[(sorted.length-1)>>1] + sorted[sorted.length>>1]) / 2
}
const result = []
for (const id of ids) {
  const log = read('../logs/' + id + '.log')
  const recording = log.slice(log.indexOf('[Match] ready'), log.indexOf('[Match] exit'))
  assert.match(recording, /screen 1280x720 .*fpsLimit 60 vSync 0 timeScale 1 fog 101\/101/)
  assert.match(recording, /\[Match\] PASS frames/)
  assert.doesNotMatch(recording, /Crash!!!|Exception|\[Match\] FAIL/)
  for (const phase of ['idle','move']) {
    const windows = [...recording.matchAll(new RegExp('\\[Match\\] '+phase+' frames (\\d+) renders (\\d+) moved (\\d+) units 100 fog 101', 'g'))]
    assert.equal(windows.length, 3)
    for (const [,frames,renders,moved] of windows) {
      assert.equal(frames,renders)
      if (phase === 'move') assert.ok(+moved > 0)
    }
  }
  const snapshots = [...log.matchAll(/\[Match\] heap (\w+) scene (\w+) workers (\d+) before (\d+) after (\d+) gcMs (\d+)/g)]
  assert.deepEqual(snapshots.map(m=>m.slice(1,4)), [
    ['menu','SceneMenu','0'],['loaded','ScenePrincipale','100'],
    ['played','ScenePrincipale','100'],['returned','SceneMenu','0']
  ])
  const row = {id, version:id.startsWith('A')?'1.2.8':'1.2.9'}
  for (const [,stage,,,before,after,ms] of snapshots) {
    row[stage] = mib(+after)
    row[stage+'Before'] = mib(+before)
    row[stage+'GCms'] = +ms
  }
  // The initial pair predates the cache counters. Leave their columns empty.
  const cache = recording.match(/\[Match\] batches (\d+) readable (\d+) vertices (\d+) indices (\d+)/)
  const index = [...recording.matchAll(/\[Match\] index (loaded|returned) registered (\d+) alive (True|False)/g)]
  row.batches = row.readable = row.vertices = row.indices = ''
  row.nodes = row.remainingNodes = row.indexAlive = ''
  if (cache || index.length) {
    assert.ok(cache && index.length === 2)
    ;[,row.batches,row.readable,row.vertices,row.indices] = cache.map(Number)
    assert.ok(row.batches > 0 && row.vertices > 0 && row.indices > 0)
    assert.equal(row.readable, id.startsWith('A') ? row.batches : 0)
    row.nodes = +index[0][2]
    row.remainingNodes = +index[1][2]
    row.indexAlive = index[1][3] === 'True'
    assert.ok(row.nodes > 0 && index[0][3] === 'True')
    if (id.startsWith('B')) assert.equal(row.remainingNodes,0)
  }
  const samples = read(id+'-process.csv').split(/\r?\n/).map(line => line.split(',').map(Number))
  assert.ok(samples.length > 120 && samples.every(([time,p,r])=>time>0 && p>0 && r>0))
  const end = samples[samples.length-1][0]
  // The probe spends 20 seconds leaving the match, after six 10 s windows.
  // Avoid the transitions and don't use the very last samples from teardown.
  for (const [name,col] of [['Private',1],['Resident',2]]) {
    const match = samples.filter(([time])=>end-time>=32000 && end-time<=70000)
    row['match'+name] = mib(median(match.map(s=>s[col])))
    row['peak'+name] = mib(Math.max(...samples.map(s=>s[col])))
  }
  row.crashAfterExit = log.slice(log.indexOf('[Match] exit')).includes('Crash!!!')
  result.push(row)
}
const keys = Object.keys(result[0])
fs.writeFileSync(path.join(dir,'heap.csv'), [keys.join(','),...result.map(row=>keys.map(k=>row[k]).join(','))].join('\n')+'\n')
console.log(mode, 'MiB, managed after GC and process samples')
console.table(result, ['version','menu','loaded','played','returned','matchPrivate','matchResident','peakPrivate','peakResident','crashAfterExit'])
