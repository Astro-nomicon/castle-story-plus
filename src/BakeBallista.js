// Base, frame, then wood/iron pairs for each independent bolt position.
const fs = require('fs');
const glb = fs.readFileSync('ArtSource/BallistaV2/Forged.glb');
const end = 20 + glb.readUInt32LE(12);
const doc = JSON.parse(glb.toString('utf8', 20, end));
const bin = glb.subarray(end + 8);
function data(index, type, width) {
    const a = doc.accessors[index], view = doc.bufferViews[a.bufferView];
    if (a.componentType !== type || view.byteStride || a.sparse ||
        a.type !== (width === 1 ? 'SCALAR' : 'VEC3')) throw Error('Unsupported Sculta accessor');
    const array = type === 5126 ? Float32Array : Uint16Array;
    return new array(bin.buffer, bin.byteOffset + (view.byteOffset || 0) + (a.byteOffset || 0), a.count * width);
}
function cross([a,b,c],[x,y,z]) { return [b*z-c*y, c*x-a*z, a*y-b*x]; }
function transform(v, node) {
    const q = node.rotation || [0,0,0,1];
    const p = v.map((x,i) => x * (node.scale || [1,1,1])[i]);
    const t = cross(q,p), u = cross(q,t);
    const [x,y,z] = p.map((a,i) => a + 2*(q[3]*t[i]+u[i]) + (node.translation || [0,0,0])[i]);
    // Align the rear deck with the native operator cell at local (-2,0,0).
    return [-z,y,-x];
}
const slots = ['Reserve0','Reserve1','Reserve2','Loaded'];
const groups = Array.from({length:2+slots.length*2+2},()=>({points:[],indices:[]}));
for (const root of doc.scenes[doc.scene || 0].nodes) {
    const group = doc.nodes[root];
    if (group.matrix || group.rotation || group.scale || group.translation) throw Error('Transformed root');
    const slot = slots.indexOf(group.name);
    for (let variant=0;variant<(slot<0 ? 1 : 2);variant++) {
        const index = slot>=0 ? 2+slot*2+variant : group.name === 'Base' ? 0 :
            group.name === 'BowString' ? 11 : /^Bow(Rail|Frame|Crank|Left|Right)$/.test(group.name) ? 10 : 1;
        const {points,indices} = groups[index];
        const start = points.length, first = indices.length;
        // Reflect both vanes across the inclined shaft, including the loaded bolt.
        let axis;
        if(slot>=0){
            const shaft=group.children.map(i=>doc.nodes[i]).find(n=>n.name.includes('_Shaft_'));
            const pos=data(doc.meshes[shaft.mesh].primitives[0].attributes.POSITION,5126,3);
            const vertices=Array.from({length:pos.length/3},(_,i)=>transform(Array.from(pos.subarray(i*3,i*3+3)),shaft));
            const ends=[-1,1].map(sign=>{
                const edge=Math.max(...vertices.map(v=>sign*v[0]));
                const cap=vertices.filter(v=>edge-sign*v[0]<.05);
                return [0,1].map(j=>{
                    const values=cap.map(v=>v[j]);
                    return (Math.min(...values)+Math.max(...values))/2;
                });
            });
            const [[x,y],[a,b]]=ends;
            const angle=Math.atan2(b-y,a-x);
            axis={x,y,nx:-Math.sin(angle),ny:Math.cos(angle)};
        }
        for (const id of group.children) {
            const node = doc.nodes[id];
            if (node.matrix || node.children || node.scale?.some(v=>v<=0)) throw Error(node.name);
            for (const p of doc.meshes[node.mesh].primitives) {
                const pos = data(p.attributes.POSITION,5126,3), faces = data(p.indices,5123,1);
                const base = points.length;
                let tile = p.material;
                if(slot>=0){
                    const name=doc.materials[tile].name;
                    const finish=node.name.includes('_Point_') ? ['oak','edge'] :
                        node.name.includes('_Vane_') ? ['white','blue'] :
                        ['red','steel'].includes(name) ? ['red','steel'] : null;
                    if(finish) tile=doc.materials.findIndex(m=>m.name===finish[variant]);
                    if(tile<0) throw Error(node.name);
                }
                // Orient the grain along the longest local axis of each beam.
                const axes = [0,1,2].map(i=>{
                    const values=pos.filter((_,j)=>j%3===i);
                    const min=Math.min(...values), span=Math.max(...values)-min;
                    return {i,min,span,length:span*(node.scale || [1,1,1])[i]};
                }).sort((a,b)=>b.length-a.length);
                for (let i=0;i<pos.length;i+=3) {
                    const [u,v,w]=axes.map(a=>(pos[i+a.i]-a.min)/(a.span||1));
                    points.push([...transform(Array.from(pos.subarray(i,i+3)),node),
                        (tile%4+.06+.88*u)/4, (Math.floor(tile/4)+.06+.47*v+.41*w)/4]);
                }
                for (let i=0;i<faces.length;i+=3)
                    indices.push(base+faces[i],base+faces[i+2],base+faces[i+1]);
                if(axis && node.name.includes('_Vane_')){
                    const offset=points.length;
                    const {x,y,nx,ny}=axis;
                    for(let i=base;i<offset;i++){
                        const [a,b,z,u,v]=points[i], d=2*((a-x)*nx+(b-y)*ny);
                        points.push([a-d*nx,b-d*ny,z,u,v]);
                    }
                    for(let i=0;i<faces.length;i++)indices.push(offset+faces[i]);
                }
            }
        }
        // Mirror the Sculta rack in local Z (reverse winding).
        if(group.name==="Rack"){
            const offset=points.length-start;
            points.push(...points.slice(start).map(([x,y,z,u,v])=>[x,y,-z,u,v]));
            for(let i=first,end=indices.length;i<end;i+=3)
                indices.push(indices[i]+offset,indices[i+2]+offset,indices[i+1]+offset);
        }
    }
}
for(const {points,indices} of groups.slice(2,8)){
    const mirror={points:points.map(([x,y,z,u,v])=>[x,y,-z,u,v]),indices:[]};
    for(let i=0;i<indices.length;i+=3) mirror.indices.push(indices[i],indices[i+2],indices[i+1]);
    groups.push(mirror);
}
if(doc.materials.length>16) throw Error('Atlas full');
const atlas=Buffer.alloc(512*512*4);
const finish=Buffer.alloc(atlas.length);
const chunks=[atlas,finish];
function srgb(v) { return 255*(v<=0.0031308 ? 12.92*v : 1.055*v**(1/2.4)-0.055); }
doc.materials.forEach((mat,i)=>{
    const wood=['oak','gold','dark','red','end'].includes(mat.name);
    const metal=['steel','edge','black','bronze'].includes(mat.name);
    const color=mat.pbrMetallicRoughness.baseColorFactor.slice(0,3).map(srgb);
    for(let y=0;y<128;y++) for(let x=0;x<128;x++){
        const at=4*((128*(i>>2)+y)*512+128*(i%4)+x);
        const t=y+.9*Math.sin(x*.044+y*.15)+.36*Math.sin(x*.12+y*.21);
        const grain=1+.088*Math.sin(t*.72)+.055*Math.cos(t*1.52)-.14*Math.pow(Math.sin(t*.55),12);
        const rim=Math.max(0,1-Math.min(x,y,127-x,127-y)/14);
        const gleam=Math.max(0,1-Math.abs(x-.38*y-35)/17);
        const hammer=.025*Math.sin(Math.floor(y/3)*18+x*.065);
        const shade=wood ? .48*grain : metal ? .57+.23*rim+.105*gleam+hammer : .65;
        for(let c=0;c<3;c++) atlas[at+c]=Math.min(255,Math.round(color[c]*shade*(wood && c===1 ? 1.09 : 1)));
        atlas[at+3]=255;
        // Standard reads metallic from red and smoothness from alpha (linear).
        const [metallic,smooth]=({steel:[156,153],black:[118,125],edge:[183,186],bronze:[161,166]})[mat.name] || [0,wood?50:34];
        finish[at]=metallic;
        finish[at+3]=smooth+(metal ? Math.round(32*rim+16*gleam) : 0);
    }
});
for (const {points,indices} of groups) {
    if (!points.length || points.length>65535 || indices.some(i=>i>=points.length)) throw Error('Invalid mesh');
    const buf=Buffer.alloc(8+points.length*20+indices.length*2);
    let at=buf.writeUInt32LE(points.length);
    at=buf.writeUInt32LE(indices.length,at);
    for(const [x,y,z,u,v] of points){
        for(const value of [x,y,z,u,v]) at=buf.writeFloatLE(value,at);
    }
    for(const i of indices) at=buf.writeUInt16LE(i,at);
    chunks.push(buf);
    console.log('Ballista:',points.length,'vertices,',indices.length/3,'triangles');
}
fs.writeFileSync('build/Ballista.mesh',Buffer.concat(chunks));
require('./BallistaIcons.js')(groups,doc.materials,atlas,finish);
