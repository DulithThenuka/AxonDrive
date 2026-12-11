import { useEffect, useRef, useState, type FormEvent } from 'react';
import { Activity, ArrowRight, Clock3, RefreshCw, ShieldCheck } from 'lucide-react';
import './vehicle-lifecycle.css';

const statuses = ['Available','Assigned','UnderMaintenance','Accident','Inactive','Sold','Retired'] as const;
type Status = typeof statuses[number];
type Event = { id: string; previousStatus: Status; newStatus: Status; reason: string; actorUsername: string; occurredAt: string };
type Lifecycle = { currentStatus: Status; canWrite: boolean; allowedStatuses: Status[]; events: Event[] };
const isStatus = (x: unknown): x is Status => typeof x === 'string' && (statuses as readonly string[]).includes(x);
const isEvent = (x: unknown): x is Event => {
  if (!x || typeof x !== 'object') return false;
  const e = x as Record<string, unknown>;
  return typeof e.id === 'string' && isStatus(e.previousStatus) && isStatus(e.newStatus) &&
    typeof e.reason === 'string' && typeof e.actorUsername === 'string' && typeof e.occurredAt === 'string' && Number.isFinite(Date.parse(e.occurredAt));
};
const isLifecycle = (x: unknown): x is Lifecycle => {
  if (!x || typeof x !== 'object') return false;
  const d = x as Record<string, unknown>;
  return isStatus(d.currentStatus) && typeof d.canWrite === 'boolean' && Array.isArray(d.allowedStatuses) &&
    d.allowedStatuses.every(isStatus) && Array.isArray(d.events) && d.events.every(isEvent);
};
const title = (status: Status) => status === 'UnderMaintenance' ? 'Under maintenance' : status;
const errorText = (error: unknown) => error instanceof Error ? error.message : 'Lifecycle service unavailable.';
class LifecycleError extends Error { constructor(public status: number, message: string) { super(message); } }
async function requireOk(r: Response) {
  if (r.ok) return;
  if (r.status === 401) throw new LifecycleError(401, 'Session expired. Sign in again.');
  if (r.status === 403) throw new LifecycleError(403, 'Your account does not have the required fleet permission.');
  const body: unknown = await r.json().catch(()=>null);
  const message = body && typeof body === 'object' && 'message' in body && typeof body.message === 'string' ? body.message : '';
  throw new LifecycleError(r.status, (r.status === 400 || r.status === 409 || r.status === 404) && message ? message : 'Lifecycle service unavailable. Verify the backend and database migration.');
}
function StatusChip({status}: {status: Status}) {
  return <span className={`vl-status vl-${status.toLowerCase()}`}>{title(status)}</span>;
}
export default function VehicleLifecycle({vehicleId,onChanged}: {vehicleId:number;onChanged:()=>void}) {
  const [data,setData] = useState<Lifecycle|null>(null);
  const [revision,setRevision] = useState(0);
  const [target,setTarget] = useState<Status|''>('');
  const [reason,setReason] = useState('');
  const [confirmed,setConfirmed] = useState(false);
  const [busy,setBusy] = useState(false);
  const [loadError,setLoadError] = useState('');
  const [saveError,setSaveError] = useState('');
  const [notice,setNotice] = useState('');
  const lock = useRef(false);
  const path = `/api/vehicles/${vehicleId}/lifecycle`;
  useEffect(()=>{
    const controller = new AbortController();
    setData(null); setLoadError(''); setTarget(''); setConfirmed(false);
    async function load(){
      try {
        const r = await fetch(path,{credentials:'same-origin',cache:'no-store',signal:controller.signal});
        await requireOk(r);
        const d: unknown = await r.json();
        if (!isLifecycle(d)) throw new Error('Unexpected lifecycle response.');
        if (!controller.signal.aborted) setData(d);
      } catch(e) { if (!controller.signal.aborted) setLoadError(errorText(e)); }
    }
    void load(); return ()=>controller.abort();
  },[path,revision]);
  const refresh = ()=>{setData(null);setTarget('');setConfirmed(false);setRevision(n=>n+1);};
  async function save(event: FormEvent<HTMLFormElement>){
    event.preventDefault();
    if (lock.current || !data?.canWrite || !target || !data.allowedStatuses.includes(target) || reason.trim().length<3 || reason.trim().length>500 || !confirmed) return;
    lock.current=true;setBusy(true);setSaveError('');setNotice('');
    try {
      const csrf = await fetch('/api/auth/csrf',{credentials:'same-origin',cache:'no-store'});
      await requireOk(csrf);
      const {requestToken} = await csrf.json() as {requestToken?:unknown};
      if (typeof requestToken !== 'string' || !requestToken) throw new Error('Security token missing. Retry the request.');
      const response = await fetch(path,{method:'POST',credentials:'same-origin',cache:'no-store',headers:{'Content-Type':'application/json','X-CSRF-TOKEN':requestToken},body:JSON.stringify({expectedStatus:data.currentStatus,newStatus:target,reason:reason.trim()})});
      await requireOk(response);
      setNotice('Lifecycle updated and activity recorded.');setReason('');refresh();onChanged();
    } catch(e) {
      setSaveError(errorText(e));setConfirmed(false);
      // Never automatically repeat a mutation; re-read the latest state first.
      refresh();onChanged();
    } finally {lock.current=false;setBusy(false);}
  }
  return <section className="vl-section" aria-label="Vehicle lifecycle and activity">
    <div className="vl-heading"><div><span className="eyebrow accent">AXON / ASSET LIFECYCLE</span><h2>Operational status &amp; activity</h2><p>Manage the registered vehicle lifecycle. This is not a live vehicle command.</p></div><button className="garage-refresh" type="button" disabled={busy} onClick={()=>{setSaveError('');refresh();onChanged();}}><RefreshCw size={16}/> Refresh</button></div>
    {notice&&<p className="vehicle-save-notice" role="status">{notice}</p>}{saveError&&<p className="ve-error" role="alert">{saveError}</p>}
    {!data?(loadError?<div className="garage-state" role="alert">{loadError}</div>:<p className="garage-state" role="status">Loading lifecycle record…</p>):<div className="vl-grid">
      <section className="panel vl-control"><div className="panel-head"><h2>Lifecycle controls</h2><Activity size={20}/></div><span className="eyebrow">CURRENT STATUS</span><StatusChip status={data.currentStatus}/>
        {!data.canWrite?<p className="vl-hint"><ShieldCheck size={16}/> Read-only fleet access.</p>:!data.allowedStatuses.length?<p className="vl-hint">{data.currentStatus==='Assigned'?'Use the driver assignment workflow to release this vehicle.': 'This is a terminal or unsupported status. No manual transitions are allowed.'}</p>:<form className="vl-form" onSubmit={save}>
          <label>Change to<select required value={target} disabled={busy} onChange={e=>{setTarget(isStatus(e.target.value)?e.target.value:'');setConfirmed(false);}}><option value="">Select a permitted status</option>{data.allowedStatuses.map(s=><option key={s} value={s}>{title(s)}</option>)}</select></label>
          <label>Reason <textarea required minLength={3} maxLength={500} rows={3} disabled={busy} value={reason} placeholder="Why is the vehicle status changing?" onChange={e=>{setReason(e.target.value);setConfirmed(false);}}/></label>
          <small>{reason.length}/500 characters</small>
          {target&&<div className="vl-review"><div><StatusChip status={data.currentStatus}/><ArrowRight size={16}/><StatusChip status={target}/></div>{(target==='Sold'||target==='Retired')&&<p className="vl-warning">This status is permanent in the current workflow. Verify the details before confirming.</p>}<label className="vl-confirm"><input type="checkbox" checked={confirmed} disabled={busy} onChange={e=>setConfirmed(e.target.checked)}/> I confirm this lifecycle change.</label></div>}
          <button className="primary" type="submit" disabled={busy||!target||!confirmed||reason.trim().length<3}>{busy?'Saving…':'Confirm status change'}</button>
        </form>}
      </section>
      <section className="panel vl-history"><div className="panel-head"><div><h2>Activity timeline</h2><small>Latest 100 web lifecycle events</small></div><Clock3 size={20}/></div>
        {data.events.length===0?<div className="vl-empty"><Clock3 size={28}/><h3>No recorded changes yet</h3><p>History begins with the first lifecycle change made in AxonDrive Web.</p></div>:<ol className="vl-timeline">{data.events.map(e=><li key={e.id}><span className="vl-dot"/><div className="vl-event"><div className="vl-event-top"><StatusChip status={e.previousStatus}/><ArrowRight size={15}/><StatusChip status={e.newStatus}/></div><p>{e.reason}</p><small>{e.actorUsername} · <time dateTime={e.occurredAt}>{new Date(e.occurredAt).toLocaleString()}</time></small></div></li>)}</ol>}
        <p className="vl-hint">Legacy desktop and driver assignment changes are not recorded by this timeline yet.</p>
      </section>
    </div>}
  </section>;
}
