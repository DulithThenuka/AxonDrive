import { lazy, Suspense, useEffect, useRef, useState, Component, type ReactNode } from 'react';
const DigitalTwin = lazy(() => import('./DigitalTwin'));
class TwinLoadBoundary extends Component<{children:ReactNode},{failed:boolean}>{
 state={failed:false};
 static getDerivedStateFromError(){return {failed:true};}
 render(){return this.state.failed?<p className="tl-state" role="alert">3D module could not load. Close the inspection studio or reload the page. The 2D schematic remains available.</p>:this.props.children;}
}
import { HubConnectionBuilder, HttpTransportType, LogLevel } from '@microsoft/signalr';
import { Activity, Battery, CarFront, Gauge, Radio, RefreshCw, Thermometer } from 'lucide-react';
import './telemetry.css';

type Values = {speedKph:number|null;engineRpm:number|null;coolantCelsius:number|null;batteryVolts:number|null};
type Device = Values & {id:string;vehicleId:number;label:string;kind:string;vehicle:string;pairedAt:string|null;revokedAt:string|null;lastSeenAt:string|null;lastSampleAt:string|null;lastSequence:number};
type Sample = Values & {sequence:number;receivedAt:string;sourceKind:string};
type Registry = {serverTime:string;devices:Device[]};
type History = {serverTime:string;hours:number;truncated:boolean;samples:Sample[]};
const metrics = [
 {key:'speedKph',label:'Road speed',unit:'km/h',max:400,icon:Gauge},
 {key:'engineRpm',label:'Engine speed',unit:'RPM',max:20000,icon:Activity},
 {key:'coolantCelsius',label:'Coolant temperature',unit:'°C',max:200,icon:Thermometer},
 {key:'batteryVolts',label:'Battery voltage',unit:'V',max:60,icon:Battery},
] as const;
const stamp=(s:string|null)=>s?new Date(s).toLocaleString():'Not received';
const number=(x:number|null|undefined)=>x==null||!Number.isFinite(x)?'—':x.toLocaleString(undefined,{maximumFractionDigits:2});
async function read<T>(path:string,signal:AbortSignal):Promise<T>{
 const r=await fetch(`/api/telemetry${path}`,{signal,credentials:'same-origin',cache:'no-store',headers:{Accept:'application/json'}});
 if(!r.ok)throw new Error(r.status===401?'Session expired. Sign in again.':r.status===403?'System administrator access required.':r.status===404?'Device is no longer visible. Refresh the device list.':'Telemetry API unavailable.');
 return r.json() as Promise<T>;
}
function Trend({samples,metric,from,to}:{samples:Sample[];metric:typeof metrics[number];from:number;to:number}){
 const values=samples.map(s=>s[metric.key]).filter((v):v is number=>v!=null&&Number.isFinite(v));
 if(!values.length)return <section className="panel tl-trend"><h3>{metric.label}</h3><p className="muted">No samples for this signal in the selected window.</p></section>;
 const low=Math.min(...values),high=Math.max(...values),pad=Math.max((high-low)*.12,Math.abs(high)*.02,.1),min=low-pad,max=high+pad;
 const x=(s:Sample)=>48+Math.max(0,Math.min(1,(Date.parse(s.receivedAt)-from)/Math.max(1,to-from)))*292;
 const y=(v:number)=>98-(v-min)/(max-min)*78;
 let previous:Sample|null=null;let path='';
 for(const s of samples){const v=s[metric.key];if(v==null||!Number.isFinite(v)){previous=null;continue;}const gap=previous===null||Date.parse(s.receivedAt)-Date.parse(previous.receivedAt)>45000;path+=`${gap?'M':'L'}${x(s).toFixed(2)} ${y(v).toFixed(2)} `;previous=s;}
 return <section className="panel tl-trend"><div className="tl-row"><h3>{metric.label}</h3><span className="muted">{metric.unit}</span></div><svg viewBox="0 0 354 122" role="img" aria-label={`${metric.label} trend, minimum ${number(low)}, maximum ${number(high)} ${metric.unit}`}><g stroke="#31444e" strokeDasharray="3 4">{[20,59,98].map(v=><line key={v} x1="48" y1={v} x2="340" y2={v}/>)}</g><g fill="#a3bac2" fontSize="9"><text x="3" y="24">{number(max)}</text><text x="3" y="62">{number((min+max)/2)}</text><text x="3" y="101">{number(min)}</text></g><path d={path} fill="none" stroke="#43d8cb" strokeWidth="1.8" strokeLinejoin="round"/>{samples.map(s=>s[metric.key]==null?null:<circle key={s.sequence} cx={x(s)} cy={y(s[metric.key]!)} r={samples.length<100?2:1} fill="#43d8cb"/>)}<g fill="#a3bac2" fontSize="9"><text x="48" y="116">{new Date(from).toLocaleTimeString([], {hour:'2-digit',minute:'2-digit'})}</text><text x="340" y="116" textAnchor="end">{new Date(to).toLocaleTimeString([], {hour:'2-digit',minute:'2-digit'})}</text></g></svg><p className="muted">Min {number(low)} · Max {number(high)} · {values.length} readings</p></section>;
}
function Schematic({device}:{device:Device}){
 return <section className="panel tl-twin"><div className="tl-row"><div><span className="eyebrow accent">SIGNAL MAP / 01</span><h2>Connected vehicle schematic</h2></div><CarFront size={24}/></div><svg viewBox="0 0 340 240" role="img" aria-label="Generic vehicle schematic with engine and battery readings"><g stroke="#34525b" fill="none" strokeDasharray="4 5"><circle cx="170" cy="120" r="100"/><circle cx="170" cy="120" r="83"/><path d="M170 6V234M8 120H332"/></g><g stroke="#86adb7" fill="#1a303a" strokeWidth="1.5"><rect x="109" y="28" width="122" height="184" rx="45"/><rect x="99" y="60" width="16" height="37" rx="4"/><rect x="225" y="60" width="16" height="37" rx="4"/><rect x="99" y="146" width="16" height="37" rx="4"/><rect x="225" y="146" width="16" height="37" rx="4"/><path d="M127 100Q170 80 213 100L205 145H135Z" fill="#0b151d"/><rect x="143" y="46" width="54" height="34" rx="4" stroke="#43d8cb"/><rect x="183" y="165" width="27" height="23" rx="3" stroke="#43d8cb"/></g><g stroke="#43d8cb" fill="none"><path d="M143 63H67L45 45M197 63H270L292 45M210 176H280L300 193"/></g><g fill="#cbe4e5" fontSize="11"><text x="8" y="24">ENGINE RPM</text><text x="8" y="38">{number(device.engineRpm)}</text><text x="332" y="24" textAnchor="end">COOLANT</text><text x="332" y="38" textAnchor="end">{number(device.coolantCelsius)} °C</text><text x="332" y="208" textAnchor="end">BATTERY</text><text x="332" y="222" textAnchor="end">{number(device.batteryVolts)} V</text></g></svg><p className="muted">Generic 2D schematic · Not model-specific · Latest accepted readings, not a diagnosis.</p></section>;
}
export default function Telemetry(){
 const [registry,setRegistry]=useState<Registry|null>(null),[history,setHistory]=useState<History|null>(null),[selected,setSelected]=useState(''),[hours,setHours]=useState(1),[error,setError]=useState(''),[stream,setStream]=useState('Connecting'),[retry,setRetry]=useState(0);
 const [showTwin,setShowTwin]=useState(false);
 const [coolantLimit,setCoolantLimit]=useState('110'),[voltageLimit,setVoltageLimit]=useState('11.5');
 const reload=useRef<()=>void>(()=>{});
 useEffect(()=>{let alive=true;let connection:ReturnType<HubConnectionBuilder['build']>|null=null;const c=new AbortController();
  async function connect(){try{
   // Negotiation and transport mutations use the same browser CSRF protection as other API routes.
   const response=await fetch('/api/auth/csrf',{signal:c.signal,credentials:'same-origin',cache:'no-store'});if(!response.ok)throw new Error('CSRF unavailable');
   const {requestToken}=await response.json() as {requestToken?:string};if(!requestToken||!alive)throw new Error('CSRF missing');
   const hub=new HubConnectionBuilder().withUrl('/api/telemetry/live',{transport:HttpTransportType.LongPolling,headers:{'X-CSRF-TOKEN':requestToken},withCredentials:true}).withAutomaticReconnect().configureLogging(LogLevel.Warning).build();connection=hub;
   hub.on('TelemetryChanged',()=>{if(alive)reload.current();});hub.onreconnecting(()=>{if(alive)setStream('Reconnecting · polling');});hub.onreconnected(()=>{if(alive){setStream('SignalR connected');reload.current();}});hub.onclose(()=>{if(alive)setStream('Polling fallback');});
   await hub.start();if(alive){setStream('SignalR connected');reload.current();}else await hub.stop();
  }catch{if(alive)setStream('Polling fallback');}}
  void connect();return()=>{alive=false;c.abort();if(connection)void connection.stop().catch(()=>{});};
 },[retry]);
 useEffect(()=>{let alive=true,pending=false;const c=new AbortController();setHistory(null);setError('');
  async function refresh(){if(pending||!alive)return;pending=true;try{
   const data=await read<Registry>('/devices',c.signal);if(!Array.isArray(data.devices))throw new Error('Invalid device response.');if(!alive)return;
   setRegistry(data);
   if(!selected||!data.devices.some(d=>d.id===selected)){setHistory(null);setSelected(data.devices[0]?.id??'');setError('');return;}
   const series=await read<History>(`/devices/${encodeURIComponent(selected)}/history?hours=${hours}`,c.signal);if(!Array.isArray(series.samples))throw new Error('Invalid history response.');if(alive){setHistory(series);setError('');}
  }catch(e){if(alive){setRegistry(null);setHistory(null);setError(e instanceof Error?e.message:'Unable to load telemetry.');}}finally{pending=false;}}
  reload.current=()=>void refresh();void refresh();const timer=window.setInterval(()=>void refresh(),10000);
  return()=>{alive=false;c.abort();clearInterval(timer);reload.current=()=>{};};
 },[selected,hours,retry]);
 const d=registry?.devices.find(x=>x.id===selected);const time=registry?Date.parse(registry.serverTime):0;const age=d?.lastSeenAt?Math.max(0,(time-Date.parse(d.lastSeenAt))/1000):Infinity;
 const status=!d?'No device':d.revokedAt?'Revoked':!d.pairedAt?'Not paired':age<=45?'Online':'Offline';
 const fresh=!!d?.lastSampleAt&&status==='Online'&&time-Date.parse(d.lastSampleAt)<=45000;
 const alerts=d&&fresh?[d.coolantCelsius!=null&&coolantLimit.trim()&&Number.isFinite(Number(coolantLimit))&&d.coolantCelsius>=Number(coolantLimit)?'Coolant meets the configured high threshold.':null,d.batteryVolts!=null&&voltageLimit.trim()&&Number.isFinite(Number(voltageLimit))&&d.batteryVolts<Number(voltageLimit)?'Battery voltage is below the configured threshold.':null].filter(Boolean):[];
 const to=history?Date.parse(history.serverTime):0;
 return <div className="content tl-page"><section className="tl-hero"><div><span className="eyebrow accent">AXON / SIGNAL INTELLIGENCE</span><h1>Signals.<br/><em>In motion.</em></h1><p>Authenticated device readings, historical trends and a connected vehicle schematic.</p></div><Activity size={84}/></section><div className="tl-row tl-controls"><span className="tl-stream"><Radio size={16}/> {stream}</span><button className="secondary" onClick={()=>setRetry(n=>n+1)}><RefreshCw size={16}/> Reconnect &amp; refresh</button></div>{error?<p className="tl-state" role="alert">{error}</p>:!registry?<p className="tl-state" role="status">Loading telemetry devices…</p>:!registry.devices.length?<p className="tl-state">No eligible devices. Return to the registry and provision a simulator on an unallocated vehicle.</p>:<><section className="panel tl-select"><label>Signal source<select value={selected} onChange={e=>{setHistory(null);setSelected(e.target.value);}}>{registry.devices.map(item=><option key={item.id} value={item.id}>{item.vehicle} · {item.label} · {item.kind}</option>)}</select></label><label>History window<select value={hours} onChange={e=>{setHistory(null);setHours(Number(e.target.value));}}><option value="1">Last hour</option><option value="6">Last 6 hours</option><option value="24">Last 24 hours</option></select></label></section>{d&&<><section className="panel tl-source"><div className="tl-row"><div><span className="eyebrow accent">{d.kind==='Simulator'?'SYNTHETIC / SIMULATOR':'UNVERIFIED DEVICE DATA'}</span><h2>{d.vehicle}</h2><p className="muted">{d.label} · {d.kind}</p></div><strong className={status==='Online'?'tl-online':'tl-muted'}>{status}</strong></div><p className="muted">Last contact: {stamp(d.lastSeenAt)} · Last telemetry: {stamp(d.lastSampleAt)}</p><p className={fresh?'tl-online':'tl-muted'}>{fresh?'Fresh sample within 45 seconds.':'No fresh sample. Any values below are last-known, not live.'}</p></section><div className="tl-metrics">{metrics.map(m=><section className="panel tl-metric" key={m.key}><div className="tl-row"><span>{m.label}</span><m.icon size={19}/></div><div><strong>{number(d[m.key])}</strong> <small>{m.unit}</small></div><div className="tl-track"><i style={{width:`${Math.max(0,Math.min(100,(d[m.key]??0)/m.max*100))}%`}}/></div><small>Gateway range indicator · not a health score</small></section>)}</div><section className="panel tl-row tl-twin-launch" style={{marginBottom:16}}><div><span className="eyebrow accent">DIGITAL TWIN / 3D</span><h2>Vehicle inspection studio</h2><p className="muted">Explore the selected vehicle’s reported signals in a generic 3D schematic.</p></div><button type="button" className="secondary tl-twin-toggle" aria-pressed={showTwin} onClick={()=>setShowTwin(v=>!v)}>{showTwin?'Close 3D inspection':'Open 3D inspection'}</button></section>{showTwin&&<TwinLoadBoundary><Suspense fallback={<p className="tl-state" role="status">Loading 3D inspection engine…</p>}><DigitalTwin key={d.id} device={d} fresh={fresh} status={status} coolantLimit={coolantLimit} voltageLimit={voltageLimit}/></Suspense></TwinLoadBoundary>}<div className="tl-split"><Schematic device={d}/><section className="panel tl-threshold"><span className="eyebrow accent">LOCAL WATCH RULES</span><h2>Signal threshold indicators</h2><label>High coolant threshold (°C)<input type="number" min="-60" max="200" step="1" value={coolantLimit} onChange={e=>setCoolantLimit(e.target.value)}/></label><label>Low voltage threshold (V)<input type="number" min="0" max="60" step="0.1" value={voltageLimit} onChange={e=>setVoltageLimit(e.target.value)}/></label>{!fresh?<p className="muted">Waiting for fresh telemetry.</p>:alerts.length?alerts.map(a=><p className="tl-warning" key={a}>{a}</p>):<p className="muted">No configured threshold crossed in the latest sample.</p>}<p className="muted">Illustrative browser-only rules, not manufacturer limits or diagnostic alerts. Not persisted.</p></section></div><div className="tl-row"><h2>Historical signal trends</h2><span className="muted">{history?`${history.samples.length} samples`:'Loading history…'}</span></div>{history?.truncated&&<p className="tl-state">Showing the most recent 1,000 samples in this window. Older samples are retained in SQL Server.</p>}{history&&!history.samples.length?<p className="tl-state">No history yet. Only samples received after Phase 08 are recorded.</p>:history&&<div className="tl-charts">{metrics.map(metric=><Trend key={metric.key} metric={metric} samples={history.samples} from={to-hours*3600000} to={to}/>)}</div>}</>}</>}<footer>AXONDRIVE / TELEMETRY <span>Read-only monitoring · No vehicle commands</span></footer></div>;
}
