import { useCallback, useEffect, useMemo, useState } from 'react';
import { Activity, Bluetooth, Cable, CircleAlert, Clock, Copy, Cpu, RefreshCw, ShieldCheck, Signal, WifiOff } from 'lucide-react';
import './hardware-management.css';

type Vehicle = { vehicleId: number; registrationNumber: string; brand: string; model: string };
type GatewayDevice = {
  id: string; label: string; kind: 'Simulator' | 'ObdGateway'; status: string;
  registrationNumber: string; brand: string; model: string;
  lastSeenAt: string | null; lastSampleAt: string | null; lastSequence: number;
};
type Snapshot = { devices: GatewayDevice[]; vehicles: Vehicle[]; serverTime: string };

const inventoryCommand = '& "$HOME\\Downloads\\AxonDrive\\tools\\Get-AxonHardware.ps1"';
const portsCommand = 'dotnet run --project edge/AxonDrive.EdgeGateway -- --list-ports';
const stamp = (value: string | null) => value ? new Date(value).toLocaleString() : 'Not received';

async function copyText(value: string) {
  await navigator.clipboard.writeText(value);
}

function CommandCard({ title, description, command }: { title: string; description: string; command: string }) {
  const [copied, setCopied] = useState(false);
  const copy = async () => {
    try { await copyText(command); setCopied(true); window.setTimeout(() => setCopied(false), 1800); }
    catch { setCopied(false); }
  };
  return <article className="panel hw-command-card">
    <div className="hw-command-head"><div><h3>{title}</h3><p className="muted">{description}</p></div><button type="button" className="secondary" onClick={() => void copy()}><Copy size={15}/>{copied ? 'Copied' : 'Copy'}</button></div>
    <code>{command}</code>
  </article>;
}

export default function HardwareManagement() {
  const [snapshot, setSnapshot] = useState<Snapshot | null>(null);
  const [error, setError] = useState('');
  const [loading, setLoading] = useState(true);
  const [refreshing, setRefreshing] = useState(false);

  const refresh = useCallback(async (signal?: AbortSignal) => {
    setRefreshing(true);
    try {
      const response = await fetch('/api/connectivity', { credentials: 'same-origin', cache: 'no-store', signal });
      if (!response.ok) throw new Error(response.status === 401 ? 'Sign in again.' : response.status === 403 ? 'Hardware management requires administrator access.' : 'Connectivity API unavailable.');
      const result = await response.json() as Snapshot;
      if (!Array.isArray(result.devices) || !Array.isArray(result.vehicles)) throw new Error('Unexpected connectivity response.');
      setSnapshot(result); setError('');
    } catch (cause) {
      if (cause instanceof DOMException && cause.name === 'AbortError') return;
      setError(cause instanceof Error ? cause.message : 'Unable to load registered gateways.');
    } finally { setLoading(false); setRefreshing(false); }
  }, []);

  useEffect(() => {
    const controller = new AbortController();
    void refresh(controller.signal);
    const timer = window.setInterval(() => void refresh(), 10000);
    return () => { controller.abort(); window.clearInterval(timer); };
  }, [refresh]);

  const gateways = useMemo(() => snapshot?.devices.filter(device => device.kind === 'ObdGateway') ?? [], [snapshot]);
  const online = gateways.filter(device => device.status === 'Online').length;
  const offline = gateways.filter(device => device.status !== 'Online' && device.status !== 'Revoked').length;

  return <div className="content conn-page hw-page">
    <div className="conn-row conn-kicker"><span className="eyebrow accent">AXON / HARDWARE INTELLIGENCE</span><span className="conn-row"><ShieldCheck size={15}/> Administrator view</span></div>
    <section className="conn-hero hw-hero"><div><span className="eyebrow accent">CONNECTIVITY / 11</span><h1>Know every<br/><em>connection.</em></h1><p>Discover Windows-connected diagnostic hardware locally and monitor registered AxonDrive OBD gateways centrally.</p><button type="button" className="secondary conn-action" disabled={refreshing} onClick={() => void refresh()}><RefreshCw size={16}/> Refresh gateway registry</button></div><div className="hw-hero-art" aria-hidden="true"><Bluetooth size={58}/><div className="hw-orbit hw-orbit-one"/><div className="hw-orbit hw-orbit-two"/><span>AX / EDGE DISCOVERY</span></div></section>
    {error && <p className="conn-notice" role="alert">{error}</p>}
    <div className="conn-metrics hw-metrics">
      <div className="panel"><Cpu size={20}/><span>Registered OBD gateways</span><strong>{loading ? '—' : gateways.length}</strong></div>
      <div className="panel"><Signal size={20}/><span>Server-reported online</span><strong>{loading ? '—' : online}</strong></div>
      <div className="panel"><WifiOff size={20}/><span>Not currently online</span><strong>{loading ? '—' : offline}</strong></div>
    </div>
    <section className="panel hw-local-panel">
      <div className="hw-section-title"><div><span className="eyebrow accent">LOCAL WINDOWS COMPUTER</span><h2>Discover physical hardware</h2><p className="muted">Run these commands on the Windows laptop that will connect to the ELM327 adapter.</p></div><Bluetooth size={28}/></div>
      <div className="hw-local-warning"><CircleAlert size={18}/><p><strong>Browser security boundary.</strong> AxonDrive Web cannot directly scan your laptop's Bluetooth devices or COM ports. Local discovery is performed by the Windows Edge Gateway tools; this page does not invent local hardware results.</p></div>
      <div className="hw-command-grid">
        <CommandCard title="1. Windows hardware inventory" description="Lists present Bluetooth devices and Windows serial ports." command={inventoryCommand}/>
        <CommandCard title="2. Edge Gateway COM port list" description="Lists serial ports visible to the .NET gateway." command={portsCommand}/>
      </div>
      <div className="hw-probe-note"><Cable size={18}/><div><strong>Next: verify the adapter response</strong><p className="muted">After Windows pairing, use the reported outgoing COM port with the gateway's adapter probe command. A COM port alone is not proof of an ELM327 device.</p></div></div>
    </section>
    <section className="hw-registry-section">
      <div className="hw-section-title"><div><span className="eyebrow accent">AXONDRIVE SERVER REGISTRY</span><h2>Registered hardware gateways</h2><p className="muted">Online status means authenticated server contact, not proof of Bluetooth signal or a running vehicle.</p></div><Activity size={26}/></div>
      {loading ? <p className="conn-notice">Loading registered gateways…</p> : gateways.length === 0 ? <div className="panel hw-empty"><Bluetooth size={32}/><h3>No OBD gateways registered</h3><p className="muted">Provision an OBD-II gateway from Device Registry after confirming the local adapter connection.</p></div> : <div className="conn-grid">{gateways.map(device => <article className="panel conn-device hw-device" key={device.id}>
        <div className="conn-row"><span className="conn-device-icon"><Cpu size={23}/></span><div className="conn-fill"><span className="eyebrow accent">REGISTERED OBD GATEWAY</span><h2>{device.label}</h2><p className="muted">{device.brand} {device.model} · {device.registrationNumber}</p></div><span className={`conn-status ${device.status === 'Online' ? 'is-online' : ''}`}>{device.status}</span></div>
        <dl className="conn-details"><div><dt>Device ID</dt><dd className="conn-id">{device.id}</dd></div><div><dt>Last authenticated contact</dt><dd>{stamp(device.lastSeenAt)}</dd></div><div><dt>Last accepted telemetry</dt><dd>{stamp(device.lastSampleAt)}</dd></div><div><dt>Last sequence</dt><dd>{device.lastSequence}</dd></div></dl>
        <p className="conn-note">Server registry information only. Local adapter model, COM port and Bluetooth signal are not available through this API response.</p>
      </article>)}</div>}
      <p className="hw-server-time"><Clock size={14}/> Server snapshot: {snapshot ? stamp(snapshot.serverTime) : 'Unavailable'} · Refresh interval: 10 seconds</p>
    </section>
    <footer>AXONDRIVE / HARDWARE MANAGEMENT <span>Read-only discovery · No ECU commands</span></footer>
  </div>;
}
