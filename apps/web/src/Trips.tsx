import { useEffect, useMemo, useState } from 'react';
import { MapPin, Navigation, Radio, RefreshCw, Route } from 'lucide-react';
import './trips.css';

type Device = {id:string;label:string;kind:string;registrationNumber:string;brand:string;model:string;revokedAt:string|null;lastSeenAt:string|null};
type Trip = {tripId:string;startedAt:string;lastFixAt:string;points:number;distanceMeters:number};
type Point = {ordinal:number;receivedAt:string;latitude:number;longitude:number;sourceKind:string;segmentMeters:number};
const stamp = (v:string) => new Date(v).toLocaleString();
async function get<T>(path:string, signal:AbortSignal):Promise<T>{
 const r=await fetch('/api/connectivity/gps'+path,{signal,credentials:'same-origin',cache:'no-store'});
 if(!r.ok)throw new Error(r.status===401?'Session expired. Sign in again.':r.status===403?'Administrator access required.':r.status===404?'Device or trip no longer available.':'GPS service unavailable.');
 return r.json() as Promise<T>;
}
const deltaLon=(a:number,b:number)=>((a-b+540)%360)-180;
function distance(a:Point,b:Point){const r=Math.PI/180;const h=Math.sin((b.latitude-a.latitude)*r/2)**2+Math.cos(a.latitude*r)*Math.cos(b.latitude*r)*Math.sin(deltaLon(b.longitude,a.longitude)*r/2)**2;return 6371000*2*Math.asin(Math.sqrt(Math.max(0,Math.min(1,h))));}
function RoutePlot({points,index,radius,zoom}:{points:Point[];index:number;radius:number;zoom:number}){
 const first=points[0];
 const coords=points.map(p=>({x:deltaLon(p.longitude,first.longitude)*111195*Math.max(0.0001,Math.cos(first.latitude*Math.PI/180)),y:(p.latitude-first.latitude)*111195}));
 const xs=coords.map(p=>p.x),ys=coords.map(p=>p.y);
 const minX=Math.min(...xs,-radius),maxX=Math.max(...xs,radius),minY=Math.min(...ys,-radius),maxY=Math.max(...ys,radius);
 const scale=Math.min(620/Math.max(20,maxX-minX),300/Math.max(20,maxY-minY))*zoom;
 const centerX=(maxX+minX)/2,centerY=(maxY+minY)/2;
 const xy=(p:{x:number;y:number})=>[340+(p.x-centerX)*scale,190-(p.y-centerY)*scale];
 const line=(c:typeof coords)=>c.map(p=>xy(p).join(',')).join(' ');
 const [x,y]=xy(coords[index]),[fx,fy]=xy(coords[0]);
 return <svg viewBox="0 0 680 380" role="img" aria-label="Coordinate plot of recorded GPS positions, not a street map" className="gps-map">
 <defs><pattern id="gps-grid" width="34" height="34" patternUnits="userSpaceOnUse"><path d="M34 0H0V34" stroke="#2b434d" fill="none" strokeWidth=".7"/></pattern></defs>
 <rect width="680" height="380" fill="#0c1720"/><rect width="680" height="380" fill="url(#gps-grid)"/>
 {radius>0&&<circle cx={fx} cy={fy} r={radius*scale} stroke="#e8b66b" strokeDasharray="5 5" fill="#e8b66b" fillOpacity=".06"/>}
 <polyline points={line(coords)} stroke="#52717c" strokeWidth="3" fill="none" strokeLinejoin="round"/>
 <polyline points={line(coords.slice(0,index+1))} stroke="#43d8cb" strokeWidth="3" fill="none" strokeLinejoin="round"/>
 <circle cx={fx} cy={fy} r="5" fill="#c8dcdf"/><circle cx={x} cy={y} r="12" fill="#43d8cb" fillOpacity=".18"/><circle cx={x} cy={y} r="6" fill="#43d8cb" stroke="#d6fcf7"/>
 <g fill="#a9c6ca" fontSize="12"><text x="16" y="23">GPS FIXES / LOCAL PROJECTION</text><text x="650" y="23" textAnchor="end">↑ N</text><text x="16" y="365">{Math.round(100/scale)} m per 100 plot units</text></g>
 </svg>;
}
export default function Trips(){
 const [devices,setDevices]=useState<Device[]>([]),[device,setDevice]=useState(''),[tripRows,setTrips]=useState<{device:string;rows:Trip[]}>({device:'',rows:[]}),[trip,setTrip]=useState(''),[pointRows,setPoints]=useState<{key:string;rows:Point[]}>({key:'',rows:[]}),[error,setError]=useState(''),[loaded,setLoaded]=useState(false),[tick,setTick]=useState(0),[follow,setFollow]=useState(true),[cursor,setCursor]=useState(0),[playing,setPlaying]=useState(false),[radius,setRadius]=useState(0),[zoom,setZoom]=useState(1);
 const trips=tripRows.device===device?tripRows.rows:[];
 const points=pointRows.key===`${device}/${trip}`&&trips.some(t=>t.tripId===trip)?pointRows.rows:[];
 useEffect(()=>{const t=window.setInterval(()=>setTick(x=>x+1),5000);return()=>window.clearInterval(t);},[]);
 useEffect(()=>{const c=new AbortController();get<Device[]>('/devices',c.signal).then(rows=>{if(c.signal.aborted)return;setDevices(rows);setDevice(old=>rows.some(d=>d.id===old)?old:rows[0]?.id??'');setLoaded(true);setError('');}).catch(e=>{if(!c.signal.aborted){setDevices([]);setDevice('');setTrips({device:'',rows:[]});setPoints({key:'',rows:[]});setError(String(e.message));setLoaded(true);}});return()=>c.abort();},[tick]);
 useEffect(()=>{if(!device){setTrips({device:'',rows:[]});setTrip('');return;}const c=new AbortController();get<Trip[]>(`/devices/${device}/trips`,c.signal).then(rows=>{if(c.signal.aborted)return;setTrips({device,rows});setTrip(old=>rows.some(t=>t.tripId===old)?old:rows[0]?.tripId??'');}).catch(e=>{if(!c.signal.aborted){setTrips({device:'',rows:[]});setTrip('');setPoints({key:'',rows:[]});setError(String(e.message));}});return()=>c.abort();},[device,tick]);
 useEffect(()=>{if(!device||!trip){setPoints({key:'',rows:[]});return;}const c=new AbortController();get<Point[]>(`/devices/${device}/trips/${trip}`,c.signal).then(rows=>{if(!c.signal.aborted)setPoints({key:`${device}/${trip}`,rows});}).catch(e=>{if(!c.signal.aborted){setPoints({key:'',rows:[]});setError(String(e.message));}});return()=>c.abort();},[device,trip,tick]);
 useEffect(()=>{if(!playing)return;const t=window.setInterval(()=>setCursor(x=>Math.min(x+1,Math.max(0,points.length-1))),400);return()=>window.clearInterval(t);},[playing,points.length]);
 const index=follow?points.length-1:Math.min(cursor,points.length-1),current=points[index];
 useEffect(()=>{if(playing&&cursor>=points.length-1)setPlaying(false);},[playing,cursor,points.length]);
 const selected=devices.find(d=>d.id===device),summary=trips.find(t=>t.tripId===trip);
 const traveled=useMemo(()=>points.slice(0,index+1).reduce((n,p)=>n+p.segmentMeters,0),[points,index]);
 const reset=()=>{setPoints({key:'',rows:[]});setCursor(0);setPlaying(false);setFollow(true);setZoom(1);};
 return <div className="content gps-page"><section className="gps-hero"><div><span className="eyebrow accent">AXON / GEOSPATIAL INTELLIGENCE</span><h1>Every journey.<br/><em>In perspective.</em></h1><p>Authenticated GPS fixes, recorded movement segments and journey replay.</p></div><Navigation size={76}/></section>
 {error&&<p role="alert" className="gps-notice">{error}</p>}
 {!loaded?<p role="status">Loading tracking devices…</p>:<><section className="panel gps-controls"><label>Tracking device<select value={device} onChange={e=>{reset();setTrips({device:'',rows:[]});setTrip('');setDevice(e.target.value);}}><option value="">Select device</option>{devices.map(d=><option key={d.id} value={d.id}>{d.registrationNumber} · {d.label}{d.revokedAt?' (revoked)':''}</option>)}</select></label><label>Recorded movement segment<select value={trip} onChange={e=>{reset();setTrip(e.target.value);}}><option value="">Select segment</option>{trips.map(t=><option key={t.tripId} value={t.tripId}>{stamp(t.startedAt)} · {t.points} fixes</option>)}</select></label><button className="secondary" onClick={()=>setTick(x=>x+1)}><RefreshCw size={16}/> Refresh</button></section>
 {selected&&<p className="gps-notice"><Radio size={16}/> {selected.kind==='Simulator'?'SIMULATED GPS · NOT REAL LOCATION':'DEVICE-REPORTED GPS · NOT INDEPENDENTLY VERIFIED'} · {selected.brand} {selected.model}{selected.revokedAt?' · Revoked device':''}</p>}
 {current&&summary&&points.length?<><div className="gps-metrics"><section className="panel"><span>Recorded distance estimate</span><strong>{(summary.distanceMeters/1000).toFixed(2)} km</strong></section><section className="panel"><span>Received fixes</span><strong>{summary.points}</strong></section><section className="panel"><span>Segment duration</span><strong>{Math.max(0,Math.round((Date.parse(summary.lastFixAt)-Date.parse(summary.startedAt))/1000))} s</strong></section></div><section className="panel gps-plot"><div className="gps-heading"><h2><Route size={20}/> Movement trail</h2><span>{Date.now()-Date.parse(points[points.length-1].receivedAt)>45000?'Last known GPS':'Recent GPS fix'}</span></div><RoutePlot points={points} index={index} radius={radius} zoom={zoom}/><div className="gps-controls"><label>Zoom<input type="range" min={1} max={4} step={0.25} value={zoom} onChange={e=>setZoom(Number(e.target.value))}/></label><label>Geofence preview (metres)<select value={radius} onChange={e=>setRadius(Number(e.target.value))}>{[0,100,250,500,1000].map(n=><option key={n} value={n}>{n===0?'Off':n+' m around first fix'}</option>)}</select></label></div><p className="muted">Coordinate plot only; no street tiles or road matching. {radius>0?(distance(points[0],current)<=radius?'Replay fix is inside preview circle.':'Replay fix is outside preview circle.'):'Geofence preview is off.'} No persistent geofence alerts.</p></section><section className="panel gps-replay"><h2>Journey replay</h2><label>Fix {index+1} of {points.length}<input type="range" min={0} max={Math.max(0,points.length-1)} value={index} onChange={e=>{setFollow(false);setPlaying(false);setCursor(Number(e.target.value));}}/></label><div className="gps-controls"><button className="secondary" disabled={points.length<2} onClick={()=>{if(playing){setPlaying(false);return;}setFollow(false);setCursor(follow||index===points.length-1?0:index);setPlaying(true);}}>{playing?'Pause replay':'Play replay'}</button><button className="secondary" onClick={()=>{setPlaying(false);setFollow(true);}}>Follow latest</button></div><p><MapPin size={16}/> {current.latitude.toFixed(6)}, {current.longitude.toFixed(6)}</p><p>{stamp(current.receivedAt)} · {(traveled/1000).toFixed(2)} km through this fix</p><p className="muted">Replay uses fixed visual steps, not original driving speed. A new segment starts after a gap, implausible jump or 1,000 fixes; segments are not verified ignition-based trips.</p></section></>:<p className="gps-notice">{devices.length?'No GPS fixes in the selected segment. Start a newly paired simulator after applying the migration.':'No eligible paired devices. Provision an unallocated test vehicle first.'}</p>}</>}
 <footer>AXONDRIVE / TRIP INTELLIGENCE <span>Administrator-only · Received GPS fixes · Auto-refresh 5s</span></footer></div>;
}
