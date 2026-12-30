import React,{useEffect,useState} from 'react';
import{createRoot}from'react-dom/client';
import './style.css';
type Job={id:string;name:string;server:string;status:string;enabled:boolean;currentStep:string|null;startedAt:string|null;stoppedAt:string|null};
type Block={at:string;server:string;sessionId:number;blockerId:number;waitType:string|null;waitMs:number|null;resource:string|null};
type ActiveRequest={server:string;sessionId:number;sampledAt:string;status:string;command:string|null;database:string|null;login:string|null;host:string|null;program:string|null;blockerId:number;waitType:string|null;waitMs:number;elapsedMs:number;cpuMs:number;sqlPreview:string|null};
type RequestSnapshot={server:string;sampledAt:string;requestCount:number};
type ActiveRequestsResponse={samples:RequestSnapshot[];requests:ActiveRequest[];refreshHintSeconds:number};
type Event={at:string;server:string;component:string;message:string};
type Server={id:string;name:string;host:string;port:number;username:string;authType:"sql"|"windows";encrypt:boolean;trustCertificate:boolean;enabled:boolean;intervalSeconds:number};
type ServerHealth={id:string;name:string;host:string;enabled:boolean;connected:boolean;sampledAt?:string|null;status:string;latencyMs?:number|null;databaseCount?:number|null;activeRequests?:number|null;blockedRequests?:number|null;error?:string|null};
type TestResult={success:boolean;connected:boolean;code:string;message:string;stage?:string;sqlErrorNumber?:number|null;latencyMs?:number};
type ServerInput={name:string;host:string;port:number;username:string;password:string;authType:"sql"|"windows";encrypt:boolean;trustCertificate:boolean;enabled:boolean;intervalSeconds:number};
const blank:ServerInput={name:'',host:'',port:1433,username:'db_monitor',password:'',authType:'sql',encrypt:true,trustCertificate:false,enabled:true,intervalSeconds:10};
function ServerManager({onSaved}:{onSaved:()=>void}){
 const [list,setList]=useState<Server[]>([]);const[form,setForm]=useState<ServerInput>(blank);const[edit,setEdit]=useState<string|null>(null);
 const [busy,setBusy]=useState(false);const[testing,setTesting]=useState(false);const[testResult,setTestResult]=useState<TestResult|null>(null);const[error,setError]=useState('');const[message,setMessage]=useState('');
 async function refresh(){try{const r=await fetch('/api/servers');if(!r.ok)throw Error('HTTP '+r.status);setList(await r.json())}catch(e){setError(String(e))}}
 useEffect(()=>{void refresh()},[]);
 function choose(s:Server){setEdit(s.id);setForm({...s,password:''});setError('');setMessage('');setTestResult(null)}
 function reset(){setEdit(null);setForm(blank);setError('');setMessage('')}
 async function testConnection(){
  setTesting(true);setTestResult(null);setError('');
  try{
   const r=await fetch('/api/servers/test',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({host:form.host,port:form.port,username:form.username,password:form.password,encrypt:form.encrypt,trustCertificate:form.trustCertificate,serverId:edit,authType:form.authType})});
   const data=await r.json();if(!r.ok)throw Error(data.message||data.code||'Connection test failed');
   setTestResult(data as TestResult);
  }catch(e){setError(String(e))}finally{setTesting(false)}
 }
 async function save(e:React.FormEvent){e.preventDefault();setBusy(true);setError('');setMessage('');
  try{const r=await fetch(edit?'/api/servers/'+edit:'/api/servers',{method:edit?'PUT':'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(form)});
   if(!r.ok){const b=await r.text();throw Error('HTTP '+r.status+': '+b)}
   reset();setMessage('Server configuration saved. Polling starts automatically.');await refresh();onSaved()
  }catch(e){setError(String(e))}finally{setBusy(false)}
 }
 async function remove(s:Server){if(!window.confirm('Remove '+s.name+'? Historical samples remain stored.'))return;
  setBusy(true);try{const r=await fetch('/api/servers/'+s.id,{method:'DELETE'});if(!r.ok)throw Error('HTTP '+r.status);reset();await refresh();onSaved()}catch(e){setError(String(e))}finally{setBusy(false)}
 }
 async function toggle(s:Server){setBusy(true);try{const r=await fetch('/api/servers/'+s.id,{method:'PUT',headers:{'Content-Type':'application/json'},body:JSON.stringify({...s,password:'',enabled:!s.enabled})});if(!r.ok)throw Error('HTTP '+r.status);await refresh();onSaved()}catch(e){setError(String(e))}finally{setBusy(false)}}
 return <><article><h3>Monitored SQL Servers ({list.length})</h3><div className="scroll"><table><thead><tr><th>Name</th><th>Host</th><th>Account</th><th>Polling</th><th>Monitoring</th><th>Actions</th></tr></thead><tbody>{list.map(s=><tr key={s.id}><td>{s.name}</td><td>{s.host}:{s.port}</td><td>{s.authType==="windows"?"Windows Service":s.username}</td><td>{s.intervalSeconds}s</td><td>{s.enabled?'Enabled':'Disabled'}</td><td><button disabled={busy} onClick={()=>choose(s)}>Edit</button> <button disabled={busy} onClick={()=>void toggle(s)}>{s.enabled?'Disable':'Enable'}</button> <button disabled={busy} onClick={()=>void remove(s)}>Delete</button></td></tr>)}</tbody></table></div>{!list.length&&<p>No servers configured. Add the first server below.</p>}</article>
 <article><h3>{edit?'Edit SQL Server':'Add SQL Server'}</h3><form onSubmit={e=>void save(e)} className="server-form">
 <label>Name<input required maxLength={120} value={form.name} onChange={e=>setForm({...form,name:e.target.value})} placeholder="NAV Production"/></label>
 <label>Hostname / IP<input required maxLength={253} value={form.host} onChange={e=>setForm({...form,host:e.target.value})} placeholder="192.168.1.100"/></label>
 <label>TCP port<input type="number" required min={1} max={65535} value={form.port} onChange={e=>setForm({...form,port:Number(e.target.value)})}/></label>
 <label>Authentication<select value={form.authType} onChange={e=>setForm({...form,authType:e.target.value as 'sql'|'windows',password:''})}><option value="sql">SQL Server Authentication</option><option value="windows">Windows Authentication (Windows Service)</option></select></label>
 {form.authType==='sql'&&<><label>SQL login<input required value={form.username} onChange={e=>setForm({...form,username:e.target.value})}/></label>
 <label>Password {edit?'(leave blank to keep current)':''}<input required={!edit} type="password" autoComplete="new-password" value={form.password} onChange={e=>setForm({...form,password:e.target.value})}/></label></>}
 {form.authType==='windows'&&<p className="auth-help">Uses the account running the TriNetraCollector Windows Service. No SQL password is stored. Save the server and inspect polling status; backend Docker cannot test Windows credentials.</p>}
 <label>Poll interval (seconds)<input type="number" min={5} max={300} required value={form.intervalSeconds} onChange={e=>setForm({...form,intervalSeconds:Number(e.target.value)})}/></label>
 <label className="check"><input type="checkbox" checked={form.encrypt} onChange={e=>setForm({...form,encrypt:e.target.checked})}/> Encrypt connection</label>
 <label className="check"><input type="checkbox" checked={form.trustCertificate} onChange={e=>setForm({...form,trustCertificate:e.target.checked})}/> Trust server certificate (local testing only)</label>
 <label className="check"><input type="checkbox" checked={form.enabled} onChange={e=>setForm({...form,enabled:e.target.checked})}/> Enable monitoring</label>
 <div className="form-actions"><button type="button" disabled={busy||testing} onClick={()=>void testConnection()}>{testing?'Testing...':form.authType==='windows'?'Windows Service connection info':'Test Connection'}</button><button type="submit" disabled={busy||testing}>{busy?'Saving...':edit?'Save changes':'Add server'}</button>{edit&&<button type="button" onClick={reset}>Cancel</button>}</div>
 </form>{testResult&&<div className={testResult.success?'test-ok':'error'}><strong>{testResult.success?'Connection Successful':testResult.code.replaceAll('_',' ').toUpperCase()}</strong><p>{testResult.message}</p><p>Stage: {testResult.stage||"unknown"} · SQL connection: {testResult.connected?"Established":"Not established"}{testResult.sqlErrorNumber!=null?` · SQL error: ${testResult.sqlErrorNumber}`:""}</p>{testResult.latencyMs!=null&&<p>Latency: {testResult.latencyMs} ms</p>}</div>}{error&&<div className="error">{error}</div>}{message&&<p>{message}</p>}<p>Passwords are encrypted in the monitoring database and are never returned by the API. Dashboard access must remain localhost-only until authentication is implemented.</p></article></>;
}
function load<T>(url:string,initial:T){const[data,setData]=useState<T>(initial);const[error,setError]=useState('');useEffect(()=>{let live=true;const refresh=async()=>{try{const r=await fetch(url,{cache:'no-store'});if(!r.ok)throw Error('HTTP '+r.status);const x=await r.json();if(live){setData(x);setError('')}}catch(e){if(live)setError(String(e))}};void refresh();const interval=setInterval(refresh,10000);return()=>{live=false;clearInterval(interval)}},[url]);return{data,error}}
const statusLabel=(code:string)=>({'online':'Online','pending':'Pending','stale':'Stale','connection_failed':'Connection Failed','authentication_failed':'Authentication Failed','tls_error':'TLS Error','permission_denied':'Permission Denied','collection_error':'Collection Error','collector_offline':'Collector Offline','disabled':'Disabled'} as Record<string,string>)[code]||code.replaceAll('_',' ');
const date=(s?:string|null)=>s?new Date(s).toLocaleString():'—';
function App(){const[tab,setTab]=useState('Overview');const[serverFilter,setServerFilter]=useState('all');const servers=load<ServerHealth[]>('/api/server-health',[]);const jobs=load<Job[]>('/api/jobs',[]);const blocking=load<Block[]>('/api/blocking',[]);const events=load<Event[]>('/api/events',[]);
const [requestsData,setRequestsData]=useState<ActiveRequestsResponse>({samples:[],requests:[],refreshHintSeconds:3});
const [requestsError,setRequestsError]=useState('');
useEffect(()=>{
 if(tab!=='Active Requests')return;
 let alive=true;let busy=false;
 const refresh=async()=>{
  if(busy)return;busy=true;
  try{
   const response=await fetch('/api/active-requests',{cache:'no-store'});
   if(!response.ok)throw Error('HTTP '+response.status);
   const result=await response.json() as ActiveRequestsResponse;
   if(alive){setRequestsData(result);setRequestsError('')}
  }catch(e){if(alive)setRequestsError(String(e))}finally{busy=false}
 };
 void refresh();
 const interval=setInterval(()=>void refresh(),3000);
 return()=>{alive=false;clearInterval(interval)}
},[tab]);
const filteredRequests=requestsData.requests.filter(r=>serverFilter==='all'||r.server===serverFilter);
const currentSamples=requestsData.samples.filter(s=>serverFilter==='all'||s.server===serverFilter);
const latestAt=currentSamples.reduce((max,s)=>Math.max(max,new Date(s.sampledAt).getTime()),0);
const dataAge=latestAt?Math.floor((Date.now()-latestAt)/1000):null;
const serverName=(id:string)=>servers.data.find(s=>s.id===id)?.name||id;
const jobRows=jobs.data.filter(j=>serverFilter==='all'||j.server===serverFilter);
const blockingRows=blocking.data.filter(b=>serverFilter==='all'||b.server===serverFilter);
const online=servers.data.filter(s=>s.connected).length;const sum=(k:'databaseCount'|'activeRequests'|'blockedRequests')=>servers.data.reduce((a,s)=>a+(s.enabled&&s[k]!=null?s[k]!:0),0);return <div className="layout"><aside><h2>TriNetra</h2><p>DATABASE INTELLIGENCE</p>{['Overview','Servers','Databases','Active Requests','SQL Agent Jobs','Blocking','Collector Events'].map(n=><button className={tab===n?'active':''} key={n} onClick={()=>setTab(n)}>{n}</button>)}</aside><main><header><small>MONITORING / {tab.toUpperCase()}</small><h1>{tab}</h1><p>SQL Server database & SQL Agent monitoring</p></header>{[jobs.error,blocking.error,events.error].filter(Boolean).map((e,i)=><div className="error" key={i}>{e}</div>)}
{tab==='Overview'&&<><div className="metrics">{[['SQL Servers online',online+' / '+servers.data.filter(s=>s.enabled).length],['Databases online',sum('databaseCount')],['Active requests',sum('activeRequests')],['Blocked requests',sum('blockedRequests')]].map(([k,v])=><section key={k}><small>{k}</small><h2>{v}</h2></section>)}</div><article><h3>SQL Server status</h3><div className="scroll"><table><thead><tr><th>Server</th><th>Host</th><th>Status</th><th>Databases</th><th>Latency</th><th>Blocked</th><th>Last Sample</th></tr></thead><tbody>{servers.data.map(s=><tr key={s.id}><td>{s.name}</td><td>{s.host}</td><td>{!s.enabled?'Disabled':statusLabel(s.status)}</td><td>{s.databaseCount??'—'}</td><td>{s.latencyMs?.toFixed(0)??'—'} ms</td><td>{s.blockedRequests??'—'}</td><td>{date(s.sampledAt)}</td></tr>)}</tbody></table></div>{!servers.data.length&&<p>No configured servers. Open Servers to add one.</p>}</article><article><h3>Recent jobs</h3>{jobs.data.slice(0,8).map(j=><p key={j.id}>{j.name} <b>{j.status}</b></p>)}{!jobs.data.length&&<p>No job samples yet.</p>}</article></>}
{tab==='Servers'&&<ServerManager onSaved={()=>window.location.reload()}/>}
{tab==='Databases'&&<article><h3>Database health by server</h3>{servers.data.map(s=><div className="event" key={s.id}><b>{s.name}</b> · {s.host}<p>Status: {statusLabel(s.status)} · Databases online: {s.databaseCount??'—'} · Active requests: {s.activeRequests??'—'} · Last sample: {date(s.sampledAt)}</p>{s.error&&<p>{s.error}</p>}</div>)}{!servers.data.length&&<p>No configured servers.</p>}</article>}
{(tab==='Active Requests'||tab==='SQL Agent Jobs'||tab==='Blocking')&&<div className="filter"><label>Server <select value={serverFilter} onChange={e=>setServerFilter(e.target.value)}><option value="all">All servers</option>{servers.data.map(s=><option key={s.id} value={s.id}>{s.name}</option>)}</select></label></div>}
{tab==='Active Requests'&&<article><h3>Active Requests ({filteredRequests.length})</h3>
<p>Snapshot SQL Server dari Windows Collector (interval sesuai pengaturan server, minimum 5 detik). Tabel otomatis diperbarui setiap 3 detik. Request yang selesai di antara pengambilan snapshot mungkin tidak terlihat.</p>
<p>{currentSamples.length?currentSamples.map(s=>serverName(s.server)+': '+s.requestCount+' requests · '+date(s.sampledAt)).join(' | '):'Belum ada snapshot. Periksa Windows Collector dan versi build terbaru.'} {dataAge!==null&&dataAge>30?' · Snapshot sudah lama ('+dataAge+' detik)':''}</p>
{requestsError&&<div className="error">Gagal mengambil Active Requests: {requestsError}</div>}
<div className="scroll"><table><thead><tr><th>Server</th><th>Session</th><th>Status</th><th>Command</th><th>Database</th><th>Login</th><th>Host</th><th>Program</th><th>Elapsed</th><th>CPU</th><th>Wait</th><th>Blocked by</th><th>SQL preview</th></tr></thead>
<tbody>{filteredRequests.map(r=><tr key={r.server+'-'+r.sessionId}><td>{serverName(r.server)}</td><td>{r.sessionId}</td><td>{r.status}</td><td>{r.command||'—'}</td><td>{r.database||'—'}</td><td>{r.login||'—'}</td><td>{r.host||'—'}</td><td>{r.program||'—'}</td><td>{(r.elapsedMs/1000).toFixed(1)} s</td><td>{r.cpuMs} ms</td><td>{r.waitType||'—'} ({r.waitMs} ms)</td><td>{r.blockerId||'—'}</td><td className="sql-preview"><code title={r.sqlPreview||''}>{r.sqlPreview||'—'}</code></td></tr>)}</tbody></table></div>
{!filteredRequests.length&&<p>{currentSamples.length?'Tidak ada active request dalam snapshot terbaru.':'Menunggu data collector.'}</p>}
<p>SQL preview mungkin berisi teks query sensitif. Dashboard tetap hanya diakses melalui localhost.</p></article>}
{tab==='SQL Agent Jobs'&&<article><h3>SQL Agent Jobs ({jobRows.length})</h3><div className="scroll"><table><thead><tr><th>Server</th><th>Name</th><th>Status</th><th>Enabled</th><th>Started</th><th>Stopped</th><th>Step</th></tr></thead><tbody>{jobRows.map(j=><tr key={j.server+j.id}><td>{serverName(j.server)}</td><td>{j.name}</td><td>{j.status}</td><td>{j.enabled?'Yes':'No'}</td><td>{date(j.startedAt)}</td><td>{date(j.stoppedAt)}</td><td>{j.currentStep||'—'}</td></tr>)}</tbody></table></div>{!jobRows.length&&<p>No SQL Agent jobs yet. Check permissions and collector logs.</p>}</article>}
{tab==='Blocking'&&<article><h3>Blocking history (24 hours)</h3><div className="scroll"><table><thead><tr><th>Server</th><th>Time</th><th>Session</th><th>Head blocker candidate</th><th>Wait</th><th>Duration</th><th>Resource</th></tr></thead><tbody>{blockingRows.map((b,i)=><tr key={i}><td>{serverName(b.server)}</td><td>{date(b.at)}</td><td>{b.sessionId}</td><td>{b.blockerId}</td><td>{b.waitType||'—'}</td><td>{b.waitMs??'—'} ms</td><td>{b.resource||'—'}</td></tr>)}</tbody></table></div>{!blockingRows.length&&<p>No recent blocking samples.</p>}</article>}
{tab==='Collector Events'&&<article><h3>Collector diagnostics</h3>{events.data.map((e,i)=><div key={i} className="event"><b>{e.component}</b> · {date(e.at)}<p>{e.message}</p></div>)}{!events.data.length&&<p>No errors logged.</p>}</article>}
<footer>Auto refresh: 10 seconds · Read-only SQL Server monitoring</footer></main></div>}
createRoot(document.getElementById('root')!).render(<React.StrictMode><App/></React.StrictMode>);
