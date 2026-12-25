import fs from 'node:fs';
import zlib from 'node:zlib';
// Rebuild using Node.js 24 on little-endian Windows. No npm modules required.
// Usage: node build-models.mjs <folder-with-original-onnx> <output-directory>
import {createHash} from 'node:crypto';
import path from 'node:path';
import os from 'node:os';
const [source, target] = process.argv.slice(2);
if (!source || !target || path.resolve(source) === path.resolve(target))
    throw new Error('Pass separate input and output directories.');
if (os.endianness() !== 'LE' || typeof Float16Array !== 'function')
    throw new Error('Run with Node 24 on little-endian Windows.');
const hash = x => createHash('sha256').update(x).digest('hex');
const expected = {
    det:'090f04abcd9d9a7498bc4ebf677e4cb9bdce1fe4197ddb7e529f1ef44e1ff94f',
    rec:'6f327246b50388f3c176ae304bd95767ea6dc0c9ae92153ef8cbe210b3c14884'
};
// Read only the pinned ONNX models. Leave unrelated protobuf fields unchanged.
function read(buf) {
    const fields = [];
    let at = 0;
    const readInt = () => {
        let n = 0, i = 1;
        for(;;){
            const b = buf[at++];
            n += (b & 127)*i;
            if(b < 128) return n;
            i *= 128;
        }
    };
    while(at < buf.length){
        const p = at, tag = readInt();
        let val;
        switch(tag & 7){
            case 0: val = readInt(); break;
            case 2: { const len = readInt(); val = buf.subarray(at, at+=len); break; }
            case 1: val = buf.subarray(at, at+=8); break;
            case 5: val = buf.subarray(at, at+=4); break;
            default: throw new Error('Unknown tag '+tag);
        }
        fields.push({id: tag>>3, val, raw: buf.subarray(p,at)});
    }
    return fields;
}
const all = (ff,id) => ff.filter(f=>f.id===id).map(f=>f.val);
const one = (ff,id) => all(ff,id)[0];
function varint(n){
    const a=[];
    while(n>=128) { a.push(n%128|128); n=Math.floor(n/128); }
    a.push(n);
    return Buffer.from(a);
}
function f(id, val){
    if(typeof val === 'number') return Buffer.concat([varint(id*8),varint(val)]);
    const data = typeof val === 'string' ? Buffer.from(val) : Array.isArray(val) ? Buffer.concat(val) : val;
    return Buffer.concat([varint(id*8+2),varint(data.length),data]);
}
for(const kind of ['det','rec']){
    const filename = 'PP-OCRv6_'+kind+'_small.onnx';
    const bytes = fs.readFileSync(path.join(source,filename));
    if (hash(bytes) !== expected[kind]) throw new Error('Unexpected input for '+filename);
    const model = read(bytes), graph = read(one(model,7));
    const nodes=[], tensors=[];
    // Retain opset 11 and express weight restoration with foldable constant ops.
    const op = (name,inputs,out,attr=[])=>f(1,[...inputs.map(x=>f(1,x)),f(2,out),f(3,'__fold_'+out),f(4,name), ...attr]);
    const cast = (x,y) => op('Cast',[x],y,[f(5,[f(1,'to'),f(3,1),f(20,2)])]);
    const tensor = (dims,dtype,name,raw) => f(5,[...dims.map(d=>f(1,d)),f(2,dtype),f(8,name),f(9,raw)]);
    for(const raw of all(graph,5)){
        const t=read(raw), dims=all(t,1), name=one(t,8).toString(), data=one(t,9);
        if(one(t,2)!==1 || !data || data.length<=1024 || dims.length < 2){
            tensors.push(f(5,raw));
            continue;
        }
        const src = new Float32Array(data.buffer.slice(data.byteOffset,data.byteOffset+data.byteLength));
        if(kind==='rec' && data.length<=100000){
            const half = new Float16Array(src);
            tensors.push(tensor(dims,10,name+'_fp16',Buffer.from(half.buffer)));
            nodes.push(cast(name+'_fp16',name));
            continue;
        }
        const stride = src.length / dims[0];
        const scales = new Float32Array(dims[0]);
        const q = new Int8Array(src.length);
        for(let i = 0; i < dims[0]; i++){
            let max=1e-12;
            for(let k=i*stride; k<(i+1)*stride; k++) max=Math.max(max, Math.abs(src[k]));
            scales[i]=max/127;
            for(let k=i*stride; k<(i+1)*stride; k++) q[k]=Math.round(src[k]/scales[i]);
        }
        tensors.push(tensor(dims,3,name+'_q',Buffer.from(q.buffer)));
        tensors.push(tensor(dims.map((d,i)=>i===0?d:1),1,name+'_scale',Buffer.from(scales.buffer)));
        nodes.push(cast(name+'_q',name+'_fp'));
        nodes.push(op('Mul',[name+'_fp',name+'_scale'],name));
    }
    const newGraph = f(7,[...nodes,...graph.filter(g=>g.id!==5).map(g=>g.raw),...tensors]);
    // These two graphs do not use IR 10 features. IR 9 runs on the tested Windows runtime.
    const out = Buffer.concat(model.map(m=>m.id===1 ? f(1,9) : m.id===7 ? newGraph : m.raw));
    const packed=zlib.brotliCompressSync(out,{params:{[zlib.constants.BROTLI_PARAM_QUALITY]:10}});
    if (!zlib.brotliDecompressSync(packed).equals(out)) throw new Error('Brotli verification failed');
    fs.mkdirSync(target,{recursive:true});
    fs.writeFileSync(path.join(target,kind+'.br'),packed);
    console.log(kind, out.length, packed.length, hash(packed));
}
