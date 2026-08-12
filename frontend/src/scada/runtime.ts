import type { TagValue } from "@/api/types";
import type { ScadaRuntimeSnapshot } from "@/api/scada";
import type { LayoutDocument, WidgetModel } from "@/components/scada-widgets/types";

export function snapshotTagValues(snapshot: ScadaRuntimeSnapshot): TagValue[] {
  return snapshot.values.filter(v=>v.tagId&&v.value!=null&&v.timestamp).map(v=>({tagId:v.tagId!,value:v.value!,quality:v.state==="Stale"||v.state==="Bad"?2:(v.quality??2),timestamp:v.timestamp!,sourceTimestamp:v.timestamp!}));
}
export function resolveRuntimeDocument(doc:LayoutDocument,snapshot:ScadaRuntimeSnapshot):LayoutDocument {
  const semantic=new Map(snapshot.bindings.filter(b=>b.resolved&&b.assetId&&b.semanticRole).map(b=>[`${b.assetId}\0${b.semanticRole!.toLowerCase()}`,b.tagId!]));
  const widgets=doc.widgets.map((w):WidgetModel=>{const b=w.binding;if(!b||b.tagId)return w;const asset=b.assetId??w.assetId;if(!asset||!b.semanticRole)return w;const tagId=semantic.get(`${asset}\0${b.semanticRole.toLowerCase()}`);return tagId?{...w,binding:{...b,tagId,resolvedTagId:tagId}}:w;});
  return {...doc,widgets};
}
export function runtimeQuality(value:TagValue|undefined,connected:boolean,staleAfterMs=10_000,now=Date.now()):"Good"|"Uncertain"|"Bad"|"Stale"|"Unavailable" {
  if(!value)return "Unavailable";if(!connected||!Number.isFinite(Date.parse(value.timestamp))||now-Date.parse(value.timestamp)>staleAfterMs)return "Stale";return value.quality===0?"Good":value.quality===1?"Uncertain":"Bad";
}
export function fitScale(viewW:number,viewH:number,canvasW:number,canvasH:number){const scale=Math.min(viewW/canvasW,viewH/canvasH);const x=(viewW-canvasW*scale)/2,y=(viewH-canvasH*scale)/2;return{scale,offsetX:Math.abs(x)<1e-9?0:x,offsetY:Math.abs(y)<1e-9?0:y};}
