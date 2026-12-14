import { useCallback, useEffect, useMemo, useState } from 'react';
import { Activity, Bluetooth, Cable, CircleAlert, Clock, Copy, Cpu, RefreshCw, ShieldCheck, Signal, WifiOff, Gauge, HeartPulse, RotateCw, Timer, CheckCircle2, AlertTriangle, Server } from 'lucide-react';
import './hardware-management.css';

type Vehicle = { vehicleId: number; registrationNumber: string; brand: string; model: string };
type GatewayDevice = {
  id: string; label: string; kind: 'Simulator' | 'ObdGateway'; status: string;
  registrationNumber: string; brand: string; model: string;
  lastSeenAt: string | null; lastSampleAt: string | null; lastSequence: number;
};
type Snapshot = { devices: GatewayDevice[]; vehicles: Vehicle[]; serverTime: string };
type LocalEvent = { timestampUtc: string; type: string; severity: string; message: string; latencyMs?: number | null };
const localHealthUrl = import.meta.env.VITE_AXON_EDGE_HEALTH_URL || 'http://127.0.0.1:5183/health';
const localServiceUrl = import.meta.env.VITE_AXON_EDGE_SERVICE_URL || 'http://127.0.0.1:5190';

type ServiceDevice = { deviceId: string; displayName: string; port: string; statusPort: number; processState: string; processId: number | null; restartCount: number; lastStartedUtc: string | null; lastExitUtc: string | null; lastExitCode: number | null; lastError: string | null; vehicleHealth: string | null; lastHealthCheckUtc: string | null };
type ServiceDevices = { serviceName: string; updatedAtUtc: string; devices: ServiceDevice[] };
type LocalHealth = {
  updatedAtUtc: string; state: string; port: string; adapterIdentity: string; identityVerification: string;
  lastCycleLatencyMs: number; averageCycleLatencyMs: number; timeoutCount: number; failureCount: number;
  reconnectCount: number; connectedSinceUtc: string | null; lastSuccessfulReadUtc: string | null;
  lastApiSuccessUtc: string | null; lastError: string | null; recentEvents: LocalEvent[];
};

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
  const [localHealth, setLocalHealth] = useState<LocalHealth | null>(null);
  const [serviceDevices, setServiceDevices] = useState<ServiceDevices | null>(null);
  const [serviceError, setServiceError] = useState('AxonDrive Edge Service is not installed or running.');
  const [localHealthError, setLocalHealthError] = useState('Edge Gateway local monitor is not reachable. Start the gateway to see live connection health.');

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

  useEffect(() => {
    let active = true;
    let inFlight = false;
    const poll = async () => {
      if (inFlight) return;
      inFlight = true;
      try {
        const response = await fetch(localHealthUrl, { cache: 'no-store' });
        if (!response.ok) throw new Error(`Local gateway returned HTTP ${response.status}.`);
        const result = await response.json() as LocalHealth;
        if (!result || typeof result.state !== 'string' || !Array.isArray(result.recentEvents)) throw new Error('Unexpected local gateway health response.');
        if (active) { setLocalHealth(result); setLocalHealthError(''); }
      } catch (cause) {
        if (active) { setLocalHealth(null); setLocalHealthError(cause instanceof Error ? cause.message : 'Local gateway health unavailable.'); }
      } finally { inFlight = false; }
    };
    void poll();
    const timer = window.setInterval(() => void poll(), 2000);
    return () => { active = false; window.clearInterval(timer); };
  }, []);

  useEffect(() => {
    let active = true;
    let inFlight = false;
    const poll = async () => {
      if (inFlight) return;
      inFlight = true;
      try {
        const response = await fetch(`${localServiceUrl}/devices`, { cache: 'no-store' });
        if (!response.ok) throw new Error(`Edge Service returned HTTP ${response.status}.`);
        const result = await response.json() as ServiceDevices;
        if (!result || !Array.isArray(result.devices)) throw new Error('Unexpected Edge Service response.');
        if (active) { setServiceDevices(result); setServiceError(''); }
      } catch (cause) {
        if (active) { setServiceDevices(null); setServiceError(cause instanceof Error ? cause.message : 'Edge Service unavailable.'); }
      } finally { inFlight = false; }
    };
    void poll();
    const timer = window.setInterval(() => void poll(), 5000);
    return () => { active = false; window.clearInterval(timer); };
  }, []);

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
    <section className="panel hw-service-panel">
      <div className="hw-section-title"><div><span className="eyebrow accent">AXON EDGE / WINDOWS SERVICE</span><h2>Multi-device orchestration</h2><p className="muted">Read-only process supervision and per-device gateway health from the local Windows service.</p></div><Server size={28}/></div>
      {!serviceDevices ? <div className="hw-local-warning" role="status"><WifiOff size={18}/><p><strong>Edge Service unavailable.</strong> {serviceError} Install and start AxonDrive Edge Intelligence to manage multiple vehicle gateways.</p></div> : <>
        <div className="hw-service-summary"><div><span>Managed devices</span><strong>{serviceDevices.devices.length}</strong></div><div><span>Running agents</span><strong>{serviceDevices.devices.filter(x => x.processState === 'Running').length}</strong></div><div><span>Needs attention</span><strong>{serviceDevices.devices.filter(x => ['Degraded','Disconnected','Identity mismatch','Unavailable'].includes(x.vehicleHealth || '') || x.processState === 'Restarting').length}</strong></div></div>
        {serviceDevices.devices.length === 0 ? <p className="muted">No device agents configured. Run the Edge Service configuration wizard to add provisioned OBD gateways.</p> : <div className="hw-service-devices">{serviceDevices.devices.map(device => <article className="hw-service-device" key={device.deviceId}><div className="hw-service-device-main"><span className={`hw-service-dot ${device.processState === 'Running' && device.vehicleHealth === 'Healthy' ? 'is-healthy' : device.processState === 'Running' ? 'is-degraded' : ''}`}/><div><strong>{device.displayName}</strong><small>{device.port} · health port {device.statusPort} · {device.deviceId}</small></div><span className={`hw-service-state ${device.processState === 'Running' ? 'is-running' : ''}`}>{device.processState}</span></div><div className="hw-service-device-meta"><span>Vehicle health: {device.vehicleHealth || 'Unknown'}</span><span>Restarts: {device.restartCount}</span><span>Process: {device.processId ?? '—'}</span><span>Started: {stamp(device.lastStartedUtc)}</span></div>{device.lastError && <p className="hw-service-error">{device.lastError}</p>}</article>)}</div>}
        <p className="hw-server-time">Local service snapshot: {stamp(serviceDevices.updatedAtUtc)} · API: 127.0.0.1:5190 · Read-only</p>
      </>}
    </section>
    <section className="panel hw-live-health">
      <div className="hw-section-title"><div><span className="eyebrow accent">LOCAL EDGE GATEWAY / LIVE MONITOR</span><h2>Connection intelligence</h2><p className="muted">Read-only health telemetry from the Windows gateway running on this computer.</p></div><HeartPulse size={28}/></div>
      {!localHealth ? <div className="hw-local-warning" role="status"><WifiOff size={18}/><p><strong>Local gateway unavailable.</strong> {localHealthError} The web application cannot infer Bluetooth state from the server registry.</p></div> : <>
        <div className="hw-health-state"><span className={`hw-health-dot ${localHealth.state === 'Healthy' ? 'is-healthy' : localHealth.state === 'Degraded' ? 'is-degraded' : ''}`}/><div><span className="eyebrow accent">CONNECTION STATE</span><h3>{localHealth.state}</h3><p className="muted">{localHealth.port || 'No COM port'} · {localHealth.adapterIdentity || 'Adapter identity unavailable'}</p></div><span className="hw-identity-state">{localHealth.identityVerification}</span></div>
        <div className="hw-health-metrics">
          <div><Gauge size={18}/><span>Last read cycle</span><strong>{localHealth.lastCycleLatencyMs} ms</strong></div>
          <div><Timer size={18}/><span>30-cycle average</span><strong>{localHealth.averageCycleLatencyMs} ms</strong></div>
          <div><AlertTriangle size={18}/><span>Timeouts</span><strong>{localHealth.timeoutCount}</strong></div>
          <div><RotateCw size={18}/><span>Reconnect attempts</span><strong>{localHealth.reconnectCount}</strong></div>
        </div>
        <div className="hw-health-foot"><span><CheckCircle2 size={14}/> Last successful vehicle read: {stamp(localHealth.lastSuccessfulReadUtc)}</span><span>Last API acceptance: {stamp(localHealth.lastApiSuccessUtc)}</span></div>
        {localHealth.lastError && <p className="conn-notice" role="status">Latest issue: {localHealth.lastError}</p>}
        <div className="hw-events"><div className="hw-events-title"><h3>Recent connection events</h3><span className="muted">{localHealth.recentEvents.length} recent</span></div>{localHealth.recentEvents.length === 0 ? <p className="muted">No connection events recorded yet.</p> : <div className="hw-event-list">{[...localHealth.recentEvents].reverse().slice(0,8).map((event,index)=><div className="hw-event" key={`${event.timestampUtc}-${event.type}-${index}`}><span className={`hw-event-marker severity-${event.severity}`}/><div><strong>{event.type.replace(/\./g, ' ')}</strong><p>{event.message}</p><small>{stamp(event.timestampUtc)}{event.latencyMs != null ? ` · ${event.latencyMs} ms` : ''}</small></div></div>)}</div>}</div>
      </>}
    </section>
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
    <footer>AXONDRIVE / HARDWARE MANAGEMENT <span>Local health monitor · Read-only diagnostics · No ECU commands</span></footer>
  </div>;
}
