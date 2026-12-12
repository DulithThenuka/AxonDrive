export type Check = {area:string;state:'pass'|'review'|'block';detail:string};
export type Inspection = 'unverified'|'checked'|'issue';
export const checklist = [
 ['license','Original license and vehicle class compatibility'],
 ['tyres','Tyres and visible wheel condition'],
 ['brakes','Brake function and warning indicators'],
 ['lights','Lights, indicators and visibility'],
 ['fluids','Fluid levels and visible leaks'],
 ['restraints','Seat belts and required safety equipment'],
 ['documents','Required vehicle documents and operating authorization'],
 ['driver','Driver fitness and readiness for this journey'],
] as const;
export type ItemId = typeof checklist[number][0];
export type Inspections = Record<ItemId,Inspection>;
export function initialInspections():Inspections {
 return {license:'unverified',tyres:'unverified',brakes:'unverified',lights:'unverified',fluids:'unverified',restraints:'unverified',documents:'unverified',driver:'unverified'};
}
export function assessmentOutcome(checks:Check[], items:Inspections, stale:boolean) {
 const blockers=checks.filter(c=>c.state==='block').length+checklist.filter(([id])=>items[id]==='issue').length;
 const reviews=checks.filter(c=>c.state!=='pass'&&c.state!=='block').length+checklist.filter(([id])=>items[id]!=='checked'&&items[id]!=='issue').length+Number(stale);
 return {blockers,reviews,label:blockers?'Operational blockers':reviews?'Review required':'No recorded blockers',state:blockers?'block':reviews?'review':'pass'} as const;
}
