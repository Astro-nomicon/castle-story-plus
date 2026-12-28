// Transparent, supersampled sprites. All geometry is original to Plus.
const fs=require('fs'), z=require('zlib');
const clamp=x=>Math.max(0,Math.min(255,Math.round(x)));
function png(file,w,h,p){
    const word=n=>{const b=Buffer.alloc(4);b.writeUInt32BE(n);return b};
    function block(type,data){
        const body=Buffer.concat([Buffer.from(type),data]);
        return Buffer.concat([word(data.length),body,word(z.crc32(body))]);
    }
    const rows=Buffer.alloc(h*(4*w+1));
    for(let y=0;y<h;y++) p.copy(rows,y*(w*4+1)+1,y*w*4,(y+1)*w*4);
    fs.writeFileSync(file,Buffer.concat([Buffer.from('89504e470d0a1a0a','hex'),
        block('IHDR',Buffer.concat([word(w),word(h),Buffer.from([8,6,0,0,0])])),
        block('IDAT',z.deflateSync(rows)),block('IEND',Buffer.alloc(0))]));
}
function surface(n){
    const p=Buffer.alloc(n*n*4),depth=new Float32Array(n*n).fill(-Infinity);
    function tri(a,b,c,shade){
        const [x,y]=a,dx=b[0]-x,dy=b[1]-y,ex=c[0]-x,ey=c[1]-y;
        const det=dx*ey-dy*ex;
        if(Math.abs(det)<1e-8)return;
        const x1=Math.min(n-1,Math.ceil(Math.max(x,b[0],c[0]))),y1=Math.min(n-1,Math.ceil(Math.max(y,b[1],c[1])));
        for(let j=Math.max(0,Math.floor(Math.min(y,b[1],c[1])));j<=y1;j++)
        for(let i=Math.max(0,Math.floor(Math.min(x,b[0],c[0])));i<=x1;i++){
            const u=((i-x)*ey-(j-y)*ex)/det,v=((j-y)*dx-(i-x)*dy)/det,w=1-u-v;
            if(Math.min(u,v,w)<-1e-6)continue;
            const k=j*n+i,d=w*a[2]+u*b[2]+v*c[2];
            if(d<depth[k])continue;
            depth[k]=d;
            const color=typeof shade==='function'?shade(w,u,v):shade;
            for(let t=0;t<3;t++)p[k*4+t]=clamp(color[t]);
            p[k*4+3]=255;
        }
    }
    function outline(r){
        const mask=Buffer.from(p);
        for(let k=0;k<n*n;k++){
            if(!mask[k*4+3])continue;
            if(mask[k*4+7]&&mask[k*4-1]&&mask[(k+n)*4+3]&&mask[(k-n)*4+3])continue;
            for(let y=-r;y<=r;y++)for(let x=-r;x<=r;x++){
                if(k%n+x<0 || k%n+x>=n)continue;
                const i=4*(k+x+y*n);
                if(x*x+y*y<=r*r && !p[i+3]){p[i]=30;p[i+1]=24;p[i+2]=31;p[i+3]=240}
            }
        }
    }
    return {p,tri,outline};
}
function shrink(p,n,size){
    const q=Buffer.alloc(size*size*4),s=n/size;
    for(let y=0;y<size;y++)for(let x=0;x<size;x++){
        let r=0,g=0,b=0,a=0;
        for(let j=0;j<s;j++)for(let i=0;i<s;i++){
            const k=4*((y*s+j)*n+x*s+i),f=p[k+3];
            r+=p[k]*f;g+=p[k+1]*f;b+=p[k+2]*f;a+=f;
        }
        if(a)q.set([clamp(r/a),clamp(g/a),clamp(b/a),clamp(a/(s*s))],4*(y*size+x));
    }
    return q;
}
function bolt(n,iron){
    const {tri,p,outline}=surface(n);
    let depth=0;
    function poly(hex,...xy){
        const pts=[],color=hex.match(/../g).map(x=>parseInt(x,16));
        depth++;
        for(let i=0;i<xy.length;i+=2){
            const x=xy[i]-64,y=xy[i+1];
            pts.push([(64+(x+y)*.707)*n/128,(64+(-x+y)*.707)*n/128,depth]);
        }
        for(let i=2;i<pts.length;i++)tri(pts[0],pts[i-1],pts[i],color);
    }
    // Broad vanes and a faceted point keep the two silhouettes legible at 32 px.
    poly(iron?'11639a':'c39965',5,0,39,0,25,-17,-7,-17);
    poly(iron?'59e5ff':'fff3c9',-7,-17,25,-17,37,-4,7,-4);
    poly(iron?'35c7eb':'ffda94',6,0,39,0,24,17,-7,17);
    poly(iron?'147a9f':'bf894b',-7,17,10,7,30,7,24,17);
    for(let i=0;i<3;i++)poly(iron?'126398':'b98450',i*8+2,-17,i*8+4,-17,i*8+10,-6);
    poly('60331d',-9,-6,105,-6,105,6,-9,6);
    poly('d48335',-9,-6,105,-6,105,2,-9,2);
    poly('ffd37a',-9,-6,105,-6,105,-3,-9,-3);
    poly('995121',41,0,79,-1,65,1);
    for(let x of [1,33,85]){
        poly('462329',x,-8,x+8,-8,x+8,8,x,8);
        poly(iron?'427898':'b04623',x,-7,x+7,-7,x+7,3,x,3);
        poly(iron?'8ceaff':'ff9550',x,-7,x+7,-7,x+7,-4,x,-4);
    }
    poly('422b25',94,-10,105,-10,105,10,94,10);
    poly(iron?'879fac':'d88032',94,-9,105,-9,105,1,94,1);
    poly('fff0ab',95,-9,105,-9,105,-6,95,-6);
    if(iron){
        poly('31445b',98,-19,141,0,98,19);
        poly('b2cfe0',98,-19,141,0,112,0);
        poly('f3ffff',98,-19,141,0,114,-7);
        poly('6085a4',112,0,141,0,98,19);
        poly('deffff',112,0,141,0,107,4);
        poly('809eb2',98,-19,112,0,104,0);
    }else{
        poly('74391c',102,-12,140,0,102,12);
        poly('eda344',102,-12,140,0,102,0);
        poly('ffe09a',102,-12,140,0,111,-6);
        poly('bc6123',102,0,140,0,102,6);
        poly('fed083',105,-4,125,-1,111,-2);
    }
    outline(Math.round(n*.026));
    return p;
}
module.exports=function(groups,mats,atlas,finish){
    const raw=[];
    const assets='ArtSource/Icons/';
    fs.mkdirSync(assets,{recursive:true});
    function render(n,icon){
        const {tri,p,outline}=surface(n);
        const angle=icon?.61:.82, tilt=icon?.67:.56;
        const C=Math.cos(angle),S=Math.sin(angle),H=Math.cos(tilt),V=Math.sin(tilt);
        let x0=1e5,x1=-1e5,y0=1e5,y1=-1e5;
        const layers=(icon?[0,1,9,10,11]:[0,1,2,5,6,9,10,11,12,15,16]).map(index=>{
            const {points,indices}=groups[index];
            const verts=points.map(([x,y,z,u,v])=>{
                const a=x*S+z*C,b=x*C-z*S;
                const h=-b*V-y*H;
                x0=Math.min(a,x0);x1=Math.max(a,x1);y0=Math.min(h,y0);y1=Math.max(h,y1);
                return [a,h,y*V-b*H,u,v];
            });
            return {verts,indices};
        });
        const scale=n*(icon?.92:.94)/Math.max(x1-x0,y1-y0);
        for(const {verts,indices} of layers){
            for(const a of verts){
                a[0]=(a[0]-(x0+x1)/2)*scale+n/2;
                a[1]=(a[1]-(y0+y1)/2)*scale+n/2;
                a[2]*=scale;
            }
            for(let j=0;j<indices.length;j+=3){
                const a=verts[indices[j]],b=verts[indices[j+1]],c=verts[indices[j+2]];
                const X=b[0]-a[0],Y=b[1]-a[1],Z=b[2]-a[2],U=c[0]-a[0],W=c[1]-a[1],D=c[2]-a[2];
                let x=Y*D-Z*W,y=Z*U-X*D,z=X*W-Y*U;
                const len=Math.hypot(x,y,z)*Math.sign(z);
                if(!len)continue;
                x/=len;y/=len;z/=len;
                const sun=Math.max(0,-.42*x-.79*y+.44*z);
                const light=1.22+.92*sun-.34*y;
                const spec=Math.pow(Math.max(0,-.25*x-.46*y+.852*z),18);
                tri(a,b,c,(l,m,r)=>{
                    const k=4*(Math.floor((a[3]*l+b[3]*m+c[3]*r)*512)+512*Math.floor((a[4]*l+b[4]*m+c[4]*r)*512));
                    const sheen=(finish[k]/255)*(spec*94+Math.max(0,-y)*22+Math.pow(1-z,3)*58);
                    if(icon) return [0,1,2].map(i=>atlas[k+i]*(1.25+.41*Math.round(sun*2)) + sheen*.25);
                    return [0,1,2].map(i=>atlas[k+i]*light+sheen*(.9+i*.07));
                });
            }
        }
        outline(Math.round(n*(icon?.024:.002)));
        return p;
    }
    const n=768,all=[render(n,true),bolt(n,false),bolt(n,true)].map((src,i)=>{
        // Leave the same clear margin as the surrounding wheel buttons.
        const side=i===0?596:526, offset=(n-side)/2, dst=Buffer.alloc(src.length);
        for(let y=0;y<side;y++)for(let x=0;x<side;x++){
            const k=4*(Math.floor(y*n/side)*n+Math.floor(x*n/side)),j=4*((offset+y)*n+offset+x);
            const luma=.3*src[k]+.6*src[k+1]+.1*src[k+2];
            for(let c=0;c<3;c++)dst[j+c]=clamp((.74*src[k+c]+.26*luma)*(i?.73:.60));
            dst[j+3]=src[k+3];
        }
        return dst;
    });
    // Cross both ammunition sprites. Keep the head of each bolt unobstructed.
    const mixed=Buffer.alloc(n*n*4),auto=Buffer.alloc(n*n*4);
    for(let y=0;y<n;y++)for(let x=0;x<n;x++){
        const pos=(y*n+x)*4,flip=(y*n+n-1-x)*4;
        const iron=all[2][flip+3]!==0;
        const k=iron?flip:pos;
        (iron?all[2]:all[1]).copy(mixed,pos,k,k+4);
        const dx=Math.abs(x-n/2)/n,dy=Math.abs(y-n/2)/n;
        const r=Math.hypot(dx,dy),u=Math.max(dx,dy),v=Math.min(dx,dy);
        let color;
        if(r<.082)color=r<.059?[255,185,40]:[35,23,12];
        if(Math.abs(r-.258)<.056)color=Math.abs(r-.258)<.035?[236,222,184]:[32,22,18];
        if(v<.047 && u<.402 && u>.13)color=v<.027 && u<.384 && u>.15?[255,186,32]:[30,22,14];
        if(color)auto.set([...color,255],pos);
    }
    all.push(auto,mixed);
    const names=['Ballista','WoodBolt','IronBolt','Auto','AnyBolt'];
    const w=1040,h=570,board=Buffer.alloc(w*h*4);
    for(let y=0;y<h;y++)for(let x=0;x<w;x++){
        const f=1-Math.hypot((x-280)/650,(y-205)/620);
        const tile=x>=596&&x<1018&&y>=24&&y<546&&(y-24)%180<162;
        board.set(tile?[43,54,67,255]:[19+32*f,26+42*f,36+46*f,255],4*(y*w+x));
    }
    function place(p,n,x,y){
        for(let i=0;i<n*n;i++){
            const k=4*((y+Math.floor(i/n))*w+x+i%n),f=p[4*i+3]/255;
            for(let j=0;j<3;j++)board[k+j]=clamp(board[k+j]*(1-f)+p[4*i+j]*f);
        }
    }
    place(shrink(render(1120,false),1120,560),560,12,2);
    all.forEach((p,i)=>{
        for(const [size,x] of [[128,618],[64,804],[32,938]]){
            const q=shrink(p,n,size);
            png(assets+names[i]+size+'.png',size,size,q);
            if(size<=64) for(let row=size-1;row>=0;row--) raw.push(q.subarray(row*size*4,(row+1)*size*4));
            if(i<3)place(q,size,x,105+180*i-size/2);
        }
    });
    fs.writeFileSync('build/Ballista.icons',Buffer.concat(raw));
    png(assets+'Preview.png',w,h,board);
};
