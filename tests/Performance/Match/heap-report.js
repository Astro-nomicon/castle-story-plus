// Offline comparison. Include numeric observations only, never raw Unity logs.
const fs = require('fs')
const path = require('path')
const [dir,out] = process.argv.slice(2)
const read = file => fs.readFileSync(path.join(dir,file),'utf8').trim()
if(read('heap.txt') !== 'heap')throw Error('Use the uninstrumented comparison')
const [header,...lines] = read('heap.csv').split(/\r?\n/).map(line=>line.split(','))
const runs = lines.map(line=>{
  const row=Object.fromEntries(header.map((k,i)=>[k,line[i]]))
  if(!/^[AB]\d+$/.test(row.id))throw Error('Bad trial')
  const samples=read(row.id+'-process.csv').split(/\r?\n/).map(line=>line.split(',').map(Number))
  const end=samples.at(-1)[0]
  row.curve=samples.map(([ms,p,r])=>[Math.round((ms-end)/100)/10,Math.round(p/1048576),Math.round(r/1048576)])
  return row
})
fs.writeFileSync(out,`<!doctype html><html lang="ru"><meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<title>Castle Story Plus · Память</title>
<style>
body{margin:0 auto;padding:4vw;max-width:980px;background:#f8f6f0;color:#172e37;font:16px/1.5 system-ui,sans-serif}
h1,h2{line-height:1.13;letter-spacing:-.03em}h1{font-size:clamp(28px,5vw,47px);margin:10px 0}
h2{margin-top:30px;font-size:23px}header{color:#375d65;font-weight:650}p{margin:8px 0 16px}
.wrap{overflow:auto}table{width:100%;border-collapse:collapse;font-variant-numeric:tabular-nums}
th,td{text-align:right;padding:8px 12px;border-bottom:1px solid #d5dad7;white-space:nowrap}th:first-child,td:first-child{text-align:left}
small{font-size:14px;color:#425960}select{font:inherit;background:white;padding:5px;border:1px solid #8e9f9e;border-radius:4px}
svg{display:block;width:100%;height:auto;margin:14px 0 6px;background:white}text{fill:#4a6067;font-size:14px}
label{margin-right:15px;display:inline-block}output{display:block;min-height:1.6em;font-variant-numeric:tabular-nums}
</style>
<header>CASTLE STORY PLUS &nbsp; / &nbsp; PLATEAU MONT-ROYAL</header>
<h1>Память при 100 бриктронах</h1>
<p>Песочница · 1280 × 720 · 60 кадров/с · 101 источник обзора. Все объёмы указаны в МиБ.</p>
<h2>Память процесса Windows</h2>
<label>Показатель <select id="metric"><option value="2">Рабочий набор</option><option value="1">Частная память</option></select></label>
<label>Запуски <select id="trial"><option value="">Все</option></select></label>
<svg viewBox="0 0 960 330" id="chart" role="img" aria-label="Занято памяти по времени до завершения процесса"></svg>
<output id="hover"></output>
<small>Ось X показывает секунды до закрытия процесса. Выделена часть матча, по которой рассчитана медиана. Наведите курсор на график, чтобы увидеть значения. Замеры выполняются каждые полсекунды.</small>
<div class="wrap"><table><thead><tr><th>Запуск</th><th>Рабочий набор</th><th>Пик</th><th>Частная память</th><th>Пик</th></tr></thead><tbody id="windows"></tbody></table></div>
<h2>Управляемая память Mono</h2>
<label>Момент замера <select id="gc"><option value="">После сборки мусора</option><option value="Before">До сборки мусора</option></select></label>
<div class="wrap"><table><thead><tr><th>Запуск</th><th>Меню</th><th>Карта</th><th>После движения</th><th>Возврат в меню</th></tr></thead><tbody id="managed"></tbody></table></div>
<p><small>Пробная сборка мусора вызывается только в тесте. Управляемая память входит в память процесса. Эти величины нельзя складывать. Замеры на одной карте не позволяют оценить расход в долгой сетевой игре.</small></p>
<p id="errors"></p>
<script>
const runs=${JSON.stringify(runs).replaceAll('<','\\u003c')}
const el=id=>document.getElementById(id)
const color=r=>r.id[0]==='A'?'#af5017':'#007674'
const label=r=>r.id+' · '+r.version
for(const id of new Set(runs.map(r=>r.id.slice(1))))el('trial').add(new Option('Пара '+id,id))
const x=t=>930+t*4.3, y=m=>285-m*250/Math.max(5000,...runs.map(r=>+r.peakPrivate))
const fmt=n=>Number(n).toLocaleString('ru-RU',{minimumFractionDigits:1,maximumFractionDigits:1})
function render(){
  const selected=runs.filter(r=>!el('trial').value||el('trial').value===r.id.slice(1))
  const key=Number(el('metric').value)
  let svg='<rect x="'+x(-70)+'" y="15" width="163.4" height="270" fill="#eef2de"/>'
  for(let m=0;y(m)>12;m+=1000)svg+='<path d="M66 '+y(m)+'H930" stroke="#dee3e3"/><text x="54" text-anchor="end" y="'+(y(m)+4)+'">'+m+'</text>'
  for(let t=-200;t<=0;t+=20)svg+='<text x="'+x(t)+'" y="311" text-anchor="middle">'+t+'</text>'
  for(const r of selected)svg+='<polyline stroke="'+color(r)+'" fill="none" stroke-width="2.1" stroke-dasharray="'+(r.id.endsWith('1')?'none':'6 3')+'" points="'+r.curve.filter(s=>s[0]>=-200).map(s=>x(s[0])+','+y(s[key])).join(' ')+'"/>'
  el('chart').innerHTML=svg+'<path id="cursor" stroke="#2a3c48" opacity=".5"/>'
  function show(t){
    el('cursor').setAttribute('d','M'+x(t)+' 15V285')
    el('hover').innerHTML=t+' с &nbsp; '+selected.map(r=>{
      if(t<r.curve[0][0])return ''
      const sample=r.curve.reduce((a,b)=>Math.abs(a[0]-t)<Math.abs(b[0]-t)?a:b)
      return '<b style="color:'+color(r)+'">'+r.id+' &nbsp;'+sample[key]+'</b>'
    }).join(' &nbsp; ')
  }
  show(-50)
  el('chart').onpointermove=e=>show(Math.max(-200,Math.min(0,Math.round((e.offsetX*960/el('chart').clientWidth-930)/4.3))))
  function table(id,keys){
    el(id).innerHTML=selected.map(r=>'<tr><td style="color:'+color(r)+'"><b>'+label(r)+'</b></td>'+keys.map(k=>'<td>'+fmt(r[k])+'</td>').join('')+'</tr>').join('')
  }
  table('windows',['matchResident','peakResident','matchPrivate','peakPrivate'])
  table('managed',['menu','loaded','played','returned'].map(k=>k+el('gc').value))
}
const crashes=runs.filter(r=>r.crashAfterExit==='true')
if(crashes.length)el('errors').textContent='Unity записала сбой при закрытии после всех замеров в запусках '+crashes.map(r=>r.id).join(', ')+'.'
for(const id of ['metric','trial','gc'])el(id).onchange=render
render()
</script></html>`)
