// node cycle-report.js <cycles.csv> <report.html>
const fs = require('node:fs')
const assert = require('node:assert/strict')
const [input, output] = process.argv.slice(2)
assert(input && output, 'node cycle-report.js <cycles.csv> <report.html>')

const metrics = [
  ['afterMiB', 'Память, МиБ', 'Объём управляемой памяти после сборки мусора по данным GC.GetTotalMemory. Общая память процесса Windows измеряется отдельно.'],
  ['oldWorkers', 'Бриктроны', 'Сколько управляемых оболочек компонентов Labor с закрытых карт остаётся в памяти. Счётчик проверяет слабые ссылки на объекты, уже удалённые из игровой сцены.'],
  ['oldIndexes', 'Индексы путей', 'Сколько словарей узлов поиска пути с закрытых карт остаётся доступно по слабым ссылкам. Один словарь соответствует одной карте.'],
  ['dead', 'Сетевые записи', 'Сколько записей в сетевом словаре сигналов отмены работы по-прежнему ссылается на уничтоженные компоненты Transactor.']
]
// cycles.js writes plain comma-separated fields, one row per snapshot.
const [head, ...lines] = fs.readFileSync(input, 'utf8').trim().split(/\r?\n/)
const keys = head.split(',')
const samples = lines.map(line => {
  const cells = line.split(',')
  assert.equal(cells.length, keys.length, 'Некорректная строка cycles.csv')
  return Object.fromEntries(keys.map((k,i) => [k,cells[i]]))
})
const rows = samples.filter(r => r.stage === 'settled')
const runs = ['A','B'].map(group => {
  const run = rows.filter(r => r.id.startsWith(group)).sort((a,b) => a.map-b.map)
  assert.equal(run.length, 3, 'Нужны три возврата в меню для '+group)
  assert.equal(new Set(run.map(r => r.id)).size, 1, 'Нельзя смешивать прогоны '+group)
  for (const [i,r] of run.entries()) {
    assert.match(r.id, /^[AB]\d+$/)
    assert.equal(+r.map, i+1, 'Некорректный номер карты')
    assert(r.name, 'Нет названия карты')
    for (const [key] of metrics) {
      assert(/^\d+(?:\.\d+)?$/.test(r[key]) && Number.isFinite(+r[key]), 'Нет значения '+key)
      r[key] = +r[key]
    }
  }
  return run
})
const [a,b] = runs
const third = runs.map(run => samples.filter(r => r.id===run[0].id && +r.map===3 &&
  ['loaded','moving','played'].includes(r.stage)))
for (const points of third) {
  assert.deepEqual(points.map(r=>+r.orders), [0,10,20,30])
  for (const r of points) for (const k of ['oldWorkers','oldIndexes','afterMiB'])
    assert(Number.isFinite(+r[k]) && +r[k]>=0)
}
assert.deepEqual(a.map(r=>r.name), b.map(r=>r.name), 'Последовательности карт различаются')
const escape = s => s.replaceAll('&','&amp;').replaceAll('<','&lt;').replaceAll('>','&gt;')
const fmt = (n,k) => n.toLocaleString('ru-RU', { minimumFractionDigits:k==='afterMiB'?1:0, maximumFractionDigits:1 })
const title = r => r.map+' · '+escape(r.name)
function chart([key,label,description]) {
  const max = Math.max(1,...rows.map(r=>r[key]))
  function bar(r) {
    return `<div class="bar"><span>${r.id}</span><div class="track"><i class="${r.id[0]}" style="width:${100*r[key]/max}%"></i></div><b>${fmt(r[key],key)}</b></div>`
  }
  return `<section class="${key}" aria-label="${label}">
    <p>${description}</p>
    <div class="plot">
    ${a.map((r,i)=>{
      const diff = +(b[i][key]-r[key]).toFixed(1)
      const delta = (diff>0?'+':diff<0?'−':'')+fmt(Math.abs(diff),key)
      return `<div class="pair"><strong>${title(r)}</strong>
        <div>${bar(r)}${bar(b[i])}</div><div class="delta"><small>B − A</small>${delta}</div></div>`
    }).join('')}
    </div>
  </section>`
}
const html = `<!doctype html>
<html lang="ru"><head><meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<title>Castle Story Plus · Возвраты в меню</title>
<style>
*{box-sizing:border-box}
body{margin:auto;padding:clamp(16px,4vw,48px);max-width:1060px;background:#f8f6f0;color:#172e37;font:16px/1.45 system-ui,sans-serif;font-variant-numeric:tabular-nums}
header{color:#375d65;font-size:14px;font-weight:700;letter-spacing:.07em}
h1,h2{line-height:1.13;letter-spacing:-.03em}h1{font-size:clamp(27px,4.7vw,44px);margin:10px 0}
h2{font-size:22px;margin:26px 0 10px}p{margin:8px 0 16px;color:#425960}
.legend{display:flex;flex-wrap:wrap;gap:6px 24px;margin:18px 0;font-weight:650}
i{display:block;height:100%}.legend i{display:inline-block;width:12px;height:12px;margin-right:8px}
.A{background:#af5017}.B{background:#007674}
fieldset{border:0;padding:0;margin:0;min-width:0}legend, input{position:absolute;clip-path:inset(50%);width:1px;height:1px;overflow:hidden}
label{display:inline-block;margin:0 3px 5px 0;border:1px solid #90a39f;border-radius:5px;padding:7px 12px;cursor:pointer;background:white;font-size:15px}
input:checked+label{background:#173942;color:white;border-color:#173942}
input:focus-visible+label{outline:3px solid #c86a22;outline-offset:2px}
section{display:none}${metrics.map(([k])=>'#'+k+':checked~.'+k).join(',')}{display:block}
section p{font-size:14px;margin:6px 0 12px}
.plot{background:white;padding:0 18px;border:1px solid #d5dad7;border-radius:6px}
.pair,.bar{display:grid;align-items:center;gap:12px}.pair{grid-template-columns:190px 1fr 76px;padding:12px 0}
.pair+.pair{border-top:1px solid #e1e6e3}.bar{grid-template-columns:3em 1fr 5em;font-size:14px}
.bar+.bar{margin-top:5px}.track{height:13px;background:#eef1ef}
.delta,b{text-align:right}.delta{font-weight:700}small{display:block;color:#52686c;font-size:12px;font-weight:500}
.wrap{overflow:auto}table{width:100%;border-collapse:collapse;font-size:14px}
th,td{text-align:right;padding:8px 10px;border-bottom:1px solid #d5dad7;white-space:nowrap}
th:first-child,td:first-child{text-align:left}tbody tr:nth-child(odd){background:#ffffffa8}
@media(max-width:720px){.pair{grid-template-columns:1fr auto;gap:6px}.pair strong{grid-column:1/-1}.bar{gap:5px;grid-template-columns:2.5em 1fr 4em}.plot{padding:0 10px}label{font-size:14px;padding:6px 9px}}
@media print{body{padding:0}label{display:none}section{display:block;break-inside:avoid}.plot,.legend{print-color-adjust:exact}table{font-size:12px}}
</style></head>
<body>
<header>CASTLE STORY PLUS &nbsp; / &nbsp; ТЕСТОВЫЕ СБОРКИ</header>
<h1>Память после возврата в меню</h1>
<p>Каждую версию запускали отдельно. В одном процессе открывали Plateau Mont-Royal, Colibri и снова Plateau Mont-Royal. На графике показаны замеры в меню после паузы и повторной сборки мусора.</p>
<div class="legend"><span><i class="A"></i>${a[0].id} · 1.2.9</span><span><i class="B"></i>${b[0].id} · 1.2.10</span></div>
<fieldset><legend>Показатель для сравнения</legend>
${metrics.map(([key,label],i)=>`<input type="radio" name="metric" id="${key}"${i===0?' checked':''}><label for="${key}">${label}</label>`).join('\n')}
${metrics.map(chart).join('\n')}
</fieldset>
<h2>Что оставалось от первых двух матчей во время третьего</h2>
<p>В каждой ячейке сначала указана версия 1.2.9, затем 1.2.10. В число рабочих и индексов входят только объекты прошлых карт. Объём памяти включает текущую карту.</p>
<div class="wrap"><table aria-label="Третий матч">
<thead><tr><th>Приказов на рабочего</th><th>Оболочки рабочих</th><th>Индексы карт</th><th>Память, МиБ</th></tr></thead>
<tbody>${third[0].map((r,i)=>`<tr><td>${+r.orders}</td>${['oldWorkers','oldIndexes','afterMiB'].map(k=>
    `<td>${fmt(+r[k],k)} → <strong>${fmt(+third[1][i][k],k)}</strong></td>`).join('')}</tr>`).join('\n')}</tbody>
</table></div>
<h2>Все замеры в меню</h2>
<div class="wrap"><table aria-label="Замеры после каждого возврата">
<thead><tr><th>Возврат и карта</th><th>Прогон</th>${metrics.map(([,label])=>'<th>'+label+'</th>').join('')}</tr></thead>
<tbody>${a.flatMap((r,i)=>[r,b[i]]).map(r=>`<tr><td>${title(r)}</td><td>${r.id}</td>${metrics.map(([k])=>'<td>'+fmt(r[k],k)+'</td>').join('')}</tr>`).join('\n')}</tbody>
</table></div>
</body></html>\n`
fs.writeFileSync(output,html)
