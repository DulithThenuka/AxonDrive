import { useState, useRef, type FormEvent } from 'react';
import { ArrowLeft, ArrowRight, CarFront, Check, Fingerprint, Gauge, Layers, ShieldCheck } from 'lucide-react';
import './vehicle-editor.css';

type Lookup = { id: number; name: string };
export type VehicleLookups = { branches: Lookup[]; vehicleTypes: Lookup[] };
type Row = Record<string, unknown>;
const fuelTypes = ['Petrol','Diesel','Hybrid','Electric'] as const;
const transmissions = ['Manual','Automatic'] as const;
const stages = ['Identity','Specifications','Operations','Review'];
const validLookups = (x: unknown): x is Lookup[] => Array.isArray(x) && x.every(y => y && Number.isSafeInteger(y.id) && y.id > 0 && typeof y.name === 'string');
export async function getVehicleLookups(signal: AbortSignal): Promise<VehicleLookups> {
  const r = await fetch('/api/vehicles/lookups', { credentials:'same-origin', cache:'no-store', signal });
  if (r.status === 403) throw new Error('Read-only access. Registration requires fleet write permission.');
  if (r.status === 401) throw new Error('Session expired. Sign in again.');
  if (!r.ok) throw new Error('Registration options unavailable. Refresh the registry to retry.');
  const d = await r.json();
  if (!d || !validLookups(d.branches) || !validLookups(d.vehicleTypes)) throw new Error('Unexpected registration options.');
  return d;
}
const text = (value: unknown) => typeof value === 'string' || typeof value === 'number' ? String(value) : '';
const numberEnum = (value: unknown, options: readonly string[]) => {
  const v = text(value); const index = options.findIndex(x=>x.toLowerCase()===v.toLowerCase());
  return index >= 0 ? String(index+1) : /^[1-9]\d*$/.test(v) && Number(v)<=options.length ? v : '';
};
function initialForm(row: Row | null) {
  const r = row ?? {};
  return { registrationNumber:text(r.registrationNumber), vin:text(r.vin), engineNumber:text(r.engineNumber),
    brand:text(r.brand), model:text(r.model), manufacturingYear:row?text(r.manufacturingYear):String(new Date().getUTCFullYear()),
    fuelType:row?numberEnum(r.fuelType,fuelTypes):'', transmission:row?numberEnum(r.transmission,transmissions):'', color:text(r.color),
    vehicleTypeId:text(r.vehicleTypeId), branchId:text(r.branchId), currentMileage:row?text(r.currentMileage):'0',
    purchaseDate:text(r.purchaseDate).slice(0,10), purchasePrice:text(r.purchasePrice) };
}
type Fields = ReturnType<typeof initialForm>;
const numeric = (s:string) => s.trim()!=='' && Number.isFinite(Number(s));
const positiveId = (s:string) => Number.isSafeInteger(Number(s)) && Number(s)>0;
function validate(f:Fields,l:VehicleLookups,step:number):string {
  if(step===0 && (!f.registrationNumber.trim() || !f.brand.trim() || !f.model.trim())) return 'Enter a registration number, manufacturer and model.';
  if(step===1 && (!numeric(f.manufacturingYear)||!Number.isInteger(Number(f.manufacturingYear))||Number(f.manufacturingYear)<1900||Number(f.manufacturingYear)>new Date().getUTCFullYear()+1)) return 'Enter a valid manufacturing year.';
  if(step===1 && (!fuelTypes[Number(f.fuelType)-1]||!transmissions[Number(f.transmission)-1])) return 'Choose a supported fuel and transmission type.';
  if(step===2 && (!positiveId(f.vehicleTypeId)||!l.vehicleTypes.some(x=>x.id===Number(f.vehicleTypeId))||!positiveId(f.branchId)||!l.branches.some(x=>x.id===Number(f.branchId)))) return 'Choose an existing vehicle type and branch.';
  if(step===2 && (!numeric(f.currentMileage)||Number(f.currentMileage)<0)) return 'Enter a non-negative odometer reading.';
  if(step===2 && f.purchasePrice!=='' && (!numeric(f.purchasePrice)||Number(f.purchasePrice)<0)) return 'Enter a non-negative purchase price or leave it blank.';
  return '';
}
const optional = (s:string) => s.trim() || null;
async function persist(f:Fields,initial:Row|null) {
  const tokenResponse = await fetch('/api/auth/csrf',{credentials:'same-origin',cache:'no-store'});
  if(!tokenResponse.ok) throw new Error('Could not obtain a security token. Sign in again if needed.');
  const {requestToken} = await tokenResponse.json() as {requestToken?:string};
  if(!requestToken) throw new Error('Security token missing.');
  const id = initial ? Number(initial.vehicleId) : null;
  if(initial && (!Number.isSafeInteger(id)||Number(id)<=0)) throw new Error('Invalid vehicle ID.');
  const payload = { ...(initial?{vehicleId:id}:{}), registrationNumber:f.registrationNumber.trim(),brand:f.brand.trim(),model:f.model.trim(),
    vin:optional(f.vin),engineNumber:optional(f.engineNumber),color:optional(f.color), manufacturingYear:Number(f.manufacturingYear),
    fuelType:Number(f.fuelType), transmission:Number(f.transmission), vehicleTypeId:Number(f.vehicleTypeId),branchId:Number(f.branchId),
    currentMileage:Number(f.currentMileage),purchasePrice:f.purchasePrice===''?null:Number(f.purchasePrice),
    purchaseDate:f.purchaseDate?(initial&&text(initial.purchaseDate).slice(0,10)===f.purchaseDate?text(initial.purchaseDate):`${f.purchaseDate}T00:00:00`):null };
  let r:Response;
  try {r=await fetch('/api/vehicles',{method:initial?'PUT':'POST',credentials:'same-origin',cache:'no-store',headers:{'Content-Type':'application/json','X-CSRF-TOKEN':requestToken},body:JSON.stringify(payload)});}
  catch {throw new Error('Connection interrupted. The save result is unknown; check the registry before retrying.');}
  if(r.status===401) throw new Error('Session expired. Sign in again.');
  if(r.status===403) throw new Error('Your account does not have vehicle write permission.');
  if(!r.ok){const data=await r.json().catch(()=>null);throw new Error(r.status===400&&typeof data?.message==='string'?data.message:'Save failed. Check the registry and backend before retrying.');}
}
export default function VehicleEditor({initial,lookups,onCancel,onSaved}:{initial:Row|null;lookups:VehicleLookups;onCancel:()=>void;onSaved:(message:string)=>void}) {
  const [f,setF]=useState(()=>initialForm(initial));const [step,setStep]=useState(0);const [error,setError]=useState('');const [busy,setBusy]=useState(false);const saving=useRef(false);
  const update=(key:keyof Fields,value:string)=>{setF(old=>({...old,[key]:value}));setError('');};
  const input=(key:keyof Fields,label:string,opts:{required?:boolean;type?:string;min?:number;max?:number;step?:string;placeholder?:string}={})=><label className="ve-field" key={key}><span>{label}{opts.required?' *':''}</span><input value={f[key]} onChange={e=>update(key,e.target.value)} {...opts} disabled={busy}/></label>;
  const select=(key:keyof Fields,label:string,options:Lookup[])=><label className="ve-field"><span>{label} *</span><select required value={f[key]} onChange={e=>update(key,e.target.value)} disabled={busy}><option value="">Select {label.toLowerCase()}</option>{options.map(o=><option key={o.id} value={o.id}>{o.name}</option>)}</select></label>;
  const lookupLabel=(options:Lookup[],value:string)=>options.find(x=>x.id===Number(value))?.name||'Not selected';
  async function submit(e:FormEvent<HTMLFormElement>){e.preventDefault();if(saving.current)return;setError('');if(step<3){const msg=validate(f,lookups,step);if(msg){setError(msg);return;}setStep(step+1);return;}
    for(let i=0;i<3;i++){const msg=validate(f,lookups,i);if(msg){setStep(i);setError(msg);return;}}
    saving.current=true;setBusy(true);try{await persist(f,initial);onSaved(initial?'Vehicle updated successfully.':'Vehicle registered successfully.');}catch(e){setError(e instanceof Error?e.message:'Unable to save vehicle.');}finally{saving.current=false;setBusy(false);}}
  const review=[['Registration',f.registrationNumber],['VIN',f.vin],['Engine number',f.engineNumber],['Manufacturer',f.brand],['Model',f.model],['Year',f.manufacturingYear],['Fuel',fuelTypes[Number(f.fuelType)-1]],['Transmission',transmissions[Number(f.transmission)-1]],['Color',f.color],['Vehicle type',lookupLabel(lookups.vehicleTypes,f.vehicleTypeId)],['Branch',lookupLabel(lookups.branches,f.branchId)],['Odometer',`${f.currentMileage} km`],['Purchase date',f.purchaseDate],['Purchase price',f.purchasePrice]];
  return <section className="ve-workspace"><button type="button" className="garage-back" disabled={busy} onClick={onCancel}><ArrowLeft size={17}/> {initial?'Back to passport':'Back to garage'}</button><div className="ve-hero"><div><span className="eyebrow accent">AXON / ASSET ONBOARDING</span><h1>{initial?'Refine your asset.':'Register your vehicle.'}</h1><p>{initial?'Update the registered specifications. Vehicle lifecycle status remains unchanged.':'Create a real vehicle record in your fleet registry.'}</p></div><div className="ve-emblem"><CarFront size={52} strokeWidth={1}/><span>ASSET / {initial?text(initial.vehicleId):'NEW'}</span></div></div>
    <ol className="ve-steps" aria-label="Registration progress">{stages.map((s,i)=><li key={s} className={i===step?'current':i<step?'complete':''} aria-current={i===step?'step':undefined}><span>{i<step?<Check size={17}/>:String(i+1).padStart(2,'0')}</span><strong>{s}</strong></li>)}</ol>
    <form className="ve-form" onSubmit={submit}><div className="ve-form-head"><div><span className="eyebrow accent">STEP {step+1} / 04</span><h2>{['Vehicle identity','Technical specifications','Operational information','Review and confirm'][step]}</h2></div>{step===0?<Fingerprint/>:step===1?<Gauge/>:step===2?<Layers/>:<ShieldCheck/>}</div>
    {step===0&&<div className="ve-grid">{input('brand','Manufacturer',{required:true,placeholder:'Toyota'})}{input('model','Model',{required:true,placeholder:'Corolla'})}{input('registrationNumber','Registration number',{required:true,placeholder:'CAA-2045'})}{input('vin','VIN')}{input('engineNumber','Engine number')}{input('color','Color')}</div>}
    {step===1&&<div className="ve-grid">{input('manufacturingYear','Manufacturing year',{required:true,type:'number',min:1900,max:new Date().getUTCFullYear()+1,step:'1'})}{select('fuelType','Fuel type',fuelTypes.map((name,i)=>({id:i+1,name})))}{select('transmission','Transmission',transmissions.map((name,i)=>({id:i+1,name})))}</div>}
    {step===2&&<div className="ve-grid">{select('vehicleTypeId','Vehicle type',lookups.vehicleTypes)}{select('branchId','Branch',lookups.branches)}{input('currentMileage','Odometer (km)',{required:true,type:'number',min:0,step:'any'})}{input('purchaseDate','Purchase date',{type:'date'})}{input('purchasePrice','Purchase price (database currency)',{type:'number',min:0,step:'any'})}{(!lookups.branches.length||!lookups.vehicleTypes.length)&&<p className="ve-error" role="alert">A branch and vehicle type must exist before a vehicle can be saved.</p>}</div>}
    {step===3&&<><div className="ve-review-title"><CarFront size={30}/><div><h2>{f.brand} {f.model}</h2><p>{f.registrationNumber} · {initial?'Update existing record':'New record / Available'}</p></div></div><dl className="garage-fields">{review.map(([label,value])=><div key={label}><dt>{label}</dt><dd>{value||'Not provided'}</dd></div>)}</dl><p className="ve-hint">Saving writes to the existing SQL Server database. This does not connect a telemetry device or change any sensor readings.</p></>}
    {error&&<p className="ve-error" role="alert">{error}</p>}<div className="ve-actions"><button type="button" className="secondary" disabled={busy} onClick={()=>{setError('');if(step===0)onCancel();else setStep(step-1);}}><ArrowLeft size={16}/> {step===0?'Cancel':'Back'}</button><button type="submit" className="primary" disabled={busy}>{busy?'Saving…':step===3?initial?'Save changes':'Register vehicle':'Continue'}{step===3?<Check size={17}/>:<ArrowRight size={17}/>}</button></div></form></section>;
}
