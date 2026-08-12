import type { ScadaAlarmEvent } from "@/api/scada";
const severityRank:Record<string,number>={Critical:3,Warning:2,Info:1};
const lifecycleTime=(event:ScadaAlarmEvent)=>Math.max(Date.parse(event.acknowledgedAt??""),Date.parse(event.clearedAt??""),Date.parse(event.lastOccurrenceTime??event.triggeredAt));
export const isProcessAlarm=(quality:number|undefined)=>quality===0;
export function sortAlarms(values:ScadaAlarmEvent[]):ScadaAlarmEvent[]{return [...values].sort((a,b)=>Number(b.state.endsWith("Unack"))-Number(a.state.endsWith("Unack"))||Number(b.state.startsWith("Active"))-Number(a.state.startsWith("Active"))||(severityRank[b.severity]??0)-(severityRank[a.severity]??0)||Date.parse(b.triggeredAt)-Date.parse(a.triggeredAt));}
export function reconcileAlarms(current:ScadaAlarmEvent[],incoming:ScadaAlarmEvent[]):ScadaAlarmEvent[]{const byId=new Map(current.map(x=>[x.id,x]));for(const event of incoming){const old=byId.get(event.id);const oldAt=old?lifecycleTime(old):Number.NaN,nextAt=lifecycleTime(event);if(!old||Number.isNaN(oldAt)||nextAt>=oldAt)byId.set(event.id,event);}return sortAlarms([...byId.values()]);}
