// Offline service contract using the real SQL. No external credentials or fetches.
import test from 'node:test';
import assert from 'node:assert/strict';
import { DatabaseSync } from 'node:sqlite';
import { readFileSync } from 'node:fs';
import worker from '../feedback/worker.mjs';
const u = 'https://baicut-feedback.1521003.xyz/v1/';
function fixture(){
  const db = new DatabaseSync(':memory:');
  db.exec(readFileSync(new URL('../feedback/schema.sql',import.meta.url),'utf8'));
  let queries = 0;
  const env = {
    INBOX: { prepare(sql) {
      return { bind(...params) { return {
        async first(){ queries++; return db.prepare(sql).get(...params); },
        async all(){ queries++; return {results:db.prepare(sql).all(...params)}; }
      }; } };
    }},
    LIMIT: { async limit(){return {success:true}} }
  };
  async function request(route,data,overrides={}) {
    const req = new Request(u+route,{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(data),...overrides});
    const r = await worker.fetch(req,env);
    assert.match(r.headers.get('Cache-Control'),/no-store/);
    assert.equal(r.headers.get('Access-Control-Allow-Origin'),null);
    return {code:r.status, body:await r.json()};
  }
  return {db,request,env,queries:()=>queries};
}
const receipt='ba'.repeat(32),other='92'.repeat(32);
const report={area:'export',kind:'performance',description:'画中画导出变慢',device:{version:'0.1.0-alpha.29',build:26100,portable:true,gpu:'AMD Radeon(TM) Graphics'},metrics:{width:3840,height:2160,codec:'HEVC',overlays:2,elapsedMs:12000}};
test('one request and statement per submit, idempotent retry, one batch for all receipts',async()=>{
  const {db,request,queries}=fixture();
  const first=await request('reports',{receipt,report});
  assert.equal(first.code,200);assert.match(first.body.id,/^BC-[A-F0-9]{12}$/);
  assert.equal(queries(),1);
  assert.deepEqual(await request('reports',{receipt,report}),first);
  assert.equal((await request('reports',{receipt,report:{...report,description:'不可篡改'}})).code,409);
  const rows=db.prepare('SELECT * FROM reports').all();assert.equal(rows.length,1);
  assert(!JSON.stringify(rows).includes(receipt));assert(!JSON.stringify(first.body).includes('画中画'));
  db.prepare("UPDATE reports SET state='fixed', reply='已修复', version='0.1.0-alpha.30'").run();
  const before=queries();
  const result=await request('status',{receipts:[other,receipt]});
  assert.equal(queries(),before+1);
  assert.deepEqual(result.body.items,[{id:first.body.id,state:'fixed',reply:'已修复',version:'0.1.0-alpha.30'}]);
  assert.deepEqual((await request('status',{receipts:[other]})).body.items,[]);
  db.exec("UPDATE reports SET created=1");
  assert.deepEqual((await request('status',{receipts:[receipt]})).body.items,[]);
});
test('rejects unauthorized fields, high-risk text, huge input and excessive batch before storage',async()=>{
  const {request,queries,env}=fixture();
  for(const patch of [{path:'video.mp4'},{metrics:{sourceName:'video.mp4'}},{device:{gpu:'xxx',host:'PC'}},
      {metrics:{elapsedMs:-1}},{metrics:{codec:'invalid'}},{description:' '},{description:'abc@example.org'},
      {description:'C:\\Users\\test\\Movie.mp4'},{description:'token=12345'},{description:'a'.repeat(1001)},{area:'test'}]){
    assert.equal((await request('reports',{receipt,report:{...report,...patch}})).code,400);
  }
  assert.equal((await request('reports',{receipt:'x',report})).code,400);
  assert.equal((await request('reports',{receipt,report,more:'a'.repeat(18000)})).code,413);
  assert.equal((await request('status',{receipts:Array(51).fill(receipt)})).code,400);
  assert.equal((await request('status',{receipts:['BC-AAAAAAAAAAAA']})).code,400);
  assert.equal((await request('reports',{receipt,report},{headers:{'Content-Type':'text/plain'}})).code,415);
  assert.equal((await request('status',{receipts:[receipt]},{headers:{'Content-Type':'application/json','Origin':'https://other.example'}})).code,403);
  env.LIMIT.limit=async()=>({success:false});
  assert.equal((await request('reports',{receipt,report})).code,429);
  assert.equal(queries(),0);
});
test('a daily cap rejects new reports without counting duplicate submissions twice',async()=>{
  const {request,db}=fixture();
  const first=await request('reports',{receipt,report});
  assert.equal(first.code,200);
  assert.deepEqual(await request('reports',{receipt,report}),first);
  assert.equal(db.prepare('SELECT total FROM intake').get().total,1);
  db.exec('UPDATE intake SET total=500');
  assert.equal((await request('reports',{receipt:other,report})).code,409);
  assert.deepEqual(await request('reports',{receipt,report}),first);
  assert.equal(db.prepare('SELECT total FROM intake').get().total,500);
  db.exec("UPDATE intake SET stamp=1");
  assert.equal((await request('reports',{receipt:other,report})).code,200);
  assert.equal(db.prepare('SELECT total FROM intake').get().total,1);
});
test('optional data is absent by default and raw DB errors never reach clients',async()=>{
  const {request,env,db}=fixture();
  const plain={area:'record',kind:'bug',description:'录制条异常'};
  assert.equal((await request('reports',{receipt,report:plain})).code,200);
  assert.deepEqual(JSON.parse(db.prepare('SELECT report FROM reports').get().report),plain);
  env.INBOX.prepare=()=>{throw Error('PRIVATE:'+receipt)};
  const failure=await request('status',{receipts:[receipt]});
  assert.equal(failure.code,503);assert(!JSON.stringify(failure).includes(receipt));
});
