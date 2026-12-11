export type Vehicle = { id:string; name:string; plate:string; health:number; temp:number; speed:number; fuel:number; voltage:number; rpm:number; fault:string; state:'Nominal'|'Attention'|'Critical'; history:number[] };
export const vehicles: Vehicle[] = [
 {id:'AX-024',name:'Toyota Corolla',plate:'DEMO 024',health:96,temp:89,speed:64,fuel:72,voltage:12.6,rpm:2450,fault:'',state:'Nominal',history:[82,84,85,84,86,87,86,88,89,87,89,89]},
 {id:'AX-031',name:'Toyota Hilux',plate:'DEMO 031',health:78,temp:103,speed:45,fuel:48,voltage:12.3,rpm:1920,fault:'P0301',state:'Attention',history:[86,88,90,92,90,94,96,95,99,100,102,103]},
 {id:'AX-042',name:'Nissan Caravan',plate:'DEMO 042',health:42,temp:112,speed:0,fuel:26,voltage:11.9,rpm:0,fault:'P0217',state:'Critical',history:[90,94,92,96,98,100,104,102,106,109,111,112]},
];
