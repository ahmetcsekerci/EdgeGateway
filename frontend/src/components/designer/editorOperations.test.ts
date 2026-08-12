import {describe,expect,it} from "vitest";
import {align,distribute,duplicate,group,reorder,ungroup} from "./editorOperations";
import type {WidgetModel} from "../scada-widgets/types";
const widgets=():WidgetModel[]=>[{id:"a",type:"tank",x:0,y:20,w:10,h:10,z:1},{id:"b",type:"pump",x:30,y:0,w:10,h:10,z:2},{id:"c",type:"motor",x:100,y:50,w:10,h:10,z:3}];
describe("deterministic SCADA editor operations",()=>{
 it("aligns multi-selection",()=>expect(align(widgets(),["a","b"],"left").find(x=>x.id==="b")!.x).toBe(0));
 it("aligns centers without changing dimensions",()=>expect(align(widgets(),["a","b"],"middle").find(x=>x.id==="b")!.y).toBe(10));
 it("distributes horizontally",()=>expect(distribute(widgets(),["a","b","c"],"horizontal").find(x=>x.id==="b")!.x).toBe(50));
 it("distributes vertically",()=>expect(distribute(widgets(),["a","b","c"],"vertical").map(x=>x.y).sort((a,b)=>a-b)).toEqual([0,25,50]));
 it("groups and ungroups while preserving geometry",()=>{const g=group(widgets(),["a","b"],"g");expect(g.slice(0,2).every(x=>x.groupId==="g")).toBe(true);expect(ungroup(g,["a","b"])[0].x).toBe(0)});
 it("orders selected layers",()=>expect(reorder(widgets(),["a"],"front")[0].z).toBe(4));
 it("duplicates with regenerated IDs and bindings intact",()=>{const d=duplicate(widgets(),["a"]);expect(d).toHaveLength(4);expect(d[3].id).not.toBe("a");expect(d[3].type).toBe("tank")});
 it("does not move locked objects",()=>{const w=widgets();w[0].locked=true;expect(align(w,["a","b"],"top")[0].y).toBe(20)});
});
