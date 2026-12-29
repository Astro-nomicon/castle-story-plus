// node memory.js <lab/results>. Count IL sites independently from potential
// allocations inside API calls. Returning an array or string need not allocate.
const fs = require('fs')
const path = require('path')
const dir = process.argv[2]
const read = file=>fs.readFileSync(path.join(dir,file),'utf8').replace(/^\uFEFF/,'').trimEnd().split(/\r?\n/)
const trials = fs.readdirSync(dir).filter(n=>/^[AB]\d+-memory.tsv$/.test(n)).map(n=>n.split('-')[0]).sort()
if (!trials.length) throw Error('No memory samples')
const result = []
const versions = fs.existsSync(path.join(dir,'candidate.txt'))
    ? {A:read('baseline.txt')[0],B:read('candidate.txt')[0]} : {A:'1.2.7',B:'1.2.8'}
const setups=new Set()
const fixed = n=>n.toFixed(2)
for(const id of trials) {
    const archive=path.join(dir,'..','logs',id+'.log')
    const log=fs.readFileSync(fs.existsSync(archive)?archive:path.join(dir,'..',id[0],id+'.log'),'utf8')
    const pass=log.match(/^\[Match\] PASS frames (\d+)/m)
    const camera=log.match(/^\[Match\] camera (.+?) warmup renders/m)
    const crash=log.indexOf('Crash!!!')
    if(!pass || !camera || log.includes('[Match] FAIL') || (crash>=0 && crash<pass.index) ||
       /Exception|InvalidProgram|disposed multiple times/.test(log.slice(camera.index,pass.index)))throw Error('Invalid capture '+id)
    setups.add(camera[1])
    if(setups.size!==1)throw Error('Scene settings changed')
    const sites = new Map(read(id+'-sites.tsv').map(row=>{
        const [index,dll,method,offset,kind,type]=row.split('\t')
        return [index,{dll,method,kind,type}]
    }))
    const samples = Array.from({length:6},()=>({hits:{array:0,box:0,new:0,call:0},frames:0,seconds:0,collections:0,ms:[],long:0,slowGC:0}))
    const groups = [{},{}]
    for(let i=0;i<3;i++) {
        const rows=read(id+i+'.csv')
        if(rows.shift()!=='phase,frame,ms,gc,units')throw Error('Missing frame header')
        for(const row of rows) {
            const [phase,frame,ms,gc,units]=row.split(',')
            if(+units!==100 || !['idle','move'].includes(phase) || !(+ms>0) || !(+gc>=0))throw Error('Invalid frame')
            const s=samples[phase==='idle'?i:i+3]
            s.frames++;s.ms.push(+ms);s.seconds+=ms/1000;s.collections+=+gc
            if(+ms>=100) {s.long++;if(+gc)s.slowGC++}
        }
    }
    for(const row of read(id+'-memory.tsv')){
        const [index,site,hits,elements]=row.split('\t')
        const s=samples[+index]
        if(site==='heap') {s.start=+hits;s.end=+elements;continue}
        const {dll,method,kind,type}=sites.get(site)
        const g=groups[index<3?0:1],key=[dll,method,kind,type].join('\t')
        if(!g[key])g[key]={dll,method,kind,type,count:0,elements:0}
        g[key].count+=+hits;g[key].elements+=+elements
        s.hits[kind]+=+hits
    }
    const checks=[...log.matchAll(/\[Match\] (idle|move) frames (\d+) renders (\d+) moved (\d+) units (\d+) fog (\d+)/g)]
    if (+pass[1]!==samples.reduce((n,s)=>n+s.frames,0) || checks.length!==6)throw Error('Partial capture '+id)
    for(const [index,s] of samples.entries()) {
        const c=checks[index]
        if (c[1] !== (index<3?'idle':'move') || s.frames!==+c[2] || c[2]!==c[3] || +c[5]!==100 ||
            +c[6]!==101 || (index>=3 && +c[4]<80))throw Error('Invalid scenario '+id)
        s.moved=+c[4]
        if (s.seconds<10 || s.seconds>12 || !s.hits.new || s.start==null)throw Error('Invalid window')
        s.ms.sort((a,b)=>a-b)
        s.p95=s.ms[Math.ceil(s.frames*.95)-1];s.max=s.ms[s.frames-1];s.fps=s.frames/s.seconds
        delete s.ms
    }
    for(let phase=0;phase<2;phase++){
        const name=phase?'move':'idle'
        const windows=samples.slice(3*phase,3*phase+3)
        const sum=fn=>windows.reduce((n,w)=>n+fn(w),0)
        const frames=sum(w=>w.frames), seconds=sum(w=>w.seconds)
        const stats={id,version:versions[id[0]],name,frames,seconds,windows,crash:crash>=0}
        stats.created=sum(w=>w.hits.new+w.hits.array+w.hits.box)
        stats.perFrame=stats.created/frames
        stats.perSecond=stats.created/seconds
        stats.collections=sum(w=>w.collections)
        stats.long=sum(w=>w.long)
        stats.slowGC=sum(w=>w.slowGC)
        const top=Object.values(groups[phase]).sort((a,b)=>b.count-a.count)
        stats.byKind={}
        for(const kind of ['new','box','array','call'])stats.byKind[kind]=sum(w=>w.hits[kind])/frames
        stats.sites=top
        result.push(stats)
        console.log(id,name,frames,'frames, GC',sum(w=>w.collections),'events/frame',
            Object.entries(stats.byKind).map(([k,v])=>k+' '+fixed(v)).join(', '))
        console.log('heap delta MiB',windows.map(w=>w.start&&w.end?fixed((w.end-w.start)/1048576):'N/A'))
        for (const kind of ['new','array','box','call']){
            for(const r of top.filter(x=>x.kind===kind).slice(0,5))
                console.log(fixed(r.count/frames),r.method,kind,r.type,kind==='array'?'size '+fixed(r.elements/r.count):'')
        }
    }
}
fs.writeFileSync(path.join(dir,'memory.json'),JSON.stringify(result,null,2)+'\n')
// The historical HTML compares specific 1.2.x runs and labels.
if (fs.existsSync(path.join(dir,'candidate.txt'))) return
const html=fs.readFileSync(path.join(__dirname,'memory.html'),'utf8')
const data=result.map(({sites,...meta})=>meta)
fs.writeFileSync(path.join(dir,'memory.html'),html.replace('/*RESULTS*/',()=>JSON.stringify(data)))
