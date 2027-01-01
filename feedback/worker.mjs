// An anonymous capability is 32 random bytes generated on the user's device.
// No GET, query strings, cookies, analytics, redirects, raw logs or third-party requests.
const maxBytes = 16384;
const encoder = new TextEncoder();
const headers = {'Content-Type':'application/json; charset=utf-8', 'Cache-Control':'private, no-store', 'X-Content-Type-Options':'nosniff'};
const reply = (status,body={}) => new Response(JSON.stringify(body),{status,headers});
const exact = (o,keys) => o && typeof o==='object' && !Array.isArray(o) && Object.keys(o).every(k=>keys.includes(k));
const proof = s => typeof s==='string' && /^[0-9a-f]{64}$/.test(s);
const privateText = /[\u0000-\u0009\u000b\u000c\u000e-\u001f\u007f]|[a-z]:[\\/]|\\\\[^\\]+\\|\/(?:users|home)\/|[^\s@]+@[^\s@]+\.[^\s@]+|https?:\/\/[^\s]*\?|(?:token|password|api[-_ ]?key|secret)\s*[:=]|(?:github_pat_|gh[pousr]_|sk-)[a-z0-9_-]{12,}|bearer\s+\S+/i;
const clean=(s,n)=>typeof s==='string' && s.trim().length>0 && s.length<=n && !privateText.test(s);
const fields=['width','height','fps','actualFps','gapMs','drops','overlays','subtitles','durationMs','elapsedMs','segments','code','codec','mode','stage','acceleration'];
const enums={
  codec:['H264','HEVC','AV1','Other'],
  mode:['screen','window','region','camera','phone','hardware','software','unknown','passthrough'],
  stage:['record','preview','export','check','download','verify','install','launch','rollback','transcribe','translate','edit'],
  acceleration:['on','off']
};
function valid(r) {
  if(!exact(r,['area','kind','description','device','metrics']) ||
     !['export','record','editor','ai','update','other'].includes(r.area) ||
     !['bug','performance','idea'].includes(r.kind) || !clean(r.description,1000))return false;
  if(r.device!==undefined){
    const d=r.device;
    if(!exact(d,['version','build','portable','gpu']) || typeof d.version!=='string' ||
       !/^\d{1,5}\.\d{1,5}\.\d{1,5}(?:-(?:(?:alpha|beta|rc)\.\d{1,6}|dev))?$/.test(d.version) ||
       !Number.isInteger(d.build)||d.build<1||d.build>999999||typeof d.portable!=='boolean'||
       (d.gpu!==undefined&&(!clean(d.gpu,96)||/[\\/\r\n<>]/.test(d.gpu))))return false;
  }
  if(r.metrics!==undefined){
    if(!exact(r.metrics,fields)||!Object.keys(r.metrics).length)return false;
    for(const [key,x] of Object.entries(r.metrics)) {
      if(Object.hasOwn(enums,key)){if(!enums[key].includes(x))return false}
      else if(!Number.isSafeInteger(x)||x<0||x>4294967295)return false;
    }
  }
  return true;
}
async function hash(value){
  const bytes=await crypto.subtle.digest('SHA-256',encoder.encode(value));
  return Array.from(new Uint8Array(bytes),x=>x.toString(16).padStart(2,'0')).join('');
}
async function read(req){
  if(!req.body)throw 400;
  const reader=req.body.getReader(),bytes=new Uint8Array(maxBytes);
  let n=0;
  try{
    for(;;){
      const {done,value}=await reader.read();
      if(done)break;
      if(n+value.length>maxBytes){void reader.cancel();throw 413}
      bytes.set(value,n);n+=value.length;
    }
    return JSON.parse(new TextDecoder('utf-8',{fatal:true}).decode(bytes.subarray(0,n)));
  } catch(e){throw e===413?413:400}
}
export default {async fetch(request,env){
  try{
    const url=new URL(request.url);
    if(!['/v1/reports','/v1/status'].includes(url.pathname)||url.search)return reply(404);
    if(request.method!=='POST')return reply(405);
    if(request.headers.has('Origin'))return reply(403);
    if(!/^application\/json(?:;|$)/i.test(request.headers.get('Content-Type')||''))return reply(415);
    if(Number(request.headers.get('Content-Length'))>maxBytes)return reply(413);
    const key=request.headers.get('CF-Connecting-IP')||'local';
    if(!(await env.LIMIT.limit({key})).success)return reply(429);
    const data=await read(request);
    if(url.pathname==='/v1/reports'){
      if(!exact(data,['receipt','report'])||!proof(data.receipt)||!valid(data.report))return reply(400);
      const digest=await hash(data.receipt);
      const id='BC-'+digest.slice(0,12).toUpperCase();
      // Single statement, including the global daily guard. Duplicate requests
      // must prove identical content and cannot overwrite the original.
      const found=await env.INBOX.prepare(
        'INSERT INTO reports(proof,id,report) SELECT ?,?,? WHERE '+
        '(EXISTS(SELECT 1 FROM reports WHERE proof=?) OR COALESCE((SELECT total FROM intake WHERE stamp=unixepoch()/86400),0)<500) '+
        'ON CONFLICT(proof) DO UPDATE SET proof=excluded.proof WHERE report=excluded.report RETURNING id'
      ).bind(digest,id,JSON.stringify(data.report),digest).first();
      return found ? reply(200,{id:found.id}):reply(409);
    }
    if(!exact(data,['receipts'])||!Array.isArray(data.receipts)||!data.receipts.length||
        data.receipts.length>50||!data.receipts.every(proof))return reply(400);
    const keys=await Promise.all([...new Set(data.receipts)].map(hash));
    const result=await env.INBOX.prepare('SELECT id,state,reply,version FROM reports WHERE created>=unixepoch()-7776000 AND proof IN ('+
        keys.map(()=>'?').join(',')+') ORDER BY created DESC').bind(...keys).all();
    return reply(200,{items:result.results});
  }catch(e){return reply(e===413||e===400?e:503)}
}};
