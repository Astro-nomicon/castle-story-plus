// Run after packing. Only touches a temporary copy of the supported game assemblies.
const path=require('path'),fs=require('fs'),assert=require('assert')
const core=require('../castle-story-mod-launcher/runtime/core')
const dir=fs.mkdtempSync(path.join(__dirname,'build','qa-'))
const managed=path.join(dir,'Castle Story_Data','Managed')
fs.mkdirSync(managed,{recursive:true})
const mod=core.decode(fs.readFileSync(path.join(__dirname,'package.csp'),'utf8'),'Astro-nomicon/castle-story-plus',false)
const source=process.argv[2]||'D:/SteamLibrary/steamapps/common/Castle Story/Castle Story_Data/Managed'
for(const n of fs.readdirSync(source).filter(n=>n.endsWith('.dll')&&n!=='CastleStoryPlus.dll')){
  const f=path.join(source,n)
  const backup=n==='UnityEngine.Networking.dll'?'.storynet-original':'.storyfix-original'
  fs.copyFileSync(fs.existsSync(f+backup)?f+backup:f,path.join(managed,n))
}
const store=core.store(dir,dir)
function original(){
  for(const [name,hash] of Object.entries(mod.targets)){
    const p=path.join(managed,name)
    assert.strictEqual(fs.existsSync(p)?core.fingerprint(fs.readFileSync(p)):null,hash)
  }
}
function active(){
  const m=store.list()[0]
  assert(m && !m.disabled)
  for(const n of Object.keys(mod.targets)){
    const h=core.fingerprint(fs.readFileSync(path.join(managed,n)))
    assert.notEqual(h,mod.targets[n]);assert.equal(h,m.hashes['built/'+n])
  }
}
original()
assert.throws(()=>store.install(mod))
store.install(mod,null,true)
active()
store.toggle(store.list()[0]);original()
store.toggle(store.list()[0]);active()
const nextVersion=mod.version.replace(/\d+$/,n=>String(Number(n)+1))
store.install({...mod,version:nextVersion},store.list()[0],true)
active()
const file=path.join(managed,'CastleStoryPlus.dll')
fs.appendFileSync(file,'edit')
assert.throws(()=>store.remove(store.list()[0]))
fs.truncateSync(file,fs.statSync(file).size-4)
const move=fs.renameSync
let failed=false
fs.renameSync=(src,dest)=>{
  if(src===file&&!failed){failed=true;throw Error('test failure')}
  return move(src,dest)
}
try{assert.throws(()=>store.toggle(store.list()[0]))}finally{fs.renameSync=move}
assert(failed);active()
store.remove(store.list()[0]);original()
assert.equal(store.list().length,0)
store.install(mod,null,true)
active()
console.log('PASS install, toggle, update, conflict, failed commit, remove, byte-exact restore',dir)
