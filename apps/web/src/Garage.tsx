import { useEffect, useMemo, useState, useId } from 'react';
import { ArrowUpRight, CarFront, ChevronLeft, Database, Fingerprint, Gauge, Layers, Radio, RefreshCw, Search, ShieldCheck } from 'lucide-react';
import './garage.css';
import VehicleLifecycle from './VehicleLifecycle';
import VehicleEditor, { getVehicleLookups, type VehicleLookups } from './VehicleEditor';

type RecordDto = Record<string, unknown>;
type Load = {kind:'loading'} | {kind:'error';message:string} | {kind:'ready';rows:RecordDto[]};
type Detail = {kind:'loading'} | {kind:'error';message:string} | {kind:'ready';row:RecordDto};
const isRecord = (x:unknown):x is RecordDto => typeof x==='object' && x!==null && !Array.isArray(x);
const scalar = (value:unknown):string => typeof value==='string' ? value.trim() : typeof value==='number' && Number.isFinite(value) ? String(value) : typeof value==='boolean' ? (value?'Yes':'No') : '';
const field = (row:RecordDto,...names:string[]) => {
  for (const name of names) { const key=Object.keys(row).find(k=>k.toLowerCase()===name.toLowerCase()); if(key){const text=scalar(row[key]);if(text)return text;} }
  return '';
};
const idOf = (row:RecordDto) => {const id=Number(field(row,'vehicleId','id'));return Number.isSafeInteger(id)&&id>0?id:null;};
const titleOf = (row:RecordDto) => [field(row,'make','manufacturer','brand'),field(row,'model','modelName')].filter(Boolean).join(' ') || field(row,'vehicleName','name','registrationNumber','plateNumber','registrationNo') || `Vehicle ${idOf(row)??'record'}`;
const registration = (row:RecordDto) => field(row,'registrationNumber','registrationNo','licensePlate','plateNumber','vehicleNumber','registration');
const statusOf = (row:RecordDto) => field(row,'statusName','vehicleStatusName','status','vehicleStatus') || 'Not recorded';
const labelOf = (key:string) => key.replace(/([a-z0-9])([A-Z])/g,'$1 $2').replace(/_/g,' ').replace(/^./,x=>x.toUpperCase());
const displayFields = (row:RecordDto) => Object.entries(row).flatMap(([key,value])=>{
  const text=scalar(value);return text?[{key,label:labelOf(key),text}]:[];
});
async function read(path:string,signal:AbortSignal):Promise<unknown>{
  const r=await fetch(path,{signal,credentials:'same-origin',cache:'no-store',headers:{Accept:'application/json'}});
  if(r.status===401)throw new Error('Your session has expired. Sign in again.');
  if(r.status===403)throw new Error('Fleet registry access is not granted to your account. Ask your administrator to configure the trusted fleet role.');
  if(r.status===404)throw new Error('This vehicle or API endpoint was not found.');
  if(!r.ok)throw new Error('The vehicle registry is unavailable. Check the backend and database connection.');
  return r.json();
}
function Silhouette(){const id=useId();return <svg className="garage-car" viewBox="0 0 320 138" aria-hidden="true"><defs><linearGradient id={id} x1="0" y1="0" x2="0" y2="1"><stop stopColor="#62858d"/><stop offset="1" stopColor="#182c35"/></linearGradient></defs><g fill="none" stroke="#26424b" strokeWidth=".8"><path d="M12 117H308M12 25H308M160 15V127" strokeDasharray="3 5"/><ellipse cx="160" cy="94" rx="137" ry="25"/><ellipse cx="160" cy="94" rx="107" ry="17"/></g><path d="M35 89L44 68L92 60L127 32Q140 25 173 27L207 31L246 59L279 66L289 88L282 97H38Z" fill={`url(#${id})`} stroke="#8bb7bd" strokeWidth="1.4"/><path d="M103 59L133 35L172 34L200 38L230 59Z" fill="#10242d" stroke="#6a969f"/><path d="M166 35V59M46 69L96 76H240L279 69M125 63V91M220 63V91" fill="none" stroke="#7a9fa6" strokeWidth=".8"/><path d="M38 79L54 77M270 77L286 79" stroke="#b2efdf" strokeWidth="3"/>{[81,246].map(x=><g key={x}><circle cx={x} cy="96" r="21" fill="#0b1219" stroke="#64818b"/><circle cx={x} cy="96" r="12" fill="#243b44" stroke="#91a6ae"/><path d={`M${x-8} 96h16M${x} 88v16`} stroke="#91a6ae"/></g>)}</svg>}
function Passport({id,onBack,onEdit,onChanged}:{id:number;onBack:()=>void;onEdit?: (row:RecordDto)=>void;onChanged:()=>void}){
  const [detail,setDetail]=useState<Detail>({kind:'loading'});const [retry,setRetry]=useState(0);
  useEffect(()=>{const controller=new AbortController();read(`/api/vehicles/${id}`,controller.signal).then(x=>{if(!isRecord(x))throw new Error('Unexpected vehicle detail response.');if(!controller.signal.aborted)setDetail({kind:'ready',row:x});}).catch(e=>{if(!controller.signal.aborted)setDetail({kind:'error',message:e instanceof Error?e.message:'Unable to load vehicle.'});});return()=>controller.abort();},[id,retry]);
  return <section className="garage-passport"><button className="garage-back" onClick={onBack}><ChevronLeft size={17}/> All vehicles</button>{detail.kind==='loading'?<p className="garage-state" role="status">Loading vehicle passport…</p>:detail.kind==='error'?<div className="garage-state" role="alert"><p>{detail.message}</p><button className="secondary" onClick={()=>{setDetail({kind:'loading'});setRetry(x=>x+1);}}>Try again</button></div>:<><div className="garage-passport-hero"><div><span className="eyebrow accent">AXON / VEHICLE PASSPORT</span><h2>{titleOf(detail.row)}</h2><p>{registration(detail.row)||`Registry ID ${id}`} · {statusOf(detail.row)}</p><span className="garage-source"><Database size={14}/> SQL Server record</span>{onEdit&&<div className="vehicle-edit-actions"><button className="primary" onClick={()=>onEdit(detail.row)}>Edit vehicle</button></div>}</div><Silhouette/></div><div className="garage-passport-grid"><section className="panel"><div className="panel-head"><h2>Registered specifications</h2><Fingerprint size={20}/></div><dl className="garage-fields">{displayFields(detail.row).map(f=><div key={f.key}><dt>{f.label}</dt><dd>{f.text}</dd></div>)}</dl></section><section className="panel garage-disconnected"><Radio size={26}/><h2>Telemetry not connected</h2><p>Live diagnostics, health scores and location are unavailable until a verified data source is connected. This passport contains registered asset information, not live readings.</p></section></div><VehicleLifecycle vehicleId={id} onChanged={()=>{setRetry(x=>x+1);onChanged();}}/></>}</section>;
}
export default function Garage(){
 const [load,setLoad]=useState<Load>({kind:'loading'}),[query,setQuery]=useState(''),[status,setStatus]=useState('All'),[retry,setRetry]=useState(0),[selected,setSelected]=useState<number|null>(null);
 const [stats,setStats]=useState<RecordDto|null>(null);

 const [editor,setEditor] = useState<{row:RecordDto|null}|null>(null);
 const [lookups,setLookups] = useState<VehicleLookups|null>(null);
 const [saved,setSaved] = useState('');
 const [writeState,setWriteState] = useState('Checking registration permissions...');

 useEffect(()=>{
   const controller = new AbortController();

   setLookups(null);
   setWriteState('Checking registration permissions...');

   getVehicleLookups(controller.signal)
     .then(result=>{
       if(!controller.signal.aborted){
         setLookups(result);
         setWriteState('');
       }
     })
     .catch(error=>{
       if(!controller.signal.aborted){
         setLookups(null);
         setWriteState(
           error instanceof Error
             ? error.message
             : 'Registration unavailable.'
         );
       }
     });

   return ()=>controller.abort();
 },[retry]);

 useEffect(()=>{const controller=new AbortController();read('/api/vehicles',controller.signal).then(x=>{if(!Array.isArray(x)||!x.every(isRecord))throw new Error('Unexpected vehicle list response.');if(!controller.signal.aborted)setLoad({kind:'ready',rows:x});}).catch(e=>{if(!controller.signal.aborted){setLoad({kind:'error',message:e instanceof Error?e.message:'Unable to load vehicles.'});setStats(null);}});read('/api/vehicles/statistics',controller.signal).then(x=>{if(!controller.signal.aborted&&isRecord(x))setStats(x);}).catch(()=>{});return()=>controller.abort();},[retry]);
 const rows=useMemo(()=>load.kind==='ready'?load.rows:[],[load]);
 const statuses=useMemo(()=>[...new Set(rows.map(statusOf))].sort(),[rows]);
 const filtered=useMemo(()=>rows.filter(row=>(status==='All'||statusOf(row)===status)&&[titleOf(row),registration(row),...displayFields(row).map(f=>f.text)].join(' ').toLowerCase().includes(query.trim().toLowerCase())),[rows,query,status]);
 const refresh=()=>{setEditor(null);setSelected(null);setLoad({kind:'loading'});setStats(null);setStatus('All');setRetry(x=>x+1);};
 return <div className="content garage-page"><div className="garage-kicker"><span className="eyebrow accent">AXON / ASSET REGISTRY</span><span className="garage-source"><ShieldCheck size={15}/> Fleet-authorized access</span></div>{saved&&<p className="vehicle-save-notice" role="status">{saved}</p>}{editor&&lookups?<VehicleEditor key={editor.row?String(idOf(editor.row)):'new'} initial={editor.row} lookups={lookups} onCancel={()=>setEditor(null)} onSaved={message=>{setSaved(message);setQuery('');refresh();}}/>:selected!==null?<Passport key={selected} id={selected} onBack={()=>setSelected(null)} onChanged={()=>{setStats(null);setRetry(x=>x+1);}} onEdit={lookups?row=>{setSaved('');setEditor({row});}:undefined}/>:<><section className="garage-hero"><div><span className="garage-edition">THE GARAGE / 01</span><h1>Your fleet.<br/><em>In focus.</em></h1><p>Real vehicle records, organized into a single intelligence workspace.</p><button className="garage-refresh" onClick={refresh} disabled={load.kind==='loading'}><RefreshCw size={16}/> Refresh registry</button>{lookups&&<button className="primary vehicle-register" onClick={()=>{setSaved('');setEditor({row:null});}}>+ Register vehicle</button>}{!lookups&&<p className="vehicle-write-state">{writeState}</p>}</div><div className="garage-hero-art"><Silhouette/><span>ASSET SCHEMATIC / NOT MODEL-SPECIFIC</span></div></section>{load.kind==='loading'?<div className="garage-state" role="status"><Database size={24}/><h2>Loading vehicle registry</h2><p>Retrieving records from SQL Server.</p></div>:load.kind==='error'?<div className="garage-state" role="alert"><ShieldCheck size={24}/><h2>Registry unavailable</h2><p>{load.message}</p><button className="secondary" onClick={refresh}>Try again</button></div>:<><div className="garage-metrics"><div className="panel"><CarFront size={19}/><span>Registered assets</span><strong>{rows.length.toLocaleString()}</strong><small>Database records</small></div><div className="panel"><Layers size={19}/><span>Lifecycle categories</span><strong>{statuses.length}</strong><small>Based on registered status</small></div><div className="panel"><Radio size={19}/><span>Live telemetry</span><strong>—</strong><small>Not connected</small></div></div>{stats&&<details className="garage-stats"><summary>Database statistics</summary><dl className="garage-fields">{displayFields(stats).map(f=><div key={f.key}><dt>{f.label}</dt><dd>{f.text}</dd></div>)}</dl></details>}<div className="garage-toolbar"><div><h2>Vehicle collection</h2><small>{filtered.length} of {rows.length} records</small></div><label className="garage-search"><Search size={17}/><input aria-label="Search registered vehicles" placeholder="Search name, plate, specification…" value={query} onChange={e=>setQuery(e.target.value)}/></label><select aria-label="Filter lifecycle status" value={status} onChange={e=>setStatus(e.target.value)}><option value="All">All statuses</option>{statuses.map(x=><option key={x} value={x}>{x}</option>)}</select></div>{filtered.length===0?<div className="garage-state"><CarFront size={28}/><h2>{rows.length?'No matching vehicles':'Your fleet is empty'}</h2><p>{rows.length?'Change your search or filter.':'No vehicles have been registered. Authorized fleet managers can use Register vehicle.'}</p>{rows.length>0&&<button className="secondary" onClick={()=>{setQuery('');setStatus('All');}}>Clear filters</button>}</div>:<div className="garage-card-grid">{filtered.map((row,index)=>{const id=idOf(row),fuel=field(row,'fuelTypeName','fuelType'),year=field(row,'year','manufactureYear','modelYear','manufacturingYear'),state=statusOf(row);return <article className="garage-card" key={id??`row-${index}`}><div className="garage-card-top"><span>AX / {id??'REGISTRY'}</span><span className="garage-lifecycle">{state}</span></div><Silhouette/><div className="garage-card-body"><p className="garage-plate">{registration(row)||'Registration not recorded'}</p><h3>{titleOf(row)}</h3><div className="garage-card-meta"><span><Gauge size={14}/>{year||'Year unavailable'}</span><span>{fuel||'Fuel type unavailable'}</span></div><div className="garage-card-bottom"><span><Radio size={14}/> No live data</span><button disabled={id===null} onClick={()=>id!==null&&setSelected(id)}>{id===null?'No vehicle ID':'View passport'}<ArrowUpRight size={16}/></button></div></div></article>;})}</div>}</>}</>}<footer>AXONDRIVE / VEHICLE REGISTRY <span>Database-backed fleet records · No simulated readings</span></footer></div>;
}
