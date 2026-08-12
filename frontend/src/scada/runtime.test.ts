import {describe,expect,it} from "vitest";
import {TelemetryStore} from "@/telemetry/TelemetryStore";
import {fitScale,resolveRuntimeDocument,runtimeQuality,snapshotTagValues} from "./runtime";
import type {ScadaRuntimeSnapshot} from "@/api/scada";

const snapshot:ScadaRuntimeSnapshot={screenId:"main",publishedRevision:3,generatedAt:"2026-01-01T00:00:00Z",bindings:[{bindingKey:"b",assetId:"P101",semanticRole:"RunStatus",tagId:"new.run",resolved:true}],values:[{bindingKey:"b",tagId:"new.run",value:1,quality:0,state:"Good",timestamp:"2026-01-01T00:00:02Z"}]};
describe("C7 operator runtime",()=>{
 it("hydrates the initial batch snapshot",()=>expect(snapshotTagValues(snapshot)[0].value).toBe(1));
 it("resolves Asset and SemanticRole to the current canonical Tag",()=>expect(resolveRuntimeDocument({widgets:[{id:"p",type:"pump",x:0,y:0,w:10,h:10,z:0,assetId:"P101",binding:{semanticRole:"RunStatus"}}]},snapshot).widgets[0].binding?.tagId).toBe("new.run"));
 it("preserves direct Tag bindings",()=>expect(resolveRuntimeDocument({widgets:[{id:"p",type:"pump",x:0,y:0,w:10,h:10,z:0,binding:{tagId:"direct"}}]},snapshot).widgets[0].binding?.tagId).toBe("direct"));
 it("contains unresolved semantic bindings",()=>expect(resolveRuntimeDocument({widgets:[{id:"p",type:"pump",x:0,y:0,w:10,h:10,z:0,assetId:"missing",binding:{semanticRole:"RunStatus"}}]},snapshot).widgets[0].binding?.tagId).toBeUndefined());
 it.each([[0,"Good"],[1,"Uncertain"],[2,"Bad"]] as const)("presents quality %s as %s",(quality,state)=>expect(runtimeQuality({tagId:"t",value:2,quality,timestamp:"2026-01-01T00:00:01Z",sourceTimestamp:""},true,10_000,Date.parse("2026-01-01T00:00:02Z"))).toBe(state));
 it("marks a last-known value stale",()=>expect(runtimeQuality({tagId:"t",value:2,quality:0,timestamp:"2026-01-01T00:00:01Z",sourceTimestamp:""},true,100,Date.parse("2026-01-01T00:00:02Z"))).toBe("Stale"));
 it("marks retained values stale on connection loss",()=>expect(runtimeQuality({tagId:"t",value:2,quality:0,timestamp:"2026-01-01T00:00:02Z",sourceTimestamp:""},false)).toBe("Stale"));
 it("does not let an older snapshot overwrite a live delta",()=>{const s=new TelemetryStore();s.applyBatch([{tagId:"t",value:9,quality:0,timestamp:"2026-01-01T00:00:03Z",sourceTimestamp:""}]);s.seed([{tagId:"t",value:1,quality:0,timestamp:"2026-01-01T00:00:01Z",sourceTimestamp:""}]);expect(s.getValue("t")?.value).toBe(9)});
 it("dispatches only to subscribed widgets",()=>{const s=new TelemetryStore();let a=0,b=0;s.subscribeTag("a",()=>a++);s.subscribeTag("b",()=>b++);s.applyBatch([{tagId:"a",value:1,quality:0,timestamp:"2026-01-01T00:00:01Z",sourceTimestamp:""}]);expect([a,b]).toEqual([1,0])});
 it.each([100,500])("dispatches and cleans up %i widget subscriptions",count=>{const s=new TelemetryStore();const off=Array.from({length:count},(_,i)=>s.subscribeTag(`t${i}`,()=>undefined));expect(s.listenerCount()).toBe(count);off.forEach(x=>x());expect(s.listenerCount()).toBe(0)});
 it("does not accumulate listeners across A-B-A navigation",()=>{const s=new TelemetryStore();const mount=(id:string)=>s.subscribeTag(id,()=>undefined);let off=mount("A");off();off=mount("B");off();off=mount("A");expect(s.listenerCount("A")).toBe(1);off();expect(s.listenerCount()).toBe(0)});
 it("cleans a Faceplate subscription when closed",()=>{const s=new TelemetryStore();const close=s.subscribeTag("faceplate.speed",()=>undefined);close();expect(s.listenerCount()).toBe(0)});
 it("fits with uniform aspect-preserving letterboxing",()=>expect(fitScale(1000,1000,1920,1080)).toEqual({scale:1000/1920,offsetX:0,offsetY:218.75}));
});
