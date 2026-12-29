// Usage: node summarize.js <folder containing A1.csv, B1.csv, ...>
const fs = require('fs')
const path = require('path')
const dir = process.argv[2]
if (!dir || !fs.statSync(dir, { throwIfNoEntry: false })?.isDirectory()) {
  console.error('Укажите каталог с файлами A1.csv, B1.csv и т. д.')
  process.exit(1)
}
const tag = path.join(dir,'baseline.txt')
const versions = { A: fs.existsSync(tag) ? fs.readFileSync(tag,'utf8').trim() : '1.2.0', B: '1.2.7' }
const candidate = path.join(dir,'candidate.txt')
const single = fs.existsSync(path.join(dir,'single.txt'))
if (fs.existsSync(candidate)) {
  versions.B = fs.readFileSync(candidate,'utf8').trim()
  if (!Object.values(versions).every(v=>/^\d+\.\d+\.\d+$/.test(v))) throw Error('Неверные версии для сравнения')
}
else if(versions.A==='1.2.7' && fs.existsSync(path.join(dir,'cap.txt'))) versions.B='1.2.8'
else if (!['1.2.0','1.2.2'].includes(versions.A)) throw Error('Неизвестная версия для сравнения')

function median(values) {
  if (values.includes(null)) return null
  const sorted = values.slice().sort((a,b) => a-b)
  const mid = Math.floor(sorted.length/2)
  return sorted.length % 2 ? sorted[mid] : (sorted[mid-1]+sorted[mid])/2
}

function describe(rows) {
  const times = rows.map(r => r.ms).sort((a,b) => a-b)
  const seconds = times.reduce((a,b) => a+b, 0) / 1000
  const frames = times.length
  const percentile = p => times[Math.ceil(frames*p/100)-1]
  return {
    frames, seconds, fps: frames/seconds, medianMs: median(times),
    p95Ms: percentile(95), p99Ms: percentile(99),
    over33_33ms: times.filter(ms => ms > 33.33).length,
    gc0: rows.some(r => r.gc === -1) ? null : rows.reduce((sum,r) => sum+r.gc, 0),
    unitsMin: rows.reduce((lo,r) => Math.min(lo,r.units), Infinity),
    unitsMax: rows.reduce((hi,r) => Math.max(hi,r.units), 0)
  }
}

function readRun(file, side, index) {
  const lines = fs.readFileSync(path.join(dir,file),'utf8').replace(/^\uFEFF/,'').trimEnd().split(/\r?\n/)
  const fields = line => line.split(',').map(s => s.trim().replace(/^"([^"]*)"$/, '$1'))
  if (fields(lines[0]).join(',') !== 'phase,frame,ms,gc,units') throw Error('неверный заголовок')
  const phases = new Map()
  for (let i=1; i<lines.length; i++) {
    const values = fields(lines[i])
    const [phase,frame,ms,gc,units] = values
    const integer = s => /^\d+$/.test(s) && Number.isSafeInteger(+s)
    if (values.length !== 5 || !phase || phase.includes('"') || !integer(frame) ||
        !(Number.isFinite(+ms) && +ms > 0) || !(gc === '-1' || integer(gc)) || !integer(units)) {
      throw Error('строка '+(i+1)+' содержит некорректные данные')
    }
    if (!phases.has(phase)) phases.set(phase,[])
    const rows = phases.get(phase)
    if (rows.length && rows[rows.length-1].frame >= +frame) {
      throw Error('нарушен порядок кадров в строке '+(i+1))
    }
    rows.push({frame:+frame, ms:+ms, gc:+gc, units:+units})
  }
  if (!phases.size) throw Error('нет измерений')
  return {
    id: side+index, side, index, file, version: versions[side],
    phases: Array.from(phases, ([phase,rows]) => ({phase,...describe(rows)})),
    total: describe(Array.from(phases.values()).flat())
  }
}

const runs = [], comparisons = [], errors = [], warnings = []
const pairs = new Map()
const files = fs.readdirSync(dir).filter(f => /\.csv$/i.test(f))
files.sort((a,b) => a.localeCompare(b,'en',{numeric:true}))
for (const file of files) {
  const match = /^([ab])(\d+)\.csv$/i.exec(file)
  if (!match) { warnings.push('Пропущен файл с неизвестным именем '+file); continue }
  const side = match[1].toUpperCase(), index = +match[2]
  if (!pairs.has(index)) pairs.set(index,{})
  const pair = pairs.get(index)
  if (side in pair) {
    pair[side] = null
    errors.push('Повторяется номер запуска '+side+index)
    continue
  }
  try {
    pair[side] = readRun(file,side,index)
    runs.push(pair[side])
  } catch (e) {
    pair[side] = null
    errors.push(file+' — '+e.message)
  }
}
if (!runs.length) errors.push('Нет пригодных измерений')

const units = r => r.unitsMin === r.unitsMax ? r.unitsMin : r.unitsMin+'–'+r.unitsMax
const fixed = x => x.toFixed(2)
console.log('A = '+versions.A+'   B = '+versions.B)
const table = [['Запуск','Фаза','Юниты','Кадры','Сек','FPS','Медиана/p95/p99 (мс)','>33,33 мс','GC0']]
for (const run of runs) for (const r of run.phases) {
  table.push([run.id, r.phase, units(r), r.frames, fixed(r.seconds), fixed(r.fps),
    [r.medianMs,r.p95Ms,r.p99Ms].map(fixed).join('/'), r.over33_33ms, r.gc0 ?? '—'].map(String))
}
const widths = table[0].map((_,i) => table.reduce((max,row) => Math.max(max,row[i].length), 0))
for (const row of table) {
  console.log(row.map((s,i) => i<2 ? s.padEnd(widths[i]) : s.padStart(widths[i])).join('  '))
}

// Equal weight per run. Do not mix phases, pair an orphan with a different
// run, or include runs with different populations on the two sides.
const phases = new Set(runs.flatMap(r => r.phases.map(p => p.phase)))
const metrics = ['frames','seconds','fps','medianMs','p95Ms','p99Ms','over33_33ms','gc0']
for (const phase of single ? [] : phases) {
  const matched = []
  for (const [index,pair] of pairs) {
    const A = pair.A?.phases.find(p => p.phase === phase)
    const B = pair.B?.phases.find(p => p.phase === phase)
    if (!A || !B) {
      warnings.push(phase+' — нет пары A'+index+'/B'+index)
      continue
    }
    if (A.unitsMin !== B.unitsMin || A.unitsMax !== B.unitsMax) {
      warnings.push(phase+' — исключена пара '+index+', число юнитов '+units(A)+' и '+units(B))
      continue
    }
    if (A.unitsMin !== A.unitsMax) warnings.push(phase+' — в паре '+index+' число юнитов менялось ('+units(A)+')')
    matched.push({index,A,B})
  }
  if (!matched.length) continue
  if (new Set(matched.map(p => units(p.A))).size > 1) {
    warnings.push(phase+' — число юнитов различается между парами запусков')
  }
  const group = side => Object.fromEntries(metrics.map(m => [m,median(matched.map(p => p[side][m]))]))
  const A = group('A'), B = group('B')
  const changePct = Object.fromEntries(['fps','medianMs','p95Ms','p99Ms'].map(m => [m,100*(B[m]/A[m]-1)]))
  comparisons.push({phase,pairs:matched.map(p => p.index),A,B,changePct})
  console.log(phase+' · пар '+matched.length+' · медианы по отрезкам · FPS '+fixed(A.fps)+' → '+fixed(B.fps)+
    ' ('+fixed(changePct.fps)+'%) · p95 '+fixed(A.p95Ms)+' → '+fixed(B.p95Ms)+' мс')
}
if (single && runs.some(r=>r.side!=='A')) errors.push('Во входных данных одиночного запуска обнаружена серия B')
if (!single && !comparisons.length && runs.length) errors.push('Нет сопоставимых пар')
for (const message of warnings) console.warn('Предупреждение — '+message)
for (const message of errors) console.error('Ошибка — '+message)
const report = {versions,runs,comparisons,warnings,errors}
fs.writeFileSync(path.join(dir,'summary.json'),JSON.stringify(report,null,2)+'\n')
if (errors.length) process.exitCode = 1
