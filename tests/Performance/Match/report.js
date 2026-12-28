// node report.js <output.html> <lab directory> [other lab directory]
// Reuse summarize.js results. Do not copy raw player logs into the report.
const fs = require('fs')
const path = require('path')
const [out, ...labs] = process.argv.slice(2)
if (!out || !labs.length) throw Error('Specify an HTML file and at least one lab')
const read = file => fs.readFileSync(file, 'utf8').replace(/^\uFEFF/, '')
const series = new Map()
const setup = new Set()
const devices = new Set()
for (const lab of labs) {
  const dir = path.join(lab, 'results')
  const summary = JSON.parse(read(path.join(dir, 'summary.json')))
  if (summary.errors.length || summary.warnings.some(w=>!w.includes('нет пары')) ||
      summary.comparisons.map(p=>p.phase).sort().join(',')!=='idle,move') throw Error('Check the summary first')
  // A repeated capture may have no partner. Keep its three windows separate
  // rather than fabricating another baseline from the existing capture.
  for (const stem of new Set(summary.runs.map(r=>r.id.slice(0,-1)))) {
    const side=stem[0]
    const version = summary.versions[side]
    const key=version+'-'+stem
    const runs = summary.runs.filter(r => r.id.slice(0,-1)===stem)
    if (runs.length !== 3 || runs.some((r,i) => r.index !== runs[0].index+i || r.index%10 !== i))
      throw Error('Expected three consecutive windows for '+version)
    const file = path.join(lab,side,stem+'.log')
    if (series.has(key)) {
      if (JSON.stringify(series.get(key).runs) !== JSON.stringify(runs)) throw Error('Different shared samples')
      continue
    }
    const log = read(fs.existsSync(file) ? file : path.join(lab,'logs',stem+'.log'))
    const boot = log.match(/^\[Match\] boot (.+)/m)
    const marker = log.match(/^\[Match\] camera (.+?) warmup renders/m)
    const pass = log.match(/^\[Match\] PASS frames (\d+)/m)
    const crash = log.indexOf('Crash!!!')
    if (!boot || !marker || !pass || log.includes('[Match] FAIL') || (crash>=0 && crash<pass.index) ||
        +pass[1] !== runs.reduce((n,r) => n+r.total.frames,0)) throw Error('Incomplete log '+version)
    setup.add(marker[1])
    devices.add(boot[1].trim())
    const phases = {}
    for (const p of summary.comparisons) {
      const windows = []
      const lines = [...log.matchAll(/\[Match\] (idle|move) frames (\d+) renders (\d+) moved (\d+) units (\d+) fog (\d+).*updateToRenderMs=([\d.]+)/g)]
        .filter(m => m[1] === p.phase)
      for (let i=0;i<runs.length;++i) {
        const run = runs[i], stats = run.phases.find(r => r.phase===p.phase), line = lines[i]
        if (!line || stats.frames !== +line[2] || line[2] !== line[3] || +line[5]!==100 ||
            +line[6]!==101 || stats.seconds<10 || stats.seconds>11) throw Error('Check camera or window '+run.id)
        const values = read(path.join(dir, run.file)).trim().split(/\r?\n/).slice(1)
          .map(l => l.split(',')).filter(s => s[0]===p.phase).map(s => +s[2])
        if (values.length!==stats.frames || !values.every(v=>Number.isFinite(v) && v>0) ||
            Math.abs(values.reduce((a,b)=>a+b)/1000-stats.seconds)>1e-6) throw Error('Stale summary '+run.id)
        windows.push({...stats, moved:+line[4], work:+line[7], values})
      }
      const stats = {}
      for (const field of ['fps','medianMs','p95Ms','p99Ms']) {
        stats[field]=windows.map(w=>w[field]).sort((a,b)=>a-b)[1]
      }
      phases[p.phase] = {stats, windows}
    }
    series.set(key,{version, stem, runs, phases, crash:crash>=0})
  }
}
if (setup.size !== 1 || devices.size !== 1) throw Error('Player settings differ across trials')
const settings = [...setup][0].match(/screen (\d+)x(\d+) quality (\d+) fpsLimit (-1|60) vSync 0 timeScale 1/)
if (!settings) throw Error('Check resolution, clock and FPS cap')
const capped=settings[4]==='60'
const platform = [...devices][0]+' · '+settings[1]+' × '+settings[2]+' · VSync выкл.'+(capped?' · Предел 60 FPS':'')
const payload = [...series.values()].sort((a,b) => a.version.localeCompare(b.version)||a.stem.localeCompare(b.stem))
if(capped!==payload.some(s=>s.version==='1.2.8'))throw Error('Incorrect FPS limit for version')
for(const name of new Set(payload.map(s=>s.version))) {
  const duplicates=payload.filter(s=>s.version===name)
  if(duplicates.length>1)duplicates.forEach((s,i)=>s.version+=' · '+(i+1))
}
const html = read(path.join(__dirname,'report.html'))
  .replace('/*STAGE*/',capped?'08':'07')
  .replace('/*MATCH_DATA*/',()=>JSON.stringify(payload).replace(/</g,'\\u003c'))
  .replace('/*PLATFORM*/',()=>JSON.stringify(platform).replace(/</g,'\\u003c'))
fs.writeFileSync(out,html,'utf8')
console.log([...setup][0])
for (const s of payload) {
  console.log(s.version,s.crash?'crash after PASS':'no crash in log')
  for(const [name,p] of Object.entries(s.phases)) console.log(name, p.stats.fps.toFixed(2), 'moved',p.windows.map(w=>w.moved),'Update->postRender',p.windows.map(w=>w.work))
}
