import { useEffect, useState, type FormEvent } from 'react';
import { Activity, ArrowRight, Eye, EyeOff, LockKeyhole, LogOut, ShieldCheck, UserRound } from 'lucide-react';
import App from './App';
import './identity.css';

type Session = { authenticated: true; userId: string; username: string; fullName: string; roles: string[] };

class ApiError extends Error {
  constructor(public status: number, message: string) { super(message); }
}

async function sessionRequest(signal?: AbortSignal): Promise<Session | null> {
  const response = await fetch('/api/auth/session', { credentials: 'same-origin', cache: 'no-store', signal });
  if (response.status === 401) return null;
  if (!response.ok) throw new ApiError(response.status, 'Unable to verify your session. Check the backend connection.');
  const result = await response.json() as Session;
  if (result.authenticated !== true || !Array.isArray(result.roles) || !result.userId) throw new Error('Invalid session response.');
  return result;
}

async function mutation(path: string, body?: object) {
  // Request a fresh token each time: ASP.NET binds it to the current identity.
  const csrf = await fetch('/api/auth/csrf', { credentials: 'same-origin', cache: 'no-store' });
  if (!csrf.ok) throw new ApiError(csrf.status, 'Unable to establish a secure connection. Try again.');
  const { requestToken } = await csrf.json() as { requestToken?: string };
  if (!requestToken) throw new Error('Security token missing.');
  const response = await fetch(`/api/auth/${path}`, {
    method: 'POST', credentials: 'same-origin', cache: 'no-store',
    headers: { 'X-CSRF-TOKEN': requestToken, ...(body ? { 'Content-Type': 'application/json' } : {}) },
    ...(body ? { body: JSON.stringify(body) } : {})
  });
  if (!response.ok) {
    const message = response.status === 429 ? 'Too many attempts. Try again in a minute.' :
      response.status === 401 ? 'Invalid username or password.' :
      response.status === 409 ? 'A session is already active. Reload the page.' :
      response.status === 400 ? 'The request could not be verified. Please try again.' :
      'The service is unavailable. Check your backend connection.';
    throw new ApiError(response.status, message);
  }
}

function VehicleSignal() {
  return <svg viewBox="0 0 520 340" role="img" aria-label="AxonDrive vehicle signal schematic">
    <defs><pattern id="identity-grid" width="28" height="28" patternUnits="userSpaceOnUse"><path d="M28 0H0V28" fill="none" stroke="#24424a" strokeWidth=".6"/></pattern><radialGradient id="identity-glow"><stop stopColor="#23545b" stopOpacity=".55"/><stop offset="1" stopColor="#101d26" stopOpacity="0"/></radialGradient></defs>
    <rect width="520" height="340" fill="url(#identity-grid)"/><rect width="520" height="340" fill="url(#identity-glow)"/>
    <g stroke="#3b7375" fill="none" strokeDasharray="4 8"><ellipse cx="260" cy="169" rx="211" ry="123"/><ellipse cx="260" cy="169" rx="174" ry="94"/><path d="M260 12V328M12 169H508"/></g>
    <g fill="#102b32" stroke="#6cddd1" strokeWidth="2" strokeLinejoin="round"><path d="M75 209L87 166L149 146L196 95H321L373 146L430 163L447 207L424 223H95Z"/><path d="M164 146L205 106H314L353 146ZM264 107V146M88 166L149 178H373L430 163"/><circle cx="145" cy="217" r="35"/><circle cx="375" cy="217" r="35"/><circle cx="145" cy="217" r="20"/><circle cx="375" cy="217" r="20"/></g>
    <g fill="#a5e9e0" fontFamily="monospace" fontSize="11"><text x="16" y="22">AX / SIGNAL ACQUISITION</text><text x="16" y="318">IDENTITY GATEWAY</text><text x="504" y="318" textAnchor="end">SECURE ACCESS</text></g>
    <path d="M15 272H90L100 258L112 284L125 272H210L222 254L237 287L250 272H505" stroke="#43d8cb" fill="none" strokeWidth="1.6" opacity=".7"/>
  </svg>;
}

function Login({ onLogin }: { onLogin: (session: Session) => void }) {
  const [username, setUsername] = useState('');
  const [password, setPassword] = useState('');
  const [visible, setVisible] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (busy) return;
    setBusy(true); setError('');
    try {
      await mutation('login', { username, password });
      const session = await sessionRequest();
      if (!session) throw new Error('Session cookie was not accepted. Use the configured local frontend URL.');
      setPassword(''); onLogin(session);
    } catch (err) { setError(err instanceof ApiError ? err.message : 'Unable to sign in. Check your connection or reload the page.'); }
    finally { setBusy(false); }
  }
  return <div className="identity-screen">
    <section className="identity-visual"><div className="identity-brand"><Activity size={25}/> AXON<span>DRIVE</span></div><div className="identity-feature"><span className="eyebrow accent">CONNECTED VEHICLE INTELLIGENCE</span><h1>Every signal.<br/>One intelligent view.</h1><p>Access your vehicle intelligence workspace, diagnostics and simulation tools.</p><VehicleSignal/></div><div className="identity-caption"><ShieldCheck size={18}/> Identity gateway / development environment</div></section>
    <section className="identity-access"><form onSubmit={submit} className="identity-form"><span className="eyebrow accent">AXON / IDENTITY</span><h1>Welcome back.</h1><p className="muted">Sign in with your existing FleetPro account.</p><label htmlFor="axon-username">Username</label><div className="identity-field"><UserRound size={18}/><input id="axon-username" autoComplete="username" value={username} onChange={e=>setUsername(e.target.value)} required maxLength={256} disabled={busy}/></div><label htmlFor="axon-password">Password</label><div className="identity-field"><LockKeyhole size={18}/><input id="axon-password" type={visible?'text':'password'} autoComplete="current-password" value={password} onChange={e=>setPassword(e.target.value)} required maxLength={1024} disabled={busy}/><button type="button" className="identity-eye" onClick={()=>setVisible(!visible)} aria-label={visible?'Hide password':'Show password'} aria-pressed={visible}>{visible?<EyeOff size={18}/>:<Eye size={18}/>}</button></div>{error&&<p className="identity-error" role="alert">{error}</p>}<button type="submit" className="identity-submit" disabled={busy}>{busy?'Authenticating…':'Access workspace'}<ArrowRight size={19}/></button><p className="identity-caption"><ShieldCheck size={17}/> Existing accounts · HttpOnly session</p></form></section>
  </div>;
}

export default function IdentityGate() {
  const [session, setSession] = useState<Session | null>(null);
  const [loading, setLoading] = useState(true);
  const [retry, setRetry] = useState(0);
  const [failure, setFailure] = useState('');
  const [notice, setNotice] = useState('');
  const [busy, setBusy] = useState(false);
  useEffect(()=>{
    const controller = new AbortController();
    sessionRequest(controller.signal).then(value=>{if(!controller.signal.aborted){setSession(value);setFailure('');}}).catch(()=>{if(!controller.signal.aborted)setFailure('Cannot verify your session. Start the AxonDrive backend and try again.');}).finally(()=>{if(!controller.signal.aborted)setLoading(false);});
    return ()=>controller.abort();
  },[retry]);
  const signedIn = session !== null;
  useEffect(()=>{
    if(!signedIn || busy) return;
    let active = true; let pending = false;
    const controller = new AbortController();
    async function check(){if(pending)return; pending=true;try{const next=await sessionRequest(controller.signal);if(active){setSession(next);setNotice(next?'':'Your session expired or access changed. Sign in again.');}}catch{if(active)setNotice('Connection lost. Session status could not be verified.');}finally{pending=false;}}
    const timer=window.setInterval(()=>void check(),30000);
    const focus=()=>void check(); window.addEventListener('focus',focus);
    return ()=>{active=false;controller.abort();clearInterval(timer);window.removeEventListener('focus',focus);};
  },[signedIn,busy]);
  async function logout(){
    if(busy)return;setBusy(true);setNotice('');
    try{await mutation('logout');setSession(null);}catch(err){if(err instanceof ApiError&&err.status===401)setSession(null);else setNotice('Sign out failed. Check your connection and try again.');}finally{setBusy(false);}
  }
  if(loading||failure)return <div className="identity-wait"><Activity size={32}/><h1>{loading?'Checking your session':'Connection unavailable'}</h1><p className="muted" role="status">{loading?'Connecting to the identity gateway.':failure}</p>{!loading&&<button className="primary" onClick={()=>{setLoading(true);setFailure('');setRetry(x=>x+1);}}>Retry connection</button>}</div>;
  if(!session)return <>{notice&&<div className="identity-notice" role="status">{notice}</div>}<Login onLogin={value=>{setNotice('');setSession(value);}}/></>;
  return <div className="identity-workspace"><div className="identity-session"><div><ShieldCheck size={18}/><span><strong>{session.fullName||session.username}</strong><small>{session.roles.join(' · ')||'No role assigned'} / authenticated account</small></span></div><button className="secondary" disabled={busy} onClick={()=>void logout()}><LogOut size={16}/>{busy?'Signing out…':'Sign out'}</button></div>{notice&&<div className="identity-notice" role="status">{notice}</div>}<App/></div>;
}
