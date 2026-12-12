import { useEffect, useState, type ChangeEvent } from 'react';
import { graphNodes, sourceLabel, stamp, type Fault, type Scan, type Evidence, type Maintenance } from './faultGraphModel';
import './fault-graph.css';

type Vehicle={vehicleId:number;registrationNumber:string;brand:string;model:string};
type Device={id:string;label:string;kind:string;revokedAt:string|null};
type Summary={device:{id:string;kind:string;revokedAt:string|null};serverTime:string;faults:Fault[];scans:Scan[];olderScans:boolean;olderResolved:boolean};
const base='/api/connectivity';
async function get<T>(path:string,signal:AbortSignal):Promise<T>{
 const r=await fetch(base+path,{credentials:'same-origin',cache:'no-store',signal,headers:{Accept:'application/json'}});
 if(!r.ok)throw new Error(r.status===401?'Session expired. Sign in again.':r.status===403?'Administrator access required.':r.status===404?'Record unavailable or outside current gateway eligibility.':`API unavailable (${r.status}). Check server logs and migrations.`);
 return r.json() as Promise<T>;
}
function useRead<T>(path:string|null,revision:number){
 const [result,setResult]=useState<{path:string;revision:number;data:T|null;error:string}|null>(null);
 useEffect(()=>{if(!path)return;const c=new AbortController();get<T>(path,c.signal).then(data=>{if(!c.signal.aborted)setResult({path,revision,data,error:''});}).catch((e:unknown)=>{if(!c.signal.aborted)setResult({path,revision,data:null,error:e instanceof Error?e.message:'Request failed.'});});return()=>c.abort();},[path,revision]);
 return result?.path===path&&result.revision===revision?result:{data:null,error:''};
}
function Investigation({fault,summary,maintenance,revision}:{fault:Fault;summary:Summary;maintenance:Maintenance|null;revision:number}){
 const [choice,setChoice]=useState<number|null>(null),[selected,setSelected]=useState('fault');
 const options=summary.scans.filter(s=>s.confirmed.includes(fault.code)||s.pending.includes(fault.code)||s.sequence===fault.lastScanSequence);
 const sequence=choice??fault.lastScanSequence;
 const evidence=useRead<Evidence>(`/diagnostics/devices/${encodeURIComponent(summary.device.id)}/scans/${sequence}`,revision);
 const nodes=graphNodes(fault,sequence,evidence.data,maintenance);
 const active=nodes.find(n=>n.id===selected)??nodes[0];
 const positions=[[50,50],[50,12],[17,25],[17,75],[50,88],[83,25],[83,75]];
 function download(){
  const report={schemaVersion:1,exportedAt:new Date().toISOString(),deviceId:summary.device.id,sourceKind:summary.device.kind,summaryTime:summary.serverTime,fault,sequence,evidence:evidence.data,graph:nodes,limits:'Bounded scan and service history. Reference and hypothesis edges are not proven causes. Not a certified diagnosis.'};
  const url=URL.createObjectURL(new Blob([JSON.stringify(report,null,2)],{type:'application/json'}));const a=document.createElement('a');a.href=url;a.download=`AxonDrive-fault-${fault.code}-${sequence}.json`;document.body.append(a);a.click();a.remove();window.setTimeout(()=>URL.revokeObjectURL(url),1000);
 }
 return <>
  <section className="panel fg-controls"><label>Historical scan<select value={sequence} onChange={(e:ChangeEvent<HTMLSelectElement>)=>setChoice(Number(e.target.value))}><option value={fault.lastScanSequence}>Last state-related scan #{fault.lastScanSequence}</option>{options.filter(s=>s.sequence!==fault.lastScanSequence).map(s=><option key={s.sequence} value={s.sequence}>#{s.sequence} · {stamp(s.receivedAt)}</option>)}</select></label><button className="secondary" disabled={!evidence.data} onClick={download}>Export investigation JSON</button><p className="muted">Only scans reporting this code, or its last state-related scan, are offered from the latest 50 scans. {summary.olderScans?'Older scans exist.':''}</p></section>
  {evidence.error?<p className="fg-note" role="alert">{evidence.error} No scan evidence is inferred.</p>:!evidence.data?<p role="status">Loading selected scan evidence…</p>:<p className="fg-note">{sourceLabel(evidence.data.scan.sourceKind)} · Scan #{sequence} · {stamp(evidence.data.scan.receivedAt)} · {evidence.data.disclaimer}</p>}
  <div className="fg-layout"><section className="panel fg-panel"><div className="fg-heading"><h2>Fault relationship graph</h2><small>Select any node</small></div><div className="fg-map"><svg viewBox="0 0 100 100" preserveAspectRatio="none" aria-hidden="true">{positions.slice(1).map(([x,y],i)=><line key={i} x1="50" y1="50" x2={x} y2={y} className={`fg-line ${nodes[i+1].relation}`} vectorEffect="non-scaling-stroke"/>)}</svg>{nodes.map((n,i)=><button type="button" key={n.id} className={`fg-node ${n.relation}`} aria-pressed={selected===n.id} style={{left:`${positions[i][0]}%`,top:`${positions[i][1]}%`}} onClick={()=>setSelected(n.id)}><strong>{n.label}</strong><small>{n.summary}</small></button>)}</div><div className="fg-legend"><span><i/>Recorded association</span><span><i className="reference"/>Reference / hypothesis</span><span><i className="missing"/>Missing / unavailable</span></div></section><section className="panel fg-inspector" aria-live="polite"><span className="eyebrow accent">AXON / NODE INSPECTOR</span><h2>{active.label}</h2><small className={`fg-relation ${active.relation}`}>{active.relation}</small><h3>{active.summary}</h3><ul>{active.details.map((d,i)=><li key={i}>{d}</li>)}</ul></section></div>
 </>;
}
function Gateway({device,maintenance,revision}:{device:Device;maintenance:Maintenance|null;revision:number}){
 const response=useRead<Summary>(`/diagnostics/devices/${encodeURIComponent(device.id)}/summary`,revision);
 const [code,setCode]=useState('');const [filter,setFilter]=useState('all');
 const summary=response.data?.device.id===device.id?response.data:null;
 const faults=summary?.faults.filter(f=>f.deviceId===device.id&&(filter==='all'||f.state===filter))??[];
 const chosen=faults.find(f=>f.code===code)??faults[0];
 return <><p className="fg-note">{sourceLabel(device.kind)}{device.revokedAt?' · Revoked gateway — historical records only':''}</p>{response.error?<p role="alert" className="fg-note">{response.error} The existing diagnostic API restricts gateway eligibility; this view does not bypass it.</p>:!summary?<p role="status">Loading diagnostic faults…</p>:<><div className="panel fg-controls"><label>Fault state<select value={filter} onChange={(e:ChangeEvent<HTMLSelectElement>)=>setFilter(e.target.value)}><option value="all">All returned records</option><option value="Active">Confirmed</option><option value="Pending">Pending</option><option value="Resolved">No longer reported</option></select></label><label>Diagnostic code<select value={chosen?.code??''} onChange={(e:ChangeEvent<HTMLSelectElement>)=>setCode(e.target.value)}><option value="" disabled>Select fault</option>{faults.map(f=><option key={f.code} value={f.code}>{f.code} · {f.state}</option>)}</select></label><p className="muted">Snapshot: {stamp(summary.serverTime)} · {summary.olderResolved?'Older resolved records exist. ':''}No stored code is not an all-clear.</p></div>{chosen?<Investigation key={`${chosen.code}:${chosen.lastScanSequence}:${revision}`} fault={chosen} summary={summary} maintenance={maintenance} revision={revision}/>:<p className="fg-note">No matching recorded fault. Run a diagnostic scan or the existing synthetic DiagnosticDemo to populate records.</p>}</>}</>;
}
function VehicleInvestigation({id,revision}:{id:number;revision:number}){
 const devices=useRead<Device[]>(`/maintenance/vehicles/${id}/devices`,revision);
 const maintenance=useRead<Maintenance>(`/maintenance/vehicles/${id}`,revision);
 const [deviceId,setDeviceId]=useState('');
 const selected=devices.data?.find(d=>d.id===deviceId)??devices.data?.[0];
 return <>{maintenance.error&&<p className="fg-note" role="alert">Maintenance: {maintenance.error}</p>}{devices.error?<p className="fg-note" role="alert">{devices.error}</p>:!devices.data?<p role="status">Loading gateways…</p>:!selected?<p className="fg-note">No registered gateway for this vehicle.</p>:<><section className="panel fg-controls"><label>Diagnostic gateway<select value={selected.id} onChange={(e:ChangeEvent<HTMLSelectElement>)=>setDeviceId(e.target.value)}>{devices.data.map(d=><option key={d.id} value={d.id}>{d.label} · {sourceLabel(d.kind)}{d.revokedAt?' · Revoked':''}</option>)}</select></label></section><Gateway key={selected.id} device={selected} maintenance={maintenance.data?.vehicleId===id?maintenance.data:null} revision={revision}/></>}</>;
}
export default function FaultGraph(){
 const [revision,setRevision]=useState(0),[id,setId]=useState('');
 const vehicles=useRead<Vehicle[]>('/passport/vehicles',revision);
 const chosen=vehicles.data?.find(v=>String(v.vehicleId)===id);
 return <div className="content fg-page"><section className="fg-hero"><div><span className="eyebrow accent">AXON / CONNECTED FAULT INTELLIGENCE</span><h1>Connect the evidence.<br/><em>Investigate the possibilities.</em></h1><p>Explore relationships between reported codes, components, matching observations and recorded inspection tasks.</p></div><svg viewBox="0 0 200 160" aria-hidden="true"><g stroke="#43666e" fill="none" strokeDasharray="4 5">{[35,58,75].map(r=><circle key={r} cx="100" cy="80" r={r}/>)}{[[100,8],[32,42],[168,42],[32,118],[168,118],[100,152]].map(([x,y],i)=><path key={i} d={`M100 80L${x} ${y}`}/>)}</g><circle cx="100" cy="80" r="28" fill="#24454b" stroke="#43d8cb"/><text x="100" y="84" textAnchor="middle" fill="#d1efed" fontSize="13">DTC</text>{[[100,8],[32,42],[168,42],[32,118],[168,118],[100,152]].map(([x,y],i)=><circle key={i} cx={x} cy={y} r="5" fill="#43d8cb"/>)}</svg></section><p className="fg-note">Read-only investigation. A connection is not proof of cause, repair, or vehicle safety. Synthetic signals must not guide real maintenance decisions.</p><section className="panel fg-controls"><label>Registered vehicle<select value={id} onChange={(e:ChangeEvent<HTMLSelectElement>)=>setId(e.target.value)}><option value="">Select vehicle</option>{vehicles.data?.map(v=><option key={v.vehicleId} value={v.vehicleId}>{v.registrationNumber} · {v.brand} {v.model}</option>)}</select></label><button className="secondary" onClick={()=>setRevision(n=>n+1)}>Refresh investigation</button></section>{vehicles.error?<p role="alert" className="fg-note">{vehicles.error}</p>:!vehicles.data?<p role="status">Loading vehicles…</p>:!chosen?<p className="fg-note">Choose a vehicle to start an investigation.</p>:<VehicleInvestigation key={`${chosen.vehicleId}:${revision}`} id={chosen.vehicleId} revision={revision}/>}<footer>AXONDRIVE / FAULT RELATIONSHIPS <span>Recorded associations · Reference guidance · No ECU commands</span></footer></div>;
}
