// A relationship is either a local reference, a recorded association, or an unverified hypothesis.
export type Fault = { deviceId:string; code:string; state:string; firstReportedAt:string; lastReportedAt:string; stateChangedAt:string; lastScanSequence:number };
export type Scan = { sequence:number; receivedAt:string; sourceKind:string; confirmed:string[]; pending:string[] };
export type Evidence = { scan:Scan; sample:{receivedAt:string;speedKph:number|null;engineRpm:number|null;coolantCelsius:number|null;batteryVolts:number|null}|null;events:{id:number;kind:string;detail:string;value:number|null;unit:string|null;observedAt:string}[];disclaimer:string };
export type Maintenance = { vehicleId:number; schedules:{id:number;title:string;diagnosticCode:string|null;status:string;closed:boolean}[]; history:{id:string;scheduleId:number|null;title:string;serviceDate:string;mileage:number;parts:string|null}[]; olderHistory:boolean };
export type GraphNode = { id:string; label:string; summary:string; relation:'reported'|'reference'|'hypothesis'|'recorded'|'missing'; details:string[] };
const catalog:Record<string,{component:string;title:string;causes:string[];inspection:string}> = {
 P0118:{component:'Cooling system',title:'Coolant temperature sensor circuit high input',causes:['Sensor circuit fault','Wiring or connector fault','Reference circuit issue'],inspection:'Qualified technician: compare sensor readings with actual temperature and follow vehicle-specific circuit tests. High input is not proof of overheating.'},
 P0300:{component:'Engine',title:'Random / multiple cylinder misfire detected',causes:['Ignition fault','Fuel delivery or air intake issue','Mechanical engine problem'],inspection:'Qualified technician: review freeze-frame data, misfire counters and manufacturer diagnostic procedures.'},
 P0562:{component:'Electrical system',title:'System voltage low',causes:['Battery supply problem','Charging system fault','Poor electrical connection'],inspection:'Qualified technician: test the 12 V supply, connections and charging system according to manufacturer instructions.'}
};
export const sourceLabel=(s:string)=>s==='Simulator'?'Synthetic simulator':s==='ObdGateway'?'Gateway-reported · not independently verified':'Unknown source · unverified';
export const metric=(v:number|null|undefined,unit:string)=>v==null||!Number.isFinite(v)?'Not reported':`${v.toLocaleString(undefined,{maximumFractionDigits:2})} ${unit}`;
export const stamp=(s:string)=>Number.isNaN(Date.parse(s))?s:new Date(s).toLocaleString();
export function graphNodes(fault:Fault, sequence:number, evidence:Evidence|null, maintenance:Maintenance|null):GraphNode[]{
 const info=catalog[fault.code];
 const scan=evidence?.scan.sequence===sequence?evidence.scan:null;
 const present=scan?scan.confirmed.includes(fault.code)?'Confirmed in selected scan':scan.pending.includes(fault.code)?'Pending in selected scan':'Absent from selected complete supported scan':'Selected scan not loaded';
 const sample=scan?evidence?.sample:null, events=scan?evidence?.events??[]:[];
 const tasks=maintenance?.schedules.filter(s=>s.diagnosticCode===fault.code)??[];
 const taskIds=new Set(tasks.map(s=>s.id));
 const services=maintenance?.history.filter(s=>s.scheduleId!==null&&taskIds.has(s.scheduleId))??[];
 return [
  {id:'fault',label:fault.code,summary:fault.state==='Resolved'?'No longer reported':`Reported ${fault.state==='Active'?'confirmed':fault.state.toLowerCase()}`,relation:'reported',details:[info?.title??'Unmapped code. Consult vehicle-specific documentation.',`First reported: ${stamp(fault.firstReportedAt)}`,`Last reported: ${stamp(fault.lastReportedAt)}`,`State changed: ${stamp(fault.stateChangedAt)}`,`Selected scan #${sequence}: ${present}`,'Current fault state and selected historical scan are distinct. Resolved does not establish repair.']},
  {id:'component',label:'Component',summary:info?.component??'Unmapped',relation:info?'reference':'missing',details:[info?.title??'No component mapping available in the local catalog.']},
  {id:'causes',label:'Possible causes',summary:info?`${info.causes.length} hypotheses`:'No mapping',relation:info?'hypothesis':'missing',details:info?[...info.causes,'These are general possibilities, not a ranked diagnosis or proven cause.']:['No hypothesis generated for this code.']},
  {id:'telemetry',label:'Sensor evidence',summary:sample?'Exact scan sequence':scan?'No matching sample':'Not loaded',relation:sample?'recorded':'missing',details:sample?[`Received: ${stamp(sample.receivedAt)}`,`Speed: ${metric(sample.speedKph,'km/h')}`,`RPM: ${metric(sample.engineRpm,'RPM')}`,`Coolant: ${metric(sample.coolantCelsius,'°C')}`,`Voltage: ${metric(sample.batteryVolts,'V')}`,'Same device and sequence; measurements do not establish the cause.']:['No matching sample loaded. Do not infer normal readings.']},
  {id:'events',label:'Black Box',summary:scan?`${events.length} matching events`:'Not loaded',relation:events.length?'recorded':'missing',details:events.length?events.map(e=>`Event #${e.id} · ${e.kind} · ${stamp(e.observedAt)} · ${metric(e.value,e.unit??'')} · ${e.detail}`):['No matching event loaded for this sequence. This does not establish that no event occurred.']},
  {id:'inspection',label:'Inspection',summary:info?'Reference guidance':'Vehicle-specific',relation:'reference',details:[info?.inspection??'Consult a qualified technician and the manufacturer diagnostic procedure.']},
  {id:'service',label:'Maintenance',summary:maintenance?`${tasks.length} linked schedules`:'Not loaded',relation:tasks.length?'recorded':'missing',details:maintenance?[...tasks.map(s=>`Schedule #${s.id}: ${s.title} · ${s.status}`),...services.map(s=>`Service ${s.serviceDate}: ${s.title} · ${s.mileage} km · Parts: ${s.parts??'Not recorded'}`),...(tasks.length?[]:['No schedule explicitly references this code.']),...(maintenance.olderHistory?['Service history is limited to 200 records.']:[]),'Code-linked schedules belong to the vehicle, not necessarily this device or scan. Completion is not evidence of repair.']:['Maintenance data unavailable.']}
 ];
}
