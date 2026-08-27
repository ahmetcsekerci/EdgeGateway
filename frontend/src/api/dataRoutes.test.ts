import {describe,expect,it} from "vitest";
import {parseRouteMappings,routeTypeFromWire,routeTypeToWire,safeApiError} from "./dataRoutes";

describe("data route API wire contract",()=>{
  it("maps UI route names to the backend numeric enum",()=>{
    expect(routeTypeToWire("HttpStoreAndForward")).toBe(0);
    expect(routeTypeToWire("MqttPublisher")).toBe(1);
    expect(routeTypeToWire("SparkplugBPublisher")).toBe(2);
    expect(routeTypeFromWire(1)).toBe("MqttPublisher");
  });

  it("does not expose server stack traces or bearer tokens",()=>{
    const body="Stack trace\nAuthorization: Bearer production-secret";
    expect(safeApiError(500,body)).toBe("Request failed (500)");
  });

  it("keeps bounded structured API errors useful",()=>{
    expect(safeApiError(400,JSON.stringify({error:"Destination is required."}))).toBe("Destination is required.");
  });

  it("preserves equals signs inside OPC UA source identifiers",()=>{
    expect(parseRouteMappings("ns=2;s=WT201.AIT201=plant/wt201/ph")).toEqual({"ns=2;s=WT201.AIT201":"plant/wt201/ph"});
  });
});
