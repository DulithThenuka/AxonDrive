import { useEffect, useRef, useState, type ChangeEvent, type FormEvent } from 'react';
import './copilot.css';
type Vehicle={vehicleId:number;registrationNumber:string;brand:string;model:string};
type Driver={driverId:number;fullName:string;employeeNumber:string};
type Options={vehicles:Vehicle[];drivers:Driver[];cloudConfigured:boolean};
type Evidence={id:string;area:string;detail:string};
type Answer={assessedAt:string;mode:string;local:string;explanation:string|null;evidence:Evidence[];disclaimer:string};
const suggestions=['Why does this vehicle require inspection before the next trip?','Explain the reported diagnostic faults and related signals.','What maintenance is due or upcoming?','Summarize the recent Black Box events.','Is the device reporting fresh measurements?'];
async function read<T>(path:string,signal:AbortSignal):Promise<T>{
 const r=await fetch(path,{credentials:'same-origin',cache:'no-store',signal,headers:{Accept:'application/json'}});
 if(!r.ok)throw new Error(r.status===401?'Session expired. Sign in again.':r.status===403?'Administrator access required.':`Request failed (${r.status}). Check API and migrations.`);
 return r.json() as Promise<T>;
}
export default function Copilot(){
 const [options,setOptions]=useState<Options|null>(null),[vehicle,setVehicle]=useState(''),[driver,setDriver]=useState(''),[question,setQuestion]=useState(''),[cloud,setCloud]=useState(false),[answer,setAnswer]=useState<Answer|null>(null),[asked,setAsked]=useState(''),[error,setError]=useState(''),[busy,setBusy]=useState(false),[retry,setRetry]=useState(0);
 const pending=useRef<AbortController|null>(null);
 useEffect(()=>{const c=new AbortController();read<Options>('/api/connectivity/copilot/options',c.signal).then(x=>{if(!c.signal.aborted)setOptions(x);}).catch(e=>{if(!c.signal.aborted)setError(e instanceof Error?e.message:'Options unavailable.');});return()=>c.abort();},[retry]);
 useEffect(()=>()=>pending.current?.abort(),[]);
 function reset(){setAnswer(null);setAsked('');setError('');setCloud(false);}
 async function ask(e:FormEvent<HTMLFormElement>){
  e.preventDefault();if(pending.current||!vehicle||!question.trim())return;
  const c=new AbortController();pending.current=c;setBusy(true);setAnswer(null);setError('');setAsked(question.trim());
  try{
   const csrf=await read<{requestToken:string}>('/api/auth/csrf',c.signal);
   if(!csrf.requestToken)throw new Error('Security token unavailable.');
   const r=await fetch('/api/connectivity/copilot/ask',{method:'POST',credentials:'same-origin',cache:'no-store',signal:c.signal,headers:{'Content-Type':'application/json','X-CSRF-TOKEN':csrf.requestToken},body:JSON.stringify({vehicleId:Number(vehicle),driverId:driver?Number(driver):null,question:question.trim(),useCloud:cloud&&options?.cloudConfigured===true})});
   if(!r.ok)throw new Error(r.status===401?'Session expired. Sign in again.':r.status===403?'Administrator access required.':`Assessment failed (${r.status}). Verify database migrations and retry.`);
   const data=await r.json() as Answer;if(!c.signal.aborted)setAnswer(data);
  }catch(err){if(!c.signal.aborted)setError(err instanceof Error?err.message:'Unable to assess vehicle.');}
  finally{if(pending.current===c){pending.current=null;if(!c.signal.aborted)setBusy(false);}}
 }
 const selected=options?.vehicles.find(v=>v.vehicleId===Number(vehicle));
 return <div className="content ax-ai"><section className="ax-ai-hero"><div><span className="eyebrow accent">AXON / EVIDENCE INTELLIGENCE</span><h1>Ask your vehicle.<br/><em>Understand the evidence.</em></h1><p>Read-only vehicle intelligence · Diagnostics, maintenance, signals, Black Box and pre-journey context.</p></div><div className="ax-ai-orb" aria-hidden="true"><svg viewBox="0 0 180 180"><circle cx="90" cy="90" r="78" fill="none" stroke="#34565e" strokeDasharray="3 7"/><circle cx="90" cy="90" r="61" fill="none" stroke="#43d8cb" opacity=".45"/><path d="M47 125L90 39L133 125M65 90H115M69 125L90 81L111 125" fill="none" stroke="#43d8cb" strokeWidth="5" strokeLinejoin="round"/><path d="M5 90H38M142 90H175M90 5V26M90 154V175" stroke="#8fbec1"/></svg></div></section>
 {error&&<div className="ax-ai-error" role="alert">{error}{!options&&<button className="secondary" onClick={()=>{setError('');setRetry(n=>n+1);}}>Retry</button>}</div>}
 {!options?<p className="muted">{error?'Options unavailable.':'Loading registered vehicles…'}</p>:<form className="panel ax-ai-form" onSubmit={ask}><div className="ax-ai-controls"><label>Vehicle<select required value={vehicle} disabled={busy} onChange={(e:ChangeEvent<HTMLSelectElement>)=>{setVehicle(e.target.value);reset();}}><option value="">Select a registered vehicle</option>{options.vehicles.map(v=><option key={v.vehicleId} value={v.vehicleId}>{v.registrationNumber} · {v.brand} {v.model}</option>)}</select></label><label>Driver (optional)<select value={driver} disabled={busy} onChange={(e:ChangeEvent<HTMLSelectElement>)=>{setDriver(e.target.value);reset();}}><option value="">No driver selected</option>{options.drivers.map(d=><option key={d.driverId} value={d.driverId}>{d.employeeNumber} · {d.fullName}</option>)}</select></label></div><div className="ax-ai-prompts">{suggestions.map(s=><button key={s} type="button" className="secondary" disabled={busy} onClick={()=>setQuestion(s)}>{s}</button>)}</div><label>Ask a question<textarea required maxLength={1000} rows={3} value={question} disabled={busy} placeholder="Ask about recorded vehicle evidence…" onChange={(e:ChangeEvent<HTMLTextAreaElement>)=>setQuestion(e.target.value)}/></label><small>{question.length}/1000 · Do not enter personal data or credentials.</small><label className="ax-ai-consent"><input type="checkbox" checked={cloud} disabled={busy||!options.cloudConfigured} onChange={(e:ChangeEvent<HTMLInputElement>)=>setCloud(e.target.checked)}/><span>Use Groq cloud explanation. Send my question and minimized vehicle evidence to Groq. {options.cloudConfigured?'Optional; unchecked uses local evidence only.':'Cloud not configured; local mode available.'}</span></label><button className="ax-ai-submit" disabled={busy||!vehicle||!question.trim()} type="submit">{busy?'Retrieving evidence…':'Ask Axon AI'}</button></form>}
 {busy&&<p role="status" className="muted">Reading the selected vehicle records. Cloud explanations may take longer.</p>}
 {answer&&<section className="ax-ai-answer"><div className="ax-ai-question"><small>YOUR QUESTION · {selected?.registrationNumber}</small><p>{asked}</p></div><section className="panel ax-ai-response"><span className="eyebrow accent">AXON / {answer.mode.toUpperCase()}</span><h2>Vehicle evidence</h2><p className="muted">Snapshot: {new Date(answer.assessedAt).toLocaleString()}</p>{answer.explanation&&<div className="ax-ai-cloud"><h3>AI explanation · unverified</h3><p>{answer.explanation}</p></div>}<h3>Recorded evidence summary</h3><p className="ax-ai-text">{answer.local}</p><p className="ax-ai-warning">{answer.disclaimer}</p></section><section className="panel ax-ai-response"><h2>Evidence references</h2><p className="muted">References identify records and observations in this snapshot, not independent verification.</p><div className="ax-ai-evidence">{answer.evidence.map(x=><article key={x.id}><strong>{x.id} · {x.area}</strong><p>{x.detail}</p></article>)}</div></section></section>}
 <footer>AXON AI / READ-ONLY <span>No vehicle control · No safety certification</span></footer></div>;
}
