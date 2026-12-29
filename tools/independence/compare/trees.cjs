#!/usr/bin/env node
'use strict'
// Compare Git objects. No code from the inspected revisions is imported or run.
const fs = require('node:fs')
const path = require('node:path')
const {createHash} = require('node:crypto')
const {execFileSync} = require('node:child_process')
const assert = require('node:assert/strict')
const hash = s => createHash('sha256').update(s).digest('hex')
const js = /\.[cm]?[tj]sx?$/i
const code = /\.(?:sh|bash|ps1|cmd|bat|dockerfile|css|scss|less|svg|html?|mdx|json[c5]?|props|targets|csproj|slnx|resx|yaml|yml|xml|toml|ini|tf|hcl|conf|sql|py|rs|kt|kts|swift|java|go|dart|lua|env|c|h|cpp|[cm]?[jt]sx?)$|(?:^|\/)(?:dockerfile|makefile|\.env)(?:\.|$)/i
const git = (p,args,input) => execFileSync('git',['-C',p,...args],{input,maxBuffer:128*1024*1024})
function parse(ts,file,raw){
  const ast = ts.createSourceFile(file,raw,ts.ScriptTarget.Latest,true)
  if(ast.parseDiagnostics.length)return {errors:ast.parseDiagnostics.map(x=>[x.start,x.code])}
  // Parse-tree leaves preserve JSX text, regular expressions, literals and template tokens.
  const token = createHash('sha256'), alpha = createHash('sha256')
  let nodes=[],calls=[],functions=[],names=new Map(),n=0
  function visit(node){
    const start=nodes.length, callStart=calls.length
    nodes.push(node.kind)
    if(node.kind<ts.SyntaxKind.FirstNode) {
      const value=node.getText(ast)
      if(ts.isIdentifier(node)&&!names.has(value))names.set(value,names.size)
      token.update(JSON.stringify([node.kind,value]))
      alpha.update(JSON.stringify([node.kind,ts.isIdentifier(node)?names.get(value):value]))
      n++
    }
    if(ts.isCallExpression(node)||ts.isNewExpression(node)){
      const callee=node.expression
      const name=ts.isPropertyAccessExpression(callee)?callee.name.text:ts.isIdentifier(callee)?callee.text:'?'
      calls.push([node.kind,name,node.arguments?.length||0])
    } else if(ts.isImportDeclaration(node))calls.push(['import',node.moduleSpecifier.text])
    else if(ts.isAwaitExpression(node)||ts.isThrowStatement(node)||ts.isReturnStatement(node)||ts.isTryStatement(node)||ts.isIfStatement(node))calls.push(node.kind)
    for(const child of node.getChildren(ast))visit(child)
    nodes.push(-1)
    if(ts.isFunctionLike(node)&&node.body&&nodes.length-start>=100){
      const features=calls.slice(callStart)
      functions.push({line:ast.getLineAndCharacterOfPosition(node.getStart(ast)).line+1,
        nodes:(nodes.length-start)/2,shape:hash(nodes.slice(start).join(',')),
        apis:features.length>=3?hash(JSON.stringify(features)):null})
    }
  }
  visit(ast)
  return {tokens:token.digest('hex'),alpha:alpha.digest('hex'),n,nodes:nodes.length/2,shape:hash(nodes.join(',')),
    apis:calls.length>=5?hash(JSON.stringify(calls)):null,functions}
}
function scan(ts,{repo,commit},cache){
  assert.match(commit,/^[a-f0-9]{40}$/)
  const entries=git(repo,['ls-tree','-r','-l','-z',commit]).toString('utf8').split('\0').filter(Boolean).map(line=>{
    const i=line.indexOf('\t'), file=line.slice(i+1)
    const [mode,kind,oid,size]=line.slice(0,i).split(/\s+/)
    const key=oid+'|'+path.extname(file)
    return {path:file,mode,kind,oid,bytes:size==='-'?null:Number(size),key}
  })
  const pending=new Map()
  for(const e of entries){
    if(e.kind==='blob' && e.mode!=='120000' && e.bytes<=4194304 && code.test(e.path) && !cache.has(e.key))pending.set(e.key,e)
  }
  const items=[...pending.values()]
  for(let at=0;at<items.length;){
    let batch=[],length=0
    while(at<items.length&&batch.length<180&&length<8388608){
      length+=items[at].bytes
      batch.push(items[at++])
    }
    const data=git(repo,['cat-file','--batch'],batch.map(x=>x.oid+'\n').join(''))
    let p=0
    for(const e of batch){
      const i=data.indexOf(10,p)
      assert.equal(data.subarray(p,i).toString(),e.oid+' blob '+e.bytes)
      const b=data.subarray(i+1,i+1+e.bytes)
      p=i+1+e.bytes
      assert.equal(data[p++],10)
      let raw=b.toString('utf8')
      if(raw.includes('\0')||!Buffer.from(raw).equals(b))continue
      raw=raw.replace(/^\uFEFF/,'').replace(/\r\n?/g,'\n')
      const keys={normalized:hash(raw)}
      if(js.test(e.path))Object.assign(keys,parse(ts,e.path,raw))
      else if(!/lock|\.svg$/i.test(e.path)){
        const t=raw.match(/[\p{L}\p{N}_$]+|[^\s]/gu)||[]
        if(t.length>=32){keys.tokens=hash(JSON.stringify(t));keys.n=t.length}
      }
      cache.set(e.key,keys)
    }
    assert.equal(p,data.length)
  }
  return entries.map(e=>({...e,...cache.get(e.key)}))
}
const lanes=['oid','normalized','tokens','alpha','shape','apis']
function referenceIndex(refs){
  const index=Object.fromEntries([...lanes,'body'].map(k=>[k,new Map()]))
  function add(lane,key,value){
    if(!key)return
    if(!index[lane].has(key))index[lane].set(key,[])
    index[lane].get(key).push(value)
  }
  for(const [commit,files] of refs)for(const file of files){
    const item={commit,path:file.path}
    for(const k of lanes)add(k,file[k],item)
    for(const fn of file.functions||[])add('body',fn.shape,{...item,line:fn.line,apis:fn.apis})
  }
  return index
}
function compare(x,index){
  const row={path:x.path,oid:x.oid,mode:x.mode,bytes:x.bytes,classification:'UNVERIFIED',signals:{}}
  if(x.kind!=='blob')row.limit=x.kind
  else if(x.errors)row.limit='parse-errors'
  else if(!x.normalized)row.limit='blob-only'
  if(x.nodes)row.nodes=x.nodes
  if(x.n)row.tokens=x.n
  for(const k of lanes){
    const m=index[k].get(x[k])
    if(!m)continue
    const hint=m.find(r=>r.path===x.path)||m[0]
    row.signals[k]={...hint,occurrences:m.length}
    if(row.classification==='UNVERIFIED' && k!=='apis')row.classification=k
  }
  if(x.functions?.length){
    row.functions=x.functions.length
    const hits=[]
    for(const fn of x.functions){
      const m=index.body.get(fn.shape)
      if(!m)continue
      const match=m.find(r=>r.apis&&r.apis===fn.apis)||m.find(r=>r.path===x.path)||m[0]
      hits.push({line:fn.line,reference:match.path,commit:match.commit,referenceLine:match.line,nodes:fn.nodes,sameApi:!!match.apis&&match.apis===fn.apis})
    }
    if(hits.length){row.hits=hits;if(row.classification==='UNVERIFIED')row.classification='body'}
  }
  return row
}
function calibrate(ts){
  const raw='function measure(rows: number[]) { let sum=0; for (const x of rows) { if (x>0) {sum+=Math.abs(x); console.log(x); } else {sum-=Math.ceil(x); } } return sum; }'
  const a=parse(ts,'a.ts',raw), b=parse(ts,'b.ts','// notes\n'+raw.replaceAll('rows','items').replaceAll('sum','total'))
  const c=parse(ts,'c.ts',raw.replace('ceil','floor'))
  assert.notEqual(a.tokens,b.tokens); assert.equal(a.alpha,b.alpha); assert.equal(a.shape,b.shape)
  assert.equal(a.functions.length,1); assert.notEqual(a.apis,c.apis); assert.equal(a.shape,c.shape)
  assert.ok(parse(ts,'bad.ts','if (').errors.length)
  assert.ok(parse(ts,'app.tsx','const page = () => <h1>أهلا</h1>').nodes)
  assert.notEqual(parse(ts,'app.tsx','const x=<p>A</p>').tokens,parse(ts,'app.tsx','const x=<p>B</p>').tokens)
  const idx=referenceIndex([['rev',[{...a,path:'a.ts',oid:'old'}]]])
  assert.equal(compare({...b,path:'b.ts',oid:'new',kind:'blob'},idx).classification,'alpha')
  assert.equal(compare({path:'z.mp4',oid:'old',kind:'blob'},idx).classification,'oid')
  assert.equal(compare({path:'z.mp4',oid:'new',kind:'blob'},idx).classification,'UNVERIFIED')
  console.log('Comparison calibration passed.')
}
if(require.main===module){
  const [typescript,jobFile]=process.argv.slice(2)
  const ts=require(path.resolve(typescript))
  if(jobFile==='--test')calibrate(ts)
  else{
    const job=JSON.parse(fs.readFileSync(jobFile,'utf8').replace(/^\uFEFF/,''))
    const cache=new Map()
    const refs=job.references.map(x=>[x.commit,scan(ts,x,cache)])
    assert.ok(refs.length&&job.targets.length)
    const index=referenceIndex(refs)
    fs.mkdirSync(job.out,{recursive:true})
    for(const repo of job.targets){
      assert.match(repo.name,/^[.\w-]+$/)
      const rows=scan(ts,repo,cache).map(x=>compare(x,index))
      const counts={},scripts={},limits={}
      for(const r of rows){
        const c=r.classification
        counts[c]=(counts[c]||0)+1
        if(js.test(r.path))scripts[c]=(scripts[c]||0)+1
        if(r.limit)limits[r.limit]=(limits[r.limit]||0)+1
      }
      const data=rows.map(r=>JSON.stringify(r)+'\n').join('')
      const summary={name:repo.name,commit:repo.commit,references:refs.map(x=>x[0]),typescript:ts.version,paths:rows.length,counts,scripts,limits,digest:hash(data)}
      const prefix=path.join(job.out,repo.name)
      fs.writeFileSync(prefix+'.jsonl',data,{flag:'wx'})
      fs.writeFileSync(prefix+'.json',JSON.stringify(summary,null,2)+'\n',{flag:'wx'})
      console.log(repo.name,JSON.stringify(scripts),JSON.stringify(limits))
    }
  }
}
module.exports={scan,compare,referenceIndex,parse}
