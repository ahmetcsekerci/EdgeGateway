import { apiRequest as apiFetch } from "./httpClient";
export interface Site { id:string; name:string; description:string; timeZone:string; location:string; metadata:string }
export interface Asset { id:string; siteId:string; parentId?:string|null; name:string; description:string; assetType:string; criticality:string; manufacturer:string; model:string; serialNumber:string; physicalLocation:string; templateId?:string|null; path?:string }
export interface Device { id:string; assetId?:string|null; adapterInstanceId?:string|null; name:string; description:string; protocol:string; manufacturer:string; model:string; firmwareVersion:string; endpointIdentity:string; metadata:string }
export interface TemplateRole { id:string; semanticRole:string; required:boolean; description:string; direction:string; engineeringUnit:string; dataType:string }
export interface AssetTemplate { id:string; name:string; description:string; assetType:string; metadata:string; roles:TemplateRole[] }
export interface AssetDetail { asset:Asset; devices:Device[]; liveData:Array<{id:number;tagId:string;name:string;unit:string;semanticRole?:string;deviceId?:string;value?:number;quality?:number;timestamp?:string}>; scadaAlarmEventIds:string[]; workOrderIds:string[]; adapterInstanceIds:string[]; templateValidation:{status:string;missingRequiredRoles:string[]} }
const json=(method:string,body?:unknown)=>({method,headers:{"Content-Type":"application/json"},body:body?JSON.stringify(body):undefined});
export const assetApi={
 sites:()=>apiFetch<Site[]>("/sites"), assets:(siteId?:string)=>apiFetch<Asset[]>(`/assets${siteId?`?siteId=${encodeURIComponent(siteId)}`:""}`), devices:()=>apiFetch<Device[]>("/devices"), templates:()=>apiFetch<AssetTemplate[]>("/asset-templates"), detail:(id:string)=>apiFetch<AssetDetail>(`/assets/${id}/operational-detail`),
 saveSite:(x:Site)=>apiFetch<Site>(x.id?`/sites/${x.id}`:"/sites",json(x.id?"PUT":"POST",x)),
 saveAsset:(x:Asset)=>apiFetch<Asset>(x.id?`/assets/${x.id}`:"/assets",json(x.id?"PUT":"POST",x)),
 saveDevice:(x:Device)=>apiFetch<Device>(x.id?`/devices/${x.id}`:"/devices",json(x.id?"PUT":"POST",x)),
 saveTemplate:(x:AssetTemplate)=>apiFetch<AssetTemplate>(x.id?`/asset-templates/${x.id}`:"/asset-templates",json(x.id?"PUT":"POST",x)),
 remove:(kind:string,id:string)=>apiFetch<void>(`/${kind}/${id}`,{method:"DELETE"}),
};
