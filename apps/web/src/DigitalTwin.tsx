import { Component, useCallback, useEffect, useState, type ReactNode } from 'react';
import { Canvas, useThree, type ThreeEvent } from '@react-three/fiber';
import { Shape } from 'three';
import { OrbitControls } from 'three/examples/jsm/controls/OrbitControls.js';
import './digital-twin.css';
import { DiagnosticComponent } from './Diagnostics';

type Part = 'engine' | 'cooling' | 'battery' | 'wheels';
type Quality = 'eco' | 'studio';
type View = 'three-quarter' | 'front' | 'side' | 'top';
type Device = { id:string; vehicle:string; label:string; kind:string; lastSampleAt:string|null; speedKph:number|null; engineRpm:number|null; coolantCelsius:number|null; batteryVolts:number|null };
type Props = {device:Device; fresh:boolean; status:string; coolantLimit:string; voltageLimit:string};
type Vec = [number,number,number];
const parts:Part[] = ['engine','cooling','battery','wheels'];
const labels:Record<Part,string> = {engine:'Engine',cooling:'Cooling system',battery:'Battery',wheels:'Wheels / motion'};
const descriptions:Record<Part,string> = {
 engine:'Engine speed reported by the selected gateway. RPM alone does not establish engine health.',
 cooling:'Reported coolant temperature, compared with your local watch rule when fresh.',
 battery:'Reported gateway voltage. This does not measure state of charge or battery health.',
 wheels:'Reported vehicle road speed only. Individual wheel speed, tyre pressure and tyre condition are not available.'
};
const cameras:Record<View,Vec> = {'three-quarter':[6.4,4.4,7.3],front:[0,2.7,8.9],side:[8.9,2.5,0],top:[0,9.8,.01]};
const positions:Record<Part,Vec> = {engine:[0,.93,1.28],cooling:[0,.85,2.02],battery:[-.53,.9,-1.65],wheels:[1.05,.52,1.38]};
const fmt=(v:number|null)=>v==null||!Number.isFinite(v)?'—':v.toLocaleString(undefined,{maximumFractionDigits:2});
const valid=(v:number|null)=>v!==null&&Number.isFinite(v);
const values=(d:Device):Record<Part,number|null>=>({engine:d.engineRpm,cooling:d.coolantCelsius,battery:d.batteryVolts,wheels:d.speedKph});
const units:Record<Part,string>={engine:'RPM',cooling:'°C',battery:'V',wheels:'km/h'};
const signalNames:Record<Part,string>={engine:'Engine speed',cooling:'Coolant temperature',battery:'Reported voltage',wheels:'Road speed'};
function outline(points:[number,number][]) {const s=new Shape();points.forEach(([x,y],i)=>i?s.lineTo(x,y):s.moveTo(x,y));s.closePath();return s;}
// Side profiles, extruded across the width. All geometry is an original generic schematic.
const bodyShape=outline([[-2.28,.54],[-2.38,.77],[-2.29,1.02],[-1.83,1.17],[-.95,1.21],[.95,1.18],[1.8,1.08],[2.26,.96],[2.36,.73],[2.2,.54]]);
const cabinShape=outline([[-1.32,1.12],[-.82,1.67],[-.44,1.79],[.54,1.77],[1.13,1.19],[.91,1.11],[-1.1,1.11]]);
const bodyExtrude={depth:1.72,bevelEnabled:true,bevelSegments:2,steps:1,bevelSize:.1,bevelThickness:.09};
const cabinExtrude={depth:1.41,bevelEnabled:true,bevelSegments:2,steps:1,bevelSize:.07,bevelThickness:.07};
class SceneBoundary extends Component<{children:ReactNode},{failed:boolean}>{
 state={failed:false};
 static getDerivedStateFromError(){return {failed:true};}
 render(){return this.state.failed?<div className="dt-fallback" role="alert">3D renderer unavailable. Select another rendering mode or use the 2D schematic and signal details.</div>:this.props.children;}
}
function CameraRig({view,reset,onLost}:{view:View;reset:number;onLost:()=>void}){
 const {camera,gl,invalidate}=useThree();
 useEffect(()=>{
  const controls=new OrbitControls(camera,gl.domElement);
  controls.enableDamping=false;controls.enablePan=false;controls.minDistance=3.5;controls.maxDistance=16;controls.maxPolarAngle=Math.PI*.48;
  controls.target.set(0,.7,0);camera.position.set(...cameras[view]);controls.update();invalidate();
  const changed=()=>invalidate();controls.addEventListener('change',changed);
  const lost=(e:Event)=>{e.preventDefault();onLost();};gl.domElement.addEventListener('webglcontextlost',lost);
  return()=>{controls.removeEventListener('change',changed);controls.dispose();gl.domElement.removeEventListener('webglcontextlost',lost);};
 },[camera,gl,invalidate,view,reset,onLost]);
 return null;
}
function Block({position,size,color,selected,onClick}:{position:Vec;size:Vec;color:string;selected:boolean;onClick?:(e:ThreeEvent<MouseEvent>)=>void}){
 return <mesh position={position} onClick={onClick}><boxGeometry args={size}/><meshStandardMaterial color={color} roughness={.43} metalness={.27} emissive={color} emissiveIntensity={selected?.24:.025}/></mesh>;
}
function Car({inspection,selected,colors,onSelect}:{inspection:boolean;selected:Part;colors:Record<Part,string>;onSelect:(p:Part)=>void}){
 const pick=(p:Part)=>(e:ThreeEvent<MouseEvent>)=>{if(e.delta>5)return;e.stopPropagation();onSelect(p);};
 return <group>
  <mesh position={[.86,0,0]} rotation={[0,-Math.PI/2,0]}><extrudeGeometry args={[bodyShape,bodyExtrude]}/><meshStandardMaterial color="#607d8b" metalness={.72} roughness={.31} transparent={inspection} opacity={inspection?.16:1} depthWrite={!inspection}/></mesh>
  <mesh position={[.705,0,0]} rotation={[0,-Math.PI/2,0]}><extrudeGeometry args={[cabinShape,cabinExtrude]}/><meshStandardMaterial color="#203e4c" metalness={.5} roughness={.25} transparent={inspection} opacity={inspection?.12:1} depthWrite={!inspection}/></mesh>
  <Block position={[0,.48,0]} size={[1.49,.13,4.05]} color="#293a43" selected={false}/>
  {[-1,1].map(x=><group key={x}>
   <Block position={[x*.62,.91,2.3]} size={[.46,.13,.08]} color="#b7f6ef" selected={false}/>
   <Block position={[x*.62,.91,-2.32]} size={[.42,.12,.08]} color="#9c3d50" selected={false}/>
   {[-1.42,1.42].map(z=><group key={z} position={[x*1.0,.49,z]} onClick={pick('wheels')}>
    <mesh rotation={[0,0,Math.PI/2]}><cylinderGeometry args={[.49,.49,.29,24]}/><meshStandardMaterial color="#111820" roughness={.88}/></mesh>
    <mesh position={[x*.16,0,0]} rotation={[0,0,Math.PI/2]}><cylinderGeometry args={[.32,.32,.035,20]}/><meshStandardMaterial color={colors.wheels} metalness={.6} roughness={.32} emissive={colors.wheels} emissiveIntensity={selected==='wheels'?.2:.025}/></mesh>
    {[0,1,2,3,4].map(i=><mesh key={i} position={[x*.185,0,0]} rotation={[i*Math.PI*2/5,0,0]}><boxGeometry args={[.025,.5,.045]}/><meshStandardMaterial color="#a2b2bc" metalness={.5} roughness={.35}/></mesh>)}
   </group>)}
  </group>)}
  {inspection&&<>
   <Block position={positions.engine} size={[.99,.49,.78]} color={colors.engine} selected={selected==='engine'} onClick={pick('engine')}/>
   {[-.3,-.1,.1,.3].map(x=><Block key={x} position={[x,1.21,1.28]} size={[.11,.07,.67]} color="#8eacb6" selected={false} onClick={pick('engine')}/>)}
   <Block position={positions.cooling} size={[1.28,.42,.17]} color={colors.cooling} selected={selected==='cooling'} onClick={pick('cooling')}/>
   <Block position={positions.battery} size={[.46,.35,.62]} color={colors.battery} selected={selected==='battery'} onClick={pick('battery')}/>
   <Block position={[-.53,1.105,-1.48]} size={[.08,.07,.08]} color="#d07164" selected={false} onClick={pick('battery')}/>
   <Block position={[-.53,1.105,-1.82]} size={[.08,.07,.08]} color="#75828c" selected={false} onClick={pick('battery')}/>
   {[-.39,.39].map(x=><Block key={x} position={[x,.84,.04]} size={[.46,.55,.64]} color="#354c58" selected={false}/>)}
  </>}
  {(inspection||selected==='wheels')&&<mesh position={positions[selected]}><sphereGeometry args={[selected==='wheels'?.59:selected==='engine'?.67:.52,16,12]}/><meshBasicMaterial color="#e0f8f4" wireframe transparent opacity={.19} depthWrite={false}/></mesh>}
 </group>;
}
function Scene({inspection,selected,colors,onSelect,quality,view,reset,onLost}:{inspection:boolean;selected:Part;colors:Record<Part,string>;onSelect:(p:Part)=>void;quality:Quality;view:View;reset:number;onLost:()=>void}){
 return <Canvas frameloop="demand" dpr={quality==='eco'?1:[1,1.5]} camera={{position:cameras['three-quarter'],fov:39,near:.1,far:100}} gl={{antialias:quality==='studio',powerPreference:quality==='eco'?'low-power':'high-performance'}} fallback={<div className="dt-fallback">WebGL is unavailable. The component buttons and signal details still work.</div>}>
  <color attach="background" args={['#0a141c']}/><hemisphereLight args={['#d4edf5','#17282e',2.1]}/><directionalLight position={[4,7,5]} intensity={3} color="#d9f7ff"/><directionalLight position={[-5,3,-4]} intensity={2.2} color="#42d8cb"/>
  {quality==='studio'&&<pointLight position={[3,2,-4]} intensity={12} color="#a7ccfa"/>}
  <gridHelper args={[18,36,'#304a54','#192d36']} position={[0,-.025,0]}/>
  <mesh rotation={[-Math.PI/2,0,0]} position={[0,-.035,0]}><circleGeometry args={[3.3,48]}/><meshStandardMaterial color="#14232b" roughness={.95}/></mesh>
  <Car inspection={inspection} selected={selected} colors={colors} onSelect={onSelect}/><CameraRig view={view} reset={reset} onLost={onLost}/>
 </Canvas>;
}
export default function DigitalTwin({device,fresh,status,coolantLimit,voltageLimit}:Props){
 const [selected,setSelected]=useState<Part>('engine');const [inspection,setInspection]=useState(true);const [quality,setQuality]=useState<Quality>('eco');const [view,setView]=useState<View>('three-quarter');const [reset,setReset]=useState(0);const [lost,setLost]=useState(false);const [show3d,setShow3d]=useState(true);
 const onLost=useCallback(()=>setLost(true),[]);
 const [clock,setClock]=useState(()=>Date.now());
 useEffect(()=>{const timer=window.setInterval(()=>setClock(Date.now()),1000);return()=>clearInterval(timer);},[]);
 // The API already checks server freshness. This extra local deadline prevents a frozen snapshot being labelled live indefinitely.
 const received=device.lastSampleAt?Date.parse(device.lastSampleAt):NaN;
 const age=clock-received;
 const live=fresh&&Number.isFinite(received)&&age>=-5000&&age<=45000;
 const data=values(device);
 const threshold=(p:Part)=>{const t=p==='cooling'?coolantLimit:p==='battery'?voltageLimit:'';const v=data[p];return live&&v!==null&&valid(v)&&t.trim()!==''&&Number.isFinite(Number(t))&&(p==='cooling'?v>=Number(t):p==='battery'?v<Number(t):false);};
 const colors=Object.fromEntries(parts.map(p=>[p,!live||!valid(data[p])?'#61727e':threshold(p)?'#f2ad65':'#43d8cb'])) as Record<Part,string>;
 const signalState=(p:Part)=>!valid(data[p])?'Not received':!live?'Last-known · not live':threshold(p)?'Local threshold crossed':'Fresh reported signal';
 function choose(p:Part){setSelected(p);if(p!=='wheels')setInspection(true);}
 function changeView(v:View){setView(v);setReset(n=>n+1);}
 return <section className="panel dt-panel" aria-label="Interactive vehicle digital twin">
  <div className="dt-heading"><div><span className="eyebrow accent">AXON / DIGITAL TWIN — 01</span><h2>Vehicle inspection studio</h2><p>{device.vehicle} · {device.label}</p></div><span className={`dt-chip ${live?'dt-live':''}`}>{live?'Fresh sample':status==='Online'?'No fresh sample':status}</span></div>
  <p className="dt-source">{device.kind==='Simulator'?'SIMULATED DATA — synthetic measurements':'DEVICE-REPORTED DATA — hardware and measurements not independently verified'} · Generic schematic, not a vehicle-specific model.</p>
  <div className="dt-tools"><div className="dt-buttons"><button type="button" className="secondary" aria-pressed={inspection} onClick={()=>setInspection(true)}>Inspection</button><button type="button" className="secondary" aria-pressed={!inspection} onClick={()=>setInspection(false)}>Exterior</button></div><label>Rendering <select value={quality} onChange={e=>{setQuality(e.target.value as Quality);setLost(false);}}><option value="eco">Eco · low GPU</option><option value="studio">Studio · sharper view</option></select></label><button className="secondary" type="button" aria-pressed={show3d} onClick={()=>{setShow3d(v=>!v);setLost(false);}}> {show3d?'Pause 3D':'Enable 3D'}</button></div>
  <div className="dt-layout"><div className="dt-viewport"><div className="dt-scene">{show3d&&!lost?<SceneBoundary key={quality}><Scene inspection={inspection} selected={selected} colors={colors} onSelect={choose} quality={quality} view={view} reset={reset} onLost={onLost}/></SceneBoundary>:<div className="dt-fallback">{lost?'Graphics context lost. Pause and re-enable 3D, or change rendering mode.':'3D rendering paused. Signal inspection remains available.'}</div>}</div><div className="dt-camera"><span>Camera</span>{(Object.keys(cameras) as View[]).map(v=><button type="button" key={v} className="secondary" aria-pressed={view===v} onClick={()=>changeView(v)}>{v==='three-quarter'?'3/4':v}</button>)}<button type="button" className="secondary" onClick={()=>changeView('three-quarter')}>Reset</button></div><p className="dt-hint">Drag to orbit · scroll or pinch to zoom · select a component or use the buttons. Camera presets support keyboard operation.</p></div>
  <aside className="dt-inspector"><span className="eyebrow accent">COMPONENT INSPECTOR</span><div className="dt-parts">{parts.map(p=><button key={p} type="button" className="secondary dt-part" aria-pressed={selected===p} onClick={()=>choose(p)}><span className="dt-dot" style={{background:colors[p]}}/><span>{labels[p]}<small>{signalState(p)}</small></span></button>)}</div><div className="dt-value"><h3>{signalNames[selected]}</h3><strong>{fmt(data[selected])} <small>{units[selected]}</small></strong><p>{signalState(selected)}</p><p>{descriptions[selected]}</p><p>Last sample: {device.lastSampleAt?new Date(device.lastSampleAt).toLocaleString():'Not received'}</p></div><DiagnosticComponent key={device.id} deviceId={device.id} part={selected}/></aside></div>
  <div className="dt-legend"><span><i style={{background:'#43d8cb'}}/>Fresh reported value</span><span><i style={{background:'#f2ad65'}}/>Local watch threshold</span><span><i style={{background:'#61727e'}}/>Stale / missing</span></div><p className="dt-hint">Colors indicate signal availability and local thresholds, not component health. No vehicle commands are sent. If your device clock or browser clock differs significantly, verify timestamps.</p>
 </section>;
}
