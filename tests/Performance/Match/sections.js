// Read the per-trial inclusive Unity samples archived by run.ps1 -Name ...
const fs=require('fs')
const path=require('path')
const roots=process.argv.slice(2)
if (!roots.length) throw Error('node sections.js build/<lab>/results [build/<lab>/results ...]')
const rows=[]
for(const dir of roots){
  const read=file=>fs.readFileSync(path.join(dir,file),'utf8').trim().split(/\r?\n/)
  const captures=fs.readdirSync(dir).filter(file=>/^[AB]\d+-sections\.tsv$/.test(file))
  if(!captures.length)throw Error('Missing capture in '+dir)
  for(const file of captures){
    const id=file.split('-')[0]
    const names=read(id+'-sections.txt')
    const version=read(id[0]==='A'?'baseline.txt':'candidate.txt')[0]
    const report=JSON.parse(read('summary.json').join('\n'))
    const windows=report.runs.filter(run=>run.id.slice(0,-1)===id)
    if(report.errors.length || windows.length!==3 || windows.some(w=>w.total.unitsMin!==100 || w.total.unitsMax!==100))
      throw Error('Invalid capture '+file)
    const entries=read(file).slice(1).map(l=>l.split('\t').map(Number))
    for(let i=0;i<2;i++){
      const phase=i?'move':'idle'
      const frames=windows.reduce((n,w)=>n+w.phases.find(p=>p.phase===phase).frames,0)
      for(const row of entries){
        const [p,index,calls,us,peak,delta,gc]=row
        if(row.length!==7 || !names[index] || !row.every(x=>Number.isSafeInteger(x)&&x>=0) ||
            p>1 || !calls || calls<gc || us<peak)throw Error('Invalid entry '+row)
        if(p!==i)continue
        const method=names[index]
        if(!/::(lua_Get\w+Info|PackageFor|UNetStaticUpdate)$|^(Brix\.Lua\.LuaRegistry|Brix\.Game\.GameClock|Brix\.Game\.Components\.Behavior|RtsMode)::/.test(method))continue
        rows.push({version,id,phase,method,calls,frames,gc,ms:+(us/1000).toFixed(2),maxMs:+(peak/1000).toFixed(2),
          positiveKiB:+(delta/1024).toFixed(1),bytesPerCall:+(delta/Math.max(1,calls-gc)).toFixed(1)})
      }
    }
  }
}
console.table(rows)
