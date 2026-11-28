# P20 Brownfield Shadow Runtime Gate

> Historical development record. These notes describe an earlier revision and its test environment. They are retained for traceability, not as current validation, support commitments or field-release approval. See the [current documentation](../../README.md).

- Qualified commit: `a846fb668e7bf63b1bef89b815b0252d5c08f372`
- GitHub Actions run: `32169148217`
- Result: **FAILED**
- Docker startup/build: `0`
- OPC UA / Modbus / MQTT commissioning: `0`
- Project/mapping/reference/parity/restart smoke: `1`

## Failure tail
```text

#35 [edge-gateway frontend 6/6] RUN npm run build
#35 ...

#36 [plant-simulator 4/4] COPY tag_catalog.py plant_simulator.py ./
#36 DONE 0.0s

#37 [plant-simulator] exporting to image
#37 exporting layers
#37 exporting layers 1.9s done
#37 writing image sha256:417ab4dbb11c8c3b3c5e0a1c307985f6a8f3ce2389eea63a5d4b625601a0706c done
#37 naming to docker.io/library/plant-simulator:latest done
#37 DONE 1.9s

#38 [plant-simulator] resolving provenance for metadata file
#38 DONE 0.0s

#33 [edge-gateway build  7/10] RUN case "amd64" in amd64) RID=linux-x64 ;; arm64) RID=linux-arm64 ;; *) echo "Unsupported TARGETARCH: amd64" >&2; exit 1 ;; esac     && dotnet restore src/EdgeGateway.Host/EdgeGateway.Host.csproj -r "$RID" -p:PublishReadyToRun=true
#33 17.65   Restored /src/src/EdgeGateway.Infrastructure.Sqlite/EdgeGateway.Infrastructure.Sqlite.csproj (in 8.83 sec).
#33 17.65   Restored /src/src/EdgeGateway.Infrastructure.Retention/EdgeGateway.Infrastructure.Retention.csproj (in 8.83 sec).
#33 17.66   Restored /src/src/EdgeGateway.Core/EdgeGateway.Core.csproj (in 6 ms).
#33 28.85   Restored /src/src/EdgeGateway.Host/EdgeGateway.Host.csproj (in 11.18 sec).
#33 DONE 31.3s

#35 [edge-gateway frontend 6/6] RUN npm run build
#35 ...

#39 [edge-gateway build  8/10] COPY src/ src/
#39 DONE 0.1s

#40 [edge-gateway build  9/10] RUN case "amd64" in amd64) RID=linux-x64 ;; arm64) RID=linux-arm64 ;; *) echo "Unsupported TARGETARCH: amd64" >&2; exit 1 ;; esac     && dotnet publish src/EdgeGateway.Host/EdgeGateway.Host.csproj -c Release -r "$RID"     --no-restore     -p:PublishAot=false     -p:EdgePublishReadyToRun=true     -p:UseAppHost=false     -o /app/publish
#40 ...

#35 [edge-gateway frontend 6/6] RUN npm run build
#35 28.96 (!) Your Vite config uses features that are unsupported by `configLoader: 'native'`, which is planned to become the default in a future major version of Vite:
#35 28.96   - `__dirname` (vite.config.ts:11:25). Use `import.meta.dirname` instead
#35 28.96 Set `VITE_CONFIG_NATIVE_IGNORE_WARNING=true` to suppress this warning.
#35 29.02 vite v8.2.0 building client environment for production...
#35 29.09 [2Ktransforming...✓ 2641 modules transformed.
#35 33.14 rendering chunks...
#35 33.31 computing gzip size...
#35 33.34 ../src/EdgeGateway.Host/wwwroot/index.html                                           0.75 kB │ gzip:   0.40 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/.vite/manifest.json                                 18.44 kB │ gzip:   2.36 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/index-CRvQec7E.css                           88.85 kB │ gzip:  15.21 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/chevron-down-BREL6xtZ.js                      0.12 kB │ gzip:   0.13 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/plus-BOj694QB.js                              0.15 kB │ gzip:   0.15 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/clock-3-CtAdq6U1.js                           0.16 kB │ gzip:   0.16 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/clock-D4tQrWv1.js                             0.16 kB │ gzip:   0.16 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/power-NYp8Ao-r.js                             0.17 kB │ gzip:   0.16 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/search-DglRjlg7.js                            0.17 kB │ gzip:   0.16 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/circle-check-BdM3wXO6.js                      0.17 kB │ gzip:   0.16 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/play-CLucC3S-.js                              0.19 kB │ gzip:   0.17 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/upload-CTroR1BW.js                            0.23 kB │ gzip:   0.19 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/download-DfJIRtit.js                          0.23 kB │ gzip:   0.19 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/circle-gauge-DtUot0-7.js                      0.23 kB │ gzip:   0.19 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/maximize-2-D9WJRrok.js                        0.23 kB │ gzip:   0.18 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/eye-CLza_Lmc.js                               0.25 kB │ gzip:   0.19 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/zap-BrhFEKPZ.js                               0.27 kB │ gzip:   0.21 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/arrow-up-fZ9RslI5.js                          0.27 kB │ gzip:   0.20 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/pencil-BAXXzV9u.js                            0.27 kB │ gzip:   0.22 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/send-DaV9-VEn.js                              0.29 kB │ gzip:   0.22 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/trending-up-Bu8y6Ec0.js                       0.30 kB │ gzip:   0.20 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/list-zS20JDpM.js                              0.30 kB │ gzip:   0.18 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/square-pen-Crg4CwA3.js                        0.32 kB │ gzip:   0.23 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/refresh-cw-DCzUaEM_.js                        0.32 kB │ gzip:   0.22 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/trash-2-p2zLv6WE.js                           0.32 kB │ gzip:   0.21 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/types-CUntBFXe.js                             0.32 kB │ gzip:   0.21 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/layout-grid-jTuaZf47.js                       0.34 kB │ gzip:   0.19 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/network-yAwS5i4I.js                           0.38 kB │ gzip:   0.23 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/layers-CYdjd0cf.js                            0.42 kB │ gzip:   0.23 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/sliders-horizontal-B0ltzwjI.js                0.42 kB │ gzip:   0.23 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/eye-off-BVU9y5Rr.js                           0.43 kB │ gzip:   0.27 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/power-off-BCkNXfpZ.js                         0.43 kB │ gzip:   0.30 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/zoom-out-qSghoFas.js                          0.49 kB │ gzip:   0.22 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/cpu-7A2nsWbI.js                               0.64 kB │ gzip:   0.28 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/ErrorBarContext-DY_V0fv9.js                   0.68 kB │ gzip:   0.42 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/shield-check-DS52HhvF.js                      0.83 kB │ gzip:   0.46 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/users-C4LNZWFe.js                             0.84 kB │ gzip:   0.49 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/graphicalItemSelectors-CnVvFEQM.js            1.04 kB │ gzip:   0.48 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/adapters-D-bjHg6n.js                          1.22 kB │ gzip:   0.62 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/createLucideIcon-DflIMt_r.js                  1.38 kB │ gzip:   0.77 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/workorders-rKczRZaE.js                        1.45 kB │ gzip:   0.72 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/VisualizationPage-s15-jX61.js                 1.50 kB │ gzip:   0.70 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/ReferenceLine-Ce7NCNOS.js                     4.29 kB │ gzip:   1.78 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/getRadiusAndStrokeWidthFromDot-DWq1pxlR.js    4.75 kB │ gzip:   1.66 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/WorkspacesPage-CEy_Jh5j.js                    5.30 kB │ gzip:   1.98 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/DataRoutesPage-BkbyNK3n.js                    5.87 kB │ gzip:   2.21 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/AssetModelPage-J5D-2z8z.js                    8.41 kB │ gzip:   2.86 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/jsx-runtime-CfuWmoMz.js                       8.94 kB │ gzip:   3.44 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/string-XQ_jj49i.js                           11.78 kB │ gzip:   4.85 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/LineChart-zPG6PkSM.js                        11.91 kB │ gzip:   4.50 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/ExecutiveDashboard-BfWiYyxv.js               11.94 kB │ gzip:   3.14 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/Brush-BXi9bJNw.js                            14.21 kB │ gzip:   4.65 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/DiagnosticsPage-DR7b0URH.js                  15.65 kB │ gzip:   4.19 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/KioskRuntime-DhYiBfgl.js                     16.05 kB │ gzip:   5.82 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/ScadaAlarmConsole-CZNw58bv.js                16.42 kB │ gzip:   4.26 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/LivePage-DaeXFiLP.js                         19.09 kB │ gzip:   5.63 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/AiOperations-Bb83IdFf.js                     20.16 kB │ gzip:   5.78 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/MaintenanceHub-D9L0gpfd.js                   22.36 kB │ gzip:   6.09 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/TagDetailPage-j9jCywX8.js                    22.72 kB │ gzip:   6.00 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/ReportsPage-DCkEAQQq.js                      30.45 kB │ gzip:   7.54 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/AdaptersPage-CwkW9sHi.js                     35.90 kB │ gzip:   8.56 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/SettingsPage-OYa8ZM2o.js                     38.59 kB │ gzip:   9.44 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/TagsPage-v3aRxSeE.js                         48.71 kB │ gzip:  11.85 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/ScadaDesigner-DLLxZt4P.js                    53.70 kB │ gzip:  15.77 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/registry-BR5pvQiD.js                         59.30 kB │ gzip:  17.22 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/OeeDashboardPage-BVAxBIAX.js                 71.34 kB │ gzip:  19.68 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/OrgChartPage-BxA812Em.js                    102.57 kB │ gzip:  30.51 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/CartesianChart-DnKwXape.js                  327.88 kB │ gzip:  95.00 kB
#35 33.34 ../src/EdgeGateway.Host/wwwroot/assets/index-D67EVPpw.js                           333.84 kB │ gzip: 102.51 kB
#35 33.34 
#35 33.34 ✓ built in 4.31s
#35 DONE 33.6s

#40 [edge-gateway build  9/10] RUN case "amd64" in amd64) RID=linux-x64 ;; arm64) RID=linux-arm64 ;; *) echo "Unsupported TARGETARCH: amd64" >&2; exit 1 ;; esac     && dotnet publish src/EdgeGateway.Host/EdgeGateway.Host.csproj -c Release -r "$RID"     --no-restore     -p:PublishAot=false     -p:EdgePublishReadyToRun=true     -p:UseAppHost=false     -o /app/publish
#40 9.827   EdgeGateway.Core -> /src/src/EdgeGateway.Core/bin/Release/net8.0/EdgeGateway.Core.dll
#40 13.82 /src/src/EdgeGateway.Infrastructure.Sqlite/SqliteTagRepository.cs(284,61): warning DAP018: Parameters are being supplied, but no parameters were detected in the command (https://aot.dapperlib.dev/rules/DAP018) [/src/src/EdgeGateway.Infrastructure.Sqlite/EdgeGateway.Infrastructure.Sqlite.csproj]
#40 15.42   EdgeGateway.Infrastructure.Sqlite -> /src/src/EdgeGateway.Infrastructure.Sqlite/bin/Release/net8.0/EdgeGateway.Infrastructure.Sqlite.dll
#40 16.71   EdgeGateway.Infrastructure.Retention -> /src/src/EdgeGateway.Infrastructure.Retention/bin/Release/net8.0/EdgeGateway.Infrastructure.Retention.dll
#40 37.31 /src/src/EdgeGateway.Host/Adapters/OpcUaHistoricalAccessService.cs(67,34): warning CS0618: 'SessionClient.HistoryRead(RequestHeader, ExtensionObject, TimestampsToReturn, bool, HistoryReadValueIdCollection, out HistoryReadResultCollection, out DiagnosticInfoCollection)' is obsolete: 'Sync methods are deprecated in this version. Use HistoryReadAsync instead.' [/src/src/EdgeGateway.Host/EdgeGateway.Host.csproj]
#40 37.31 /src/src/EdgeGateway.Host/Adapters/OpcUaHistoricalAccessService.cs(178,34): warning CS0618: 'SessionClient.HistoryRead(RequestHeader, ExtensionObject, TimestampsToReturn, bool, HistoryReadValueIdCollection, out HistoryReadResultCollection, out DiagnosticInfoCollection)' is obsolete: 'Sync methods are deprecated in this version. Use HistoryReadAsync instead.' [/src/src/EdgeGateway.Host/EdgeGateway.Host.csproj]
#40 37.31 /src/src/EdgeGateway.Host/Adapters/OpcUaHistoricalAccessService.cs(299,24): warning CS0618: 'Browser.Browse(NodeId)' is obsolete: 'Use BrowseAsync(NodeId) instead.' [/src/src/EdgeGateway.Host/EdgeGateway.Host.csproj]
#40 37.31 /src/src/EdgeGateway.Host/Adapters/OpcUaHistoricalAccessService.cs(333,34): warning CS0618: 'SessionClient.Read(RequestHeader, double, TimestampsToReturn, ReadValueIdCollection, out DataValueCollection, out DiagnosticInfoCollection)' is obsolete: 'Sync methods are deprecated in this version. Use ReadAsync instead.' [/src/src/EdgeGateway.Host/EdgeGateway.Host.csproj]
#40 37.31 /src/src/EdgeGateway.Host/Adapters/OpcUaAdapter.cs(133,17): warning CS0618: 'SessionObsolete.Close(IClientBase)' is obsolete: 'Use CloseAsync instead.' [/src/src/EdgeGateway.Host/EdgeGateway.Host.csproj]
#40 37.31 /src/src/EdgeGateway.Host/Adapters/OpcUaAdapter.cs(140,17): warning CS0618: 'ApplicationInstance.Stop()' is obsolete: 'Use StopAsync' [/src/src/EdgeGateway.Host/EdgeGateway.Host.csproj]
#40 37.31 /src/src/EdgeGateway.Host/Adapters/OpcUaAdapter.cs(192,21): warning CS0618: 'SessionObsolete.Close(IClientBase)' is obsolete: 'Use CloseAsync instead.' [/src/src/EdgeGateway.Host/EdgeGateway.Host.csproj]
#40 37.31 /src/src/EdgeGateway.Host/Adapters/OpcUaAdapter.cs(327,19): warning CS0618: 'ApplicationConfiguration.Validate(ApplicationType)' is obsolete: 'Use ValidateAsync instead.' [/src/src/EdgeGateway.Host/EdgeGateway.Host.csproj]
#40 37.31 /src/src/EdgeGateway.Host/Adapters/OpcUaAdapter.cs(359,31): warning CS0618: 'ApplicationInstance.ApplicationInstance(ApplicationConfiguration)' is obsolete: 'Use ApplicationInstance(ApplicationConfiguration, ITelemetryContext) instead.' [/src/src/EdgeGateway.Host/EdgeGateway.Host.csproj]
#40 37.31 /src/src/EdgeGateway.Host/Adapters/OpcUaAdapter.cs(421,30): warning CS0618: 'Session.Create(ApplicationConfiguration, ConfiguredEndpoint, bool, bool, string, uint, IUserIdentity, IList<string>, CancellationToken)' is obsolete: 'Use ISessionFactory.CreateAsync' [/src/src/EdgeGateway.Host/EdgeGateway.Host.csproj]
#40 37.31 /src/src/EdgeGateway.Host/Adapters/OpcUaAdapter.cs(491,24): warning CS0618: 'MonitoredItem.MonitoredItem()' is obsolete: 'Use constructor with ITelemetryContext argument' [/src/src/EdgeGateway.Host/EdgeGateway.Host.csproj]
#40 37.31 /src/src/EdgeGateway.Host/Adapters/OpcUaAdapter.cs(519,9): warning CS0618: 'SubscriptionObsolete.Create(Subscription)' is obsolete: 'Use CreateAsync() instead.' [/src/src/EdgeGateway.Host/EdgeGateway.Host.csproj]
#40 37.31 /src/src/EdgeGateway.Host/Adapters/OpcUaAdapter.cs(544,17): warning CS0618: 'SubscriptionObsolete.Delete(Subscription, bool)' is obsolete: 'Use DeleteAsync() instead.' [/src/src/EdgeGateway.Host/EdgeGateway.Host.csproj]
#40 37.31 /src/src/EdgeGateway.Host/Adapters/OpcUaAdapter.cs(545,17): warning CS0618: 'SessionObsolete.RemoveSubscription(ISession, Subscription)' is obsolete: 'Use RemoveSubscriptionAsync instead.' [/src/src/EdgeGateway.Host/EdgeGateway.Host.csproj]
#40 37.31 /src/src/EdgeGateway.Host/Adapters/OpcUaAdapter.cs(601,27): warning CS0618: 'SessionObsolete.ReadValue(ISession, NodeId)' is obsolete: 'Use ReadValueAsync instead.' [/src/src/EdgeGateway.Host/EdgeGateway.Host.csproj]
#40 37.31 /src/src/EdgeGateway.Host/Adapters/OpcUaAdapter.cs(934,38): warning CS0618: 'DiscoveryClient.Create(Uri)' is obsolete: 'Use CreateAsync with telemetry parameter instead.' [/src/src/EdgeGateway.Host/EdgeGateway.Host.csproj]
#40 37.31 /src/src/EdgeGateway.Host/Adapters/OpcUaAdapter.cs(936,35): warning CS0618: 'DiscoveryClient.GetEndpoints(StringCollection)' is obsolete: 'Use GetEndpointsAsync instead.' [/src/src/EdgeGateway.Host/EdgeGateway.Host.csproj]
#40 37.31 /src/src/EdgeGateway.Host/Adapters/DiscoveryScanner.cs(512,19): warning CS0618: 'ApplicationConfiguration.Validate(ApplicationType)' is obsolete: 'Use ValidateAsync instead.' [/src/src/EdgeGateway.Host/EdgeGateway.Host.csproj]
#40 37.31 /src/src/EdgeGateway.Host/Adapters/DiscoveryScanner.cs(521,19): warning CS0618: 'ApplicationInstance.ApplicationInstance(ApplicationConfiguration)' is obsolete: 'Use ApplicationInstance(ApplicationConfiguration, ITelemetryContext) instead.' [/src/src/EdgeGateway.Host/EdgeGateway.Host.csproj]
#40 37.31 /src/src/EdgeGateway.Host/Adapters/DiscoveryScanner.cs(551,29): warning CS0618: 'Session.Create(ApplicationConfiguration, ConfiguredEndpoint, bool, bool, string, uint, IUserIdentity, IList<string>, CancellationToken)' is obsolete: 'Use ISessionFactory.CreateAsync' [/src/src/EdgeGateway.Host/EdgeGateway.Host.csproj]
#40 37.31 /src/src/EdgeGateway.Host/Adapters/DiscoveryScanner.cs(591,21): warning CS0618: 'SessionObsolete.Close(IClientBase)' is obsolete: 'Use CloseAsync instead.' [/src/src/EdgeGateway.Host/EdgeGateway.Host.csproj]
#40 37.31 /src/src/EdgeGateway.Host/Adapters/DiscoveryScanner.cs(599,23): warning CS0618: 'ApplicationInstance.Stop()' is obsolete: 'Use StopAsync' [/src/src/EdgeGateway.Host/EdgeGateway.Host.csproj]
#40 37.31 /src/src/EdgeGateway.Host/Adapters/DiscoveryScanner.cs(702,17): warning CS0618: 'SessionObsolete.Browse(ISession, RequestHeader, ViewDescription, NodeId, uint, BrowseDirection, NodeId, bool, uint, out byte[], out ReferenceDescriptionCollection)' is obsolete: 'Use BrowseAsync instead.' [/src/src/EdgeGateway.Host/EdgeGateway.Host.csproj]
#40 37.31 /src/src/EdgeGateway.Host/Adapters/DiscoveryScanner.cs(796,17): warning CS0618: 'SessionClient.Read(RequestHeader, double, TimestampsToReturn, ReadValueIdCollection, out DataValueCollection, out DiagnosticInfoCollection)' is obsolete: 'Sync methods are deprecated in this version. Use ReadAsync instead.' [/src/src/EdgeGateway.Host/EdgeGateway.Host.csproj]
#40 37.31 /src/src/EdgeGateway.Host/Adapters/DiscoveryScanner.cs(890,38): warning CS0618: 'DiscoveryClient.Create(Uri)' is obsolete: 'Use CreateAsync with telemetry parameter instead.' [/src/src/EdgeGateway.Host/EdgeGateway.Host.csproj]
#40 37.31 /src/src/EdgeGateway.Host/Adapters/DiscoveryScanner.cs(892,35): warning CS0618: 'DiscoveryClient.GetEndpoints(StringCollection)' is obsolete: 'Use GetEndpointsAsync instead.' [/src/src/EdgeGateway.Host/EdgeGateway.Host.csproj]
#40 37.31 /src/src/EdgeGateway.Host/Adapters/AdapterDiscoveryService.cs(135,36): warning CS0618: 'DiscoveryClient.Create(Uri, EndpointConfiguration)' is obsolete: 'Use CreateAsync with telemetry parameter instead.' [/src/src/EdgeGateway.Host/EdgeGateway.Host.csproj]
#40 37.31 /src/src/EdgeGateway.Host/Adapters/AdapterDiscoveryService.cs(138,24): warning CS0618: 'DiscoveryClient.GetEndpoints(StringCollection)' is obsolete: 'Use GetEndpointsAsync instead.' [/src/src/EdgeGateway.Host/EdgeGateway.Host.csproj]
#40 37.31 /src/src/EdgeGateway.Host/Kpi/EnergyEngine.cs(29,45): warning DAP005: 1 candidate Dapper methods detected, but none have Dapper.AOT enabled (https://aot.dapperlib.dev/rules/DAP005) [/src/src/EdgeGateway.Host/EdgeGateway.Host.csproj]
#40 37.59   EdgeGateway.Host -> /src/src/EdgeGateway.Host/bin/Release/net8.0/linux-x64/EdgeGateway.Host.dll
#40 92.84   EdgeGateway.Host -> /app/publish/
#40 DONE 93.0s

#41 [edge-gateway build 10/10] COPY --from=frontend /src/EdgeGateway.Host/wwwroot/ /app/publish/wwwroot/
#41 DONE 0.1s

#42 [edge-gateway final 4/5] COPY --from=build /app/publish/ .
#42 DONE 0.3s

#43 [edge-gateway final 5/5] COPY docs/modbus_register_map.json ./
#43 DONE 0.0s

#44 [edge-gateway] exporting to image
#44 exporting layers
#44 exporting layers 0.8s done
#44 writing image sha256:14a27d619c7c9881ab23bd74081a313c9db8f5874361869726db93aafc089619 done
#44 naming to docker.io/library/edgegateway:latest done
#44 DONE 0.8s

#45 [edge-gateway] resolving provenance for metadata file
#45 DONE 0.0s
 edge-gateway  Built
 plant-simulator  Built
 Network edgegateway_edge-proxy-net  Creating
 Network edgegateway_edge-proxy-net  Created
 Network edgegateway_edge-tunnel-net  Creating
 Network edgegateway_edge-tunnel-net  Created
 Network edgegateway_default  Creating
 Network edgegateway_default  Created
 Network edgegateway_edge-net  Creating
 Network edgegateway_edge-net  Created
 Volume "edgegateway_mosquitto-log"  Creating
 Volume "edgegateway_mosquitto-log"  Created
 Volume "edgegateway_edge-data-passive"  Creating
 Volume "edgegateway_edge-data-passive"  Created
 Volume "edgegateway_edge-data"  Creating
 Volume "edgegateway_edge-data"  Created
 Volume "edgegateway_edge-ha"  Creating
 Volume "edgegateway_edge-ha"  Created
 Volume "edgegateway_edge-reports"  Creating
 Volume "edgegateway_edge-reports"  Created
 Volume "edgegateway_mosquitto-config"  Creating
 Volume "edgegateway_mosquitto-config"  Created
 Volume "edgegateway_mosquitto-data"  Creating
 Volume "edgegateway_mosquitto-data"  Created
 Container mosquitto  Creating
 Container edge-storage-init  Creating
 Container mosquitto  Created
 Container edge-storage-init  Created
 Container plant-simulator  Creating
 Container plant-simulator  Created
 Container edge-gateway  Creating
 Container edge-gateway  Created
 Container edge-ha-router  Creating
 Container edge-ha-router  Created
 Container mosquitto  Starting
 Container edge-storage-init  Starting
 Container edge-storage-init  Started
 Container mosquitto  Started
 Container edge-storage-init  Waiting
 Container edge-storage-init  Exited
 Container plant-simulator  Starting
 Container plant-simulator  Started
 Container edge-storage-init  Waiting
 Container edge-storage-init  Exited
 Container edge-gateway  Starting
 Container edge-gateway  Started
 Container edge-ha-router  Starting
 Container edge-ha-router  Started
Real discovery/import/telemetry commissioning passed for OPC UA, Modbus TCP, and MQTT.
Migration shadow smoke failed: {'id': '5dcb65bfaff54247a76db19654638f06', 'name': 'CI Brownfield Shadow 1787076566', 'sourceSystem': 'Legacy SCADA CI reference', 'scope': 'Runtime qualification', 'state': 1, 'requiredParityPercent': 99.5, 'requiredCoveragePercent': 100, 'createdAt': '2026-08-18T18:09:26.2404167+00:00', 'updatedAt': '2026-08-18T18:09:26.2567196+00:00'}
NAME              IMAGE                    COMMAND                  SERVICE           CREATED          STATUS                    PORTS
edge-gateway      edgegateway:latest       "dotnet EdgeGateway.…"   edge-gateway      40 seconds ago   Up 38 seconds (healthy)   8080/tcp
edge-ha-router    haproxy:3.2-alpine       "docker-entrypoint.s…"   edge-ha-router    40 seconds ago   Up 37 seconds (healthy)   0.0.0.0:8080->8080/tcp, [::]:8080->8080/tcp
mosquitto         eclipse-mosquitto:2      "/docker-entrypoint.…"   mosquitto         40 seconds ago   Up 39 seconds             0.0.0.0:1883->1883/tcp, [::]:1883->1883/tcp, 0.0.0.0:9001->9001/tcp, [::]:9001->9001/tcp
plant-simulator   plant-simulator:latest   "python -u plant_sim…"   plant-simulator   40 seconds ago   Up 38 seconds (healthy)   0.0.0.0:5020->5020/tcp, [::]:5020->5020/tcp, 0.0.0.0:50000->50000/tcp, [::]:50000->50000/tcp
edge-gateway     | [18:09:01 WRN] OpcUa 'opcua-primary': abone olunacak etiket yok. Etiket keşfi/içe aktarımı yapıldı mı?
edge-gateway     | [18:09:01 INF] OpcUa 'opcua-primary' etiket eşlemeleri güncellendi (0 etiket), abonelik yenilendi.
edge-gateway     | [18:09:01 INF] Adaptör 'opcua-primary' (OpcUa) için 0 etiket senkronize edildi.
edge-gateway     | [18:09:01 INF] ModbusTcp 'modbus-primary' tarama dongusu basladi (aralik: 1000ms).
edge-gateway     | [18:09:01 INF] ModbusTcp 'modbus-primary' etiket eslemeleri guncellendi (0 etiket).
edge-gateway     | [18:09:01 INF] Adaptör 'modbus-primary' (ModbusTcp) için 0 etiket senkronize edildi.
plant-simulator  | [plant] Unified Boiler & Water-Treatment Plant simulator starting…
plant-simulator  | [modbus] listening on 0.0.0.0:5020 (20 registers)
plant-simulator  | [mqtt] connected to mosquitto:1883
plant-simulator  | [opcua] endpoint opc.tcp://0.0.0.0:50000/ ns=2 (21 variables)
plant-simulator  | [plant] simulator online — 61 tags streaming (21 OPC UA / 20 Modbus / 20 MQTT)
edge-gateway     | [18:09:01 INF] OpcUa 'ci-opc-dynamic' etiket eşlemeleri güncellendi (0 etiket); adaptör henüz başlatılmadı.
edge-gateway     | [18:09:01 INF] Adaptör 'ci-opc-dynamic' (OpcUa) için 0 etiket senkronize edildi.
edge-gateway     | [18:09:01 INF] Adaptör 'mqtt-primary' (MqttTest) için 0 etiket senkronize edildi.
edge-gateway     | [18:09:01 INF] OpcUa 'ci-opc-dynamic': İstemci sertifikası hazır (2048-bit).
edge-gateway     | [18:09:01 INF] OpcUa 'ci-opc-dynamic': Seçilen uç nokta — http://opcfoundation.org/UA/SecurityPolicy#None, None
edge-gateway     | [18:09:01 WRN] OpcUa 'ci-opc-dynamic': abone olunacak etiket yok. Etiket keşfi/içe aktarımı yapıldı mı?
edge-gateway     | [18:09:01 INF] OpcUa 'ci-opc-dynamic' başlatıldı: opc.tcp://plant-simulator:50000, 0 etiket abone edildi.
edge-gateway     | [18:09:01 INF] Adaptör başlatıldı: ci-opc-dynamic
edge-gateway     | [18:09:01 INF] Adaptör örneği oluşturuldu: ci-opc-dynamic (OpcUa plant-simulator:50000)
edge-gateway     | [18:09:01 INF] Adaptör kaydedildi: ci-modbus-dynamic (ModbusTcp)
edge-gateway     | [18:09:01 WRN] OpcUa 'opcua-primary': abone olunacak etiket yok. Etiket keşfi/içe aktarımı yapıldı mı?
edge-gateway     | [18:09:01 INF] OpcUa 'opcua-primary' etiket eşlemeleri güncellendi (0 etiket), abonelik yenilendi.
edge-gateway     | [18:09:01 INF] Adaptör 'opcua-primary' (OpcUa) için 0 etiket senkronize edildi.
edge-gateway     | [18:09:01 INF] ModbusTcp 'modbus-primary' tarama dongusu basladi (aralik: 1000ms).
edge-gateway     | [18:09:01 INF] ModbusTcp 'modbus-primary' etiket eslemeleri guncellendi (0 etiket).
edge-gateway     | [18:09:01 INF] Adaptör 'modbus-primary' (ModbusTcp) için 0 etiket senkronize edildi.
edge-gateway     | [18:09:01 INF] ModbusTcp 'ci-modbus-dynamic' etiket eslemeleri guncellendi (0 etiket).
edge-gateway     | [18:09:01 INF] Adaptör 'ci-modbus-dynamic' (ModbusTcp) için 0 etiket senkronize edildi.
edge-gateway     | [18:09:01 WRN] OpcUa 'ci-opc-dynamic': abone olunacak etiket yok. Etiket keşfi/içe aktarımı yapıldı mı?
edge-gateway     | [18:09:01 INF] OpcUa 'ci-opc-dynamic' etiket eşlemeleri güncellendi (0 etiket), abonelik yenilendi.
edge-gateway     | [18:09:01 INF] Adaptör 'ci-opc-dynamic' (OpcUa) için 0 etiket senkronize edildi.
edge-gateway     | [18:09:01 INF] Adaptör 'mqtt-primary' (MqttTest) için 0 etiket senkronize edildi.
edge-gateway     | [18:09:01 INF] ModbusTcp 'ci-modbus-dynamic' baglandi: plant-simulator:5020
edge-gateway     | [18:09:01 INF] ModbusTcp 'ci-modbus-dynamic' tarama dongusu basladi (aralik: 500ms).
edge-gateway     | [18:09:01 INF] Adaptör başlatıldı: ci-modbus-dynamic
edge-gateway     | [18:09:01 INF] Adaptör örneği oluşturuldu: ci-modbus-dynamic (ModbusTcp plant-simulator:5020)
edge-gateway     | [18:09:01 INF] Adaptör kaydedildi: ci-mqtt-dynamic (MqttTest)
edge-gateway     | [18:09:01 WRN] OpcUa 'opcua-primary': abone olunacak etiket yok. Etiket keşfi/içe aktarımı yapıldı mı?
edge-gateway     | [18:09:01 INF] OpcUa 'opcua-primary' etiket eşlemeleri güncellendi (0 etiket), abonelik yenilendi.
edge-gateway     | [18:09:01 INF] Adaptör 'opcua-primary' (OpcUa) için 0 etiket senkronize edildi.
edge-gateway     | [18:09:01 INF] ModbusTcp 'modbus-primary' tarama dongusu basladi (aralik: 1000ms).
edge-gateway     | [18:09:01 INF] ModbusTcp 'modbus-primary' etiket eslemeleri guncellendi (0 etiket).
edge-gateway     | [18:09:01 INF] Adaptör 'modbus-primary' (ModbusTcp) için 0 etiket senkronize edildi.
edge-gateway     | [18:09:01 INF] ModbusTcp 'ci-modbus-dynamic' tarama dongusu basladi (aralik: 500ms).
edge-gateway     | [18:09:01 INF] ModbusTcp 'ci-modbus-dynamic' etiket eslemeleri guncellendi (0 etiket).
edge-gateway     | [18:09:01 INF] Adaptör 'ci-modbus-dynamic' (ModbusTcp) için 0 etiket senkronize edildi.
edge-gateway     | [18:09:01 WRN] OpcUa 'ci-opc-dynamic': abone olunacak etiket yok. Etiket keşfi/içe aktarımı yapıldı mı?
edge-gateway     | [18:09:01 INF] OpcUa 'ci-opc-dynamic' etiket eşlemeleri güncellendi (0 etiket), abonelik yenilendi.
edge-gateway     | [18:09:01 INF] Adaptör 'ci-opc-dynamic' (OpcUa) için 0 etiket senkronize edildi.
edge-gateway     | [18:09:01 INF] Adaptör 'ci-mqtt-dynamic' (MqttTest) için 0 etiket senkronize edildi.
edge-gateway     | [18:09:01 INF] Adaptör 'mqtt-primary' (MqttTest) için 0 etiket senkronize edildi.
edge-gateway     | [18:09:01 INF] MqttTestAdapter baslatildi: mosquitto:1883, topic=#
edge-gateway     | [18:09:01 INF] Adaptör başlatıldı: ci-mqtt-dynamic
edge-gateway     | [18:09:01 INF] Adaptör örneği oluşturuldu: ci-mqtt-dynamic (Mqtt mosquitto:1883)
edge-gateway     | [18:09:01 INF] MqttTestAdapter mosquitto'ya baglandi.
edge-gateway     | [18:09:01 INF] Tag discovery requested: adapterType=configured, connectionString=(redacted)
edge-gateway     | [18:09:01 INF] MqttTestAdapter abone oldu: #
edge-gateway     | [18:09:01 INF] Etiket keşfi başlıyor: adapterType=ci-opc-dynamic (kanonik=opcua), connectionString=(configured connection)
edge-gateway     | [18:09:01 INF] OPC UA kesif baslatiliyor: opc.tcp://plant-simulator:50000
edge-gateway     | [18:09:01 INF] OPC UA kesif: İstemci sertifikası hazır (2048-bit).
edge-gateway     | [18:09:01 INF] OPC UA kesif: Seçilen uç nokta — http://opcfoundation.org/UA/SecurityPolicy#None, None
edge-gateway     | [18:09:01 INF] OPC UA kesif: Baglanti basarili, node taramasi basliyor.
edge-gateway     | [18:09:01 INF] OPC UA kesif: 21/21 etiketin veri tipi sunucudan cozumlendi.
edge-gateway     | [18:09:01 INF] Etiket keşfi tamamlandı: 21 etiket, 0 hata.
edge-gateway     | [18:09:01 INF] Tag discovery completed: 21 tags found, errors=0
edge-gateway     | [18:09:01 WRN] OpcUa 'opcua-primary': abone olunacak etiket yok. Etiket keşfi/içe aktarımı yapıldı mı?
edge-gateway     | [18:09:01 INF] OpcUa 'opcua-primary' etiket eşlemeleri güncellendi (0 etiket), abonelik yenilendi.
edge-gateway     | [18:09:01 INF] Adaptör 'opcua-primary' (OpcUa) için 0 etiket senkronize edildi.
edge-gateway     | [18:09:01 INF] ModbusTcp 'modbus-primary' tarama dongusu basladi (aralik: 1000ms).
edge-gateway     | [18:09:01 INF] ModbusTcp 'modbus-primary' etiket eslemeleri guncellendi (0 etiket).
edge-gateway     | [18:09:01 INF] Adaptör 'modbus-primary' (ModbusTcp) için 0 etiket senkronize edildi.
edge-gateway     | [18:09:01 INF] ModbusTcp 'ci-modbus-dynamic' tarama dongusu basladi (aralik: 500ms).
edge-gateway     | [18:09:01 INF] ModbusTcp 'ci-modbus-dynamic' etiket eslemeleri guncellendi (0 etiket).
edge-gateway     | [18:09:01 INF] Adaptör 'ci-modbus-dynamic' (ModbusTcp) için 0 etiket senkronize edildi.
edge-gateway     | [18:09:01 INF] OpcUa 'ci-opc-dynamic' abonelik oluşturuldu: 3/3 öğe aktif, yayın aralığı 500ms.
edge-gateway     | [18:09:01 INF] OpcUa 'ci-opc-dynamic' etiket eşlemeleri güncellendi (3 etiket), abonelik yenilendi.
edge-gateway     | [18:09:01 INF] Adaptör 'ci-opc-dynamic' (OpcUa) için 3 etiket senkronize edildi.
edge-gateway     | [18:09:01 INF] Adaptör 'ci-mqtt-dynamic' (MqttTest) için 0 etiket senkronize edildi.
edge-gateway     | [18:09:01 INF] Adaptör 'mqtt-primary' (MqttTest) için 0 etiket senkronize edildi.
edge-gateway     | [18:09:01 INF] Hesaplanan etiketler yüklendi: 0 tanım (0 devre dışı), 0 kaynak etiket izleniyor.
edge-gateway     | [18:09:01 INF] Etiket içe aktarımı: 3 kaydedildi, 3 etiket adaptörlere abone edildi.
edge-gateway     | [18:09:01 INF] Tag discovery requested: adapterType=configured, connectionString=(redacted)
edge-gateway     | [18:09:01 INF] Etiket keşfi başlıyor: adapterType=ci-modbus-dynamic (kanonik=modbus), connectionString=(configured connection)
edge-gateway     | [18:09:01 INF] Modbus kesif: plant-simulator:5020 uzerinde 40001-40100 holding register araligi taranıyor.
edge-gateway     | [18:09:01 INF] Etiket keşfi tamamlandı: 20 etiket, 0 hata.
edge-gateway     | [18:09:01 INF] Tag discovery completed: 20 tags found, errors=0
edge-gateway     | [18:09:01 WRN] OpcUa 'opcua-primary': abone olunacak etiket yok. Etiket keşfi/içe aktarımı yapıldı mı?
edge-gateway     | [18:09:01 INF] OpcUa 'opcua-primary' etiket eşlemeleri güncellendi (0 etiket), abonelik yenilendi.
edge-gateway     | [18:09:01 INF] Adaptör 'opcua-primary' (OpcUa) için 0 etiket senkronize edildi.
edge-gateway     | [18:09:01 INF] ModbusTcp 'modbus-primary' tarama dongusu basladi (aralik: 1000ms).
edge-gateway     | [18:09:01 INF] ModbusTcp 'modbus-primary' etiket eslemeleri guncellendi (0 etiket).
edge-gateway     | [18:09:01 INF] Adaptör 'modbus-primary' (ModbusTcp) için 0 etiket senkronize edildi.
edge-gateway     | [18:09:01 INF] ModbusTcp 'ci-modbus-dynamic' tarama dongusu basladi (aralik: 500ms).
edge-gateway     | [18:09:01 INF] ModbusTcp 'ci-modbus-dynamic' etiket eslemeleri guncellendi (3 etiket).
edge-gateway     | [18:09:01 INF] Adaptör 'ci-modbus-dynamic' (ModbusTcp) için 3 etiket senkronize edildi.
edge-gateway     | [18:09:01 INF] OpcUa 'ci-opc-dynamic' abonelik oluşturuldu: 3/3 öğe aktif, yayın aralığı 500ms.
edge-gateway     | [18:09:01 INF] OpcUa 'ci-opc-dynamic' etiket eşlemeleri güncellendi (3 etiket), abonelik yenilendi.
edge-gateway     | [18:09:01 INF] Adaptör 'ci-opc-dynamic' (OpcUa) için 3 etiket senkronize edildi.
edge-gateway     | [18:09:01 INF] Adaptör 'ci-mqtt-dynamic' (MqttTest) için 0 etiket senkronize edildi.
edge-gateway     | [18:09:01 INF] Adaptör 'mqtt-primary' (MqttTest) için 0 etiket senkronize edildi.
edge-gateway     | [18:09:01 INF] Hesaplanan etiketler yüklendi: 0 tanım (0 devre dışı), 0 kaynak etiket izleniyor.
edge-gateway     | [18:09:01 INF] Etiket içe aktarımı: 3 kaydedildi, 6 etiket adaptörlere abone edildi.
edge-gateway     | [18:09:01 INF] Tag discovery requested: adapterType=configured, connectionString=(redacted)
edge-gateway     | [18:09:01 INF] Etiket keşfi başlıyor: adapterType=ci-mqtt-dynamic (kanonik=mqtt), connectionString=(configured connection)
edge-gateway     | [18:09:01 INF] MQTT kesif: mosquitto:1883 uzerinde '#' dinleniyor (5sn).
edge-gateway     | [18:09:06 INF] Etiket keşfi tamamlandı: 21 etiket, 0 hata.
edge-gateway     | [18:09:06 INF] Tag discovery completed: 21 tags found, errors=0
edge-gateway     | [18:09:06 WRN] OpcUa 'opcua-primary': abone olunacak etiket yok. Etiket keşfi/içe aktarımı yapıldı mı?
edge-gateway     | [18:09:06 INF] OpcUa 'opcua-primary' etiket eşlemeleri güncellendi (0 etiket), abonelik yenilendi.
edge-gateway     | [18:09:06 INF] Adaptör 'opcua-primary' (OpcUa) için 0 etiket senkronize edildi.
edge-gateway     | [18:09:06 INF] ModbusTcp 'modbus-primary' tarama dongusu basladi (aralik: 1000ms).
edge-gateway     | [18:09:06 INF] ModbusTcp 'modbus-primary' etiket eslemeleri guncellendi (0 etiket).
edge-gateway     | [18:09:06 INF] Adaptör 'modbus-primary' (ModbusTcp) için 0 etiket senkronize edildi.
edge-gateway     | [18:09:06 INF] ModbusTcp 'ci-modbus-dynamic' tarama dongusu basladi (aralik: 500ms).
edge-gateway     | [18:09:06 INF] ModbusTcp 'ci-modbus-dynamic' etiket eslemeleri guncellendi (3 etiket).
edge-gateway     | [18:09:06 INF] Adaptör 'ci-modbus-dynamic' (ModbusTcp) için 3 etiket senkronize edildi.
edge-gateway     | [18:09:06 INF] OpcUa 'ci-opc-dynamic' abonelik oluşturuldu: 3/3 öğe aktif, yayın aralığı 500ms.
edge-gateway     | [18:09:06 INF] OpcUa 'ci-opc-dynamic' etiket eşlemeleri güncellendi (3 etiket), abonelik yenilendi.
edge-gateway     | [18:09:06 INF] Adaptör 'ci-opc-dynamic' (OpcUa) için 3 etiket senkronize edildi.
edge-gateway     | [18:09:06 INF] MqttTestAdapter 'ci-mqtt-dynamic' etiket eslemeleri guncellendi (3). Konu: #
edge-gateway     | [18:09:06 INF] Adaptör 'ci-mqtt-dynamic' (MqttTest) için 3 etiket senkronize edildi.
edge-gateway     | [18:09:06 INF] Adaptör 'mqtt-primary' (MqttTest) için 0 etiket senkronize edildi.
edge-gateway     | [18:09:06 INF] Hesaplanan etiketler yüklendi: 0 tanım (0 devre dışı), 0 kaynak etiket izleniyor.
edge-gateway     | [18:09:06 INF] Etiket içe aktarımı: 3 kaydedildi, 9 etiket adaptörlere abone edildi.
mosquitto        | 1787076526: Info: running mosquitto as user: mosquitto.
mosquitto        | 1787076526: mosquitto version 2.1.2 starting
mosquitto        | 1787076526: Config loaded from /mosquitto/config/mosquitto.conf.
mosquitto        | 1787076526: Bridge support available.
mosquitto        | 1787076526: Persistence support available.
mosquitto        | 1787076526: TLS support available.
mosquitto        | 1787076526: TLS-PSK support available.
mosquitto        | 1787076526: Websockets support available.
mosquitto        | 1787076526: Opening ipv4 listen socket on port 1883.
mosquitto        | 1787076526: Opening ipv6 listen socket on port 1883.
mosquitto        | 1787076526: Opening http api listen socket on port 9883.
mosquitto        | 1787076526: Using http_dir /usr/share/mosquitto/dashboard/
mosquitto        | 1787076526: mosquitto version 2.1.2 running
mosquitto        | 1787076528: New connection from 172.19.0.3:45903 on port 1883.
mosquitto        | 1787076528: New client connected from 172.19.0.3:45903 as plant-simulator (p4, c1, k30).
mosquitto        | 1787076531: New connection from 172.19.0.4:45102 on port 1883.
mosquitto        | 1787076531: New client connected from 172.19.0.4:45102 as edge-gateway-e8b449f8c41a4786869411c030880d78 (p4, c1, k30).
mosquitto        | 1787076541: New connection from 127.0.0.1:37494 on port 1883.
mosquitto        | 1787076541: New client connected from 127.0.0.1:37494 as auto-E5A3E251-930C-C4AF-F92B-55172EB6D3E1 (p4, c1, k60).
mosquitto        | 1787076541: Client auto-E5A3E251-930C-C4AF-F92B-55172EB6D3E1 [127.0.0.1:37494] disconnected.
mosquitto        | 1787076541: New connection from 172.19.0.4:55888 on port 1883.
mosquitto        | 1787076541: New client connected from 172.19.0.4:55888 as edge-gateway-d15a8634046245a685948560f676ecb3 (p4, c1, k30).
mosquitto        | 1787076541: New connection from 172.19.0.4:55900 on port 1883.
mosquitto        | 1787076541: New client connected from 172.19.0.4:55900 as edge-discovery-64fe2608a87043ef8218079097f6a892 (p4, c1, k15).
mosquitto        | 1787076542: New connection from 127.0.0.1:37496 on port 1883.
mosquitto        | 1787076542: New client connected from 127.0.0.1:37496 as auto-F5516ECE-F142-9141-CAA6-1D43A2DB4B8E (p4, c1, k60).
mosquitto        | 1787076542: Client auto-F5516ECE-F142-9141-CAA6-1D43A2DB4B8E [127.0.0.1:37496] disconnected.
mosquitto        | 1787076543: New connection from 127.0.0.1:37498 on port 1883.
mosquitto        | 1787076543: New client connected from 127.0.0.1:37498 as auto-F1C44EBE-A993-29A9-33FD-D1076199A3DC (p4, c1, k60).
mosquitto        | 1787076543: Client auto-F1C44EBE-A993-29A9-33FD-D1076199A3DC [127.0.0.1:37498] disconnected.
mosquitto        | 1787076544: New connection from 127.0.0.1:37512 on port 1883.
mosquitto        | 1787076544: New client connected from 127.0.0.1:37512 as auto-11D7816F-EE5D-F377-927A-D93796C3B9A3 (p4, c1, k60).
mosquitto        | 1787076544: Client auto-11D7816F-EE5D-F377-927A-D93796C3B9A3 [127.0.0.1:37512] disconnected.
mosquitto        | 1787076545: New connection from 127.0.0.1:37520 on port 1883.
mosquitto        | 1787076545: New client connected from 127.0.0.1:37520 as auto-288FD4E1-F10D-A30B-3EF9-189BBD7F7DB7 (p4, c1, k60).
mosquitto        | 1787076545: Client auto-288FD4E1-F10D-A30B-3EF9-189BBD7F7DB7 [127.0.0.1:37520] disconnected.
mosquitto        | 1787076546: New connection from 127.0.0.1:37522 on port 1883.
mosquitto        | 1787076546: New client connected from 127.0.0.1:37522 as auto-93EA8A19-6E5E-CC33-E058-AD364DE501CF (p4, c1, k60).
mosquitto        | 1787076546: Client auto-93EA8A19-6E5E-CC33-E058-AD364DE501CF [127.0.0.1:37522] disconnected.
mosquitto        | 1787076546: Client edge-discovery-64fe2608a87043ef8218079097f6a892 [172.19.0.4:55900] disconnected.
mosquitto        | 1787076547: New connection from 127.0.0.1:44680 on port 1883.
mosquitto        | 1787076547: New client connected from 127.0.0.1:44680 as auto-8CF151FF-E129-A1FC-E75F-8E17B3A7CD64 (p4, c1, k60).
mosquitto        | 1787076547: Client auto-8CF151FF-E129-A1FC-E75F-8E17B3A7CD64 [127.0.0.1:44680] disconnected.
mosquitto        | 1787076548: New connection from 127.0.0.1:44692 on port 1883.
mosquitto        | 1787076548: New client connected from 127.0.0.1:44692 as auto-041C576C-E694-B714-85F1-48F4AE691770 (p4, c1, k60).
mosquitto        | 1787076548: Client auto-041C576C-E694-B714-85F1-48F4AE691770 [127.0.0.1:44692] disconnected.
mosquitto        | 1787076549: New connection from 127.0.0.1:44706 on port 1883.
mosquitto        | 1787076549: New client connected from 127.0.0.1:44706 as auto-134D9D1B-E001-9361-F462-F4EEE707E374 (p4, c1, k60).
mosquitto        | 1787076549: Client auto-134D9D1B-E001-9361-F462-F4EEE707E374 [127.0.0.1:44706] disconnected.
mosquitto        | 1787076550: New connection from 127.0.0.1:44716 on port 1883.
mosquitto        | 1787076550: New client connected from 127.0.0.1:44716 as auto-9E50948B-7521-072F-DD60-FE82D66BAADC (p4, c1, k60).
mosquitto        | 1787076550: Client auto-9E50948B-7521-072F-DD60-FE82D66BAADC [127.0.0.1:44716] disconnected.
mosquitto        | 1787076551: New connection from 127.0.0.1:44722 on port 1883.
mosquitto        | 1787076551: New client connected from 127.0.0.1:44722 as auto-87EDC62E-0707-2B97-1A74-C14852AEB70D (p4, c1, k60).
mosquitto        | 1787076551: Client auto-87EDC62E-0707-2B97-1A74-C14852AEB70D [127.0.0.1:44722] disconnected.
mosquitto        | 1787076552: New connection from 127.0.0.1:44732 on port 1883.
mosquitto        | 1787076552: New client connected from 127.0.0.1:44732 as auto-A3D8D373-062C-8258-DD1A-6C2F3CB06B2F (p4, c1, k60).
mosquitto        | 1787076552: Client auto-A3D8D373-062C-8258-DD1A-6C2F3CB06B2F [127.0.0.1:44732] disconnected.
mosquitto        | 1787076553: New connection from 127.0.0.1:44736 on port 1883.
mosquitto        | 1787076553: New client connected from 127.0.0.1:44736 as auto-F46FECC1-AEDE-D747-EFA2-015560DFDCB3 (p4, c1, k60).
mosquitto        | 1787076553: Client auto-F46FECC1-AEDE-D747-EFA2-015560DFDCB3 [127.0.0.1:44736] disconnected.
mosquitto        | 1787076554: New connection from 127.0.0.1:44752 on port 1883.
mosquitto        | 1787076554: New client connected from 127.0.0.1:44752 as auto-782ED9DB-30EF-DED9-BD2B-D0137E564882 (p4, c1, k60).
mosquitto        | 1787076554: Client auto-782ED9DB-30EF-DED9-BD2B-D0137E564882 [127.0.0.1:44752] disconnected.
mosquitto        | 1787076555: New connection from 127.0.0.1:44756 on port 1883.
mosquitto        | 1787076555: New client connected from 127.0.0.1:44756 as auto-8F7355EB-B074-22A3-7AB4-6E62B7B5DD3E (p4, c1, k60).
mosquitto        | 1787076555: Client auto-8F7355EB-B074-22A3-7AB4-6E62B7B5DD3E [127.0.0.1:44756] disconnected.
mosquitto        | 1787076556: New connection from 127.0.0.1:44768 on port 1883.
mosquitto        | 1787076556: New client connected from 127.0.0.1:44768 as auto-C314A85F-D673-0CDC-A854-7F9F68C1C2C4 (p4, c1, k60).
mosquitto        | 1787076556: Client auto-C314A85F-D673-0CDC-A854-7F9F68C1C2C4 [127.0.0.1:44768] disconnected.
mosquitto        | 1787076557: New connection from 127.0.0.1:60310 on port 1883.
mosquitto        | 1787076557: New client connected from 127.0.0.1:60310 as auto-5ABE7C61-2F4A-8CA6-74B1-E83E74314FCD (p4, c1, k60).
mosquitto        | 1787076557: Client auto-5ABE7C61-2F4A-8CA6-74B1-E83E74314FCD [127.0.0.1:60310] disconnected.
mosquitto        | 1787076558: New connection from 127.0.0.1:60324 on port 1883.
mosquitto        | 1787076558: New client connected from 127.0.0.1:60324 as auto-888E7154-A08F-5055-5DA9-21B2AC7EC0EE (p4, c1, k60).
mosquitto        | 1787076558: Client auto-888E7154-A08F-5055-5DA9-21B2AC7EC0EE [127.0.0.1:60324] disconnected.
mosquitto        | 1787076559: New connection from 127.0.0.1:60330 on port 1883.
mosquitto        | 1787076559: New client connected from 127.0.0.1:60330 as auto-10F9C2C1-7F43-ACC2-D730-B294CAA133D0 (p4, c1, k60).
mosquitto        | 1787076559: Client auto-10F9C2C1-7F43-ACC2-D730-B294CAA133D0 [127.0.0.1:60330] disconnected.
mosquitto        | 1787076560: New connection from 127.0.0.1:60332 on port 1883.
mosquitto        | 1787076560: New client connected from 127.0.0.1:60332 as auto-9EDC7514-7B81-08E3-5827-10C7631F3519 (p4, c1, k60).
mosquitto        | 1787076560: Client auto-9EDC7514-7B81-08E3-5827-10C7631F3519 [127.0.0.1:60332] disconnected.
edge-ha-router   | [NOTICE]   (1) : Initializing new worker (8)
edge-ha-router   | [NOTICE]   (8) : [/usr/local/etc/haproxy/haproxy.cfg:43] : 'server elected_gateway/passive' : could not resolve address 'edge-gateway-passive-proxy', disabling server.
edge-ha-router   | [NOTICE]   (1) : Loading success.
edge-ha-router   | client=172.31.237.1 via=172.31.237.1:48586 [18/Aug/2026:18:09:00.785] edge_gateway elected_gateway/primary 0/0/1/2/3 200 862 "GET /health/ready HTTP/1.1"
edge-ha-router   | client=172.31.237.1 via=172.31.237.1:48598 [18/Aug/2026:18:09:00.903] edge_gateway elected_gateway/primary 0/0/2/91/93 200 1027 "POST /api/auth/login HTTP/1.1"
edge-ha-router   | client=172.31.237.1 via=172.31.237.1:48614 [18/Aug/2026:18:09:00.998] edge_gateway elected_gateway/primary 0/0/0/295/297 201 854 "POST /api/adapters HTTP/1.1"
edge-ha-router   | client=172.31.237.1 via=172.31.237.1:48626 [18/Aug/2026:18:09:01.297] edge_gateway elected_gateway/primary 0/0/0/6/6 201 866 "POST /api/adapters HTTP/1.1"
edge-ha-router   | client=172.31.237.1 via=172.31.237.1:48636 [18/Aug/2026:18:09:01.305] edge_gateway elected_gateway/primary 0/0/0/5/5 201 850 "POST /api/adapters HTTP/1.1"
edge-ha-router   | client=172.31.237.1 via=172.31.237.1:48640 [18/Aug/2026:18:09:01.311] edge_gateway elected_gateway/primary 0/0/0/441/442 200 16559 "POST /api/tags/discover HTTP/1.1"
edge-ha-router   | client=172.31.237.1 via=172.31.237.1:48642 [18/Aug/2026:18:09:01.755] edge_gateway elected_gateway/primary 0/0/0/49/49 200 609 "POST /api/tags/discover/import HTTP/1.1"
edge-ha-router   | client=172.31.237.1 via=172.31.237.1:48650 [18/Aug/2026:18:09:01.806] edge_gateway elected_gateway/primary 0/0/0/27/27 200 13873 "POST /api/tags/discover HTTP/1.1"
edge-ha-router   | client=172.31.237.1 via=172.31.237.1:48664 [18/Aug/2026:18:09:01.835] edge_gateway elected_gateway/primary 0/0/0/15/15 200 609 "POST /api/tags/discover/import HTTP/1.1"
edge-ha-router   | client=127.0.0.1 via=127.0.0.1:35950 [18/Aug/2026:18:09:03.834] edge_gateway elected_gateway/primary 0/0/0/2/2 200 862 "GET /health/ready HTTP/1.1"
edge-ha-router   | client=172.31.237.1 via=172.31.237.1:48678 [18/Aug/2026:18:09:01.852] edge_gateway elected_gateway/primary 0/0/0/5014/5014 200 15719 "POST /api/tags/discover HTTP/1.1"
edge-ha-router   | client=172.31.237.1 via=172.31.237.1:49326 [18/Aug/2026:18:09:06.868] edge_gateway elected_gateway/primary 0/0/0/11/11 200 609 "POST /api/tags/discover/import HTTP/1.1"
edge-ha-router   | client=172.31.237.1 via=172.31.237.1:49334 [18/Aug/2026:18:09:06.880] edge_gateway elected_gateway/primary 0/0/0/11/11 200 1209 "GET /api/adapters/ci-mqtt-dynamic/commissioning HTTP/1.1"
edge-ha-router   | client=172.31.237.1 via=172.31.237.1:49336 [18/Aug/2026:18:09:06.893] edge_gateway elected_gateway/primary 0/0/0/2/2 200 1208 "GET /api/adapters/ci-opc-dynamic/commissioning HTTP/1.1"
edge-ha-router   | client=172.31.237.1 via=172.31.237.1:49352 [18/Aug/2026:18:09:06.896] edge_gateway elected_gateway/primary 0/0/0/1/1 200 1210 "GET /api/adapters/ci-modbus-dynamic/commissioning HTTP/1.1"
edge-ha-router   | client=127.0.0.1 via=127.0.0.1:37564 [18/Aug/2026:18:09:08.880] edge_gateway elected_gateway/primary 0/0/0/2/2 200 862 "GET /health/ready HTTP/1.1"
edge-ha-router   | client=172.31.237.1 via=172.31.237.1:49362 [18/Aug/2026:18:09:08.898] edge_gateway elected_gateway/primary 0/0/0/2/2 200 7662 "GET /api/tags/ HTTP/1.1"
edge-ha-router   | client=127.0.0.1 via=127.0.0.1:37584 [18/Aug/2026:18:09:13.925] edge_gateway elected_gateway/primary 0/0/0/1/1 200 862 "GET /health/ready HTTP/1.1"
edge-ha-router   | client=127.0.0.1 via=127.0.0.1:40598 [18/Aug/2026:18:09:18.971] edge_gateway elected_gateway/primary 0/0/0/0/0 200 862 "GET /health/ready HTTP/1.1"
edge-ha-router   | client=127.0.0.1 via=127.0.0.1:40618 [18/Aug/2026:18:09:24.020] edge_gateway elected_gateway/primary 0/0/0/1/1 200 862 "GET /health/ready HTTP/1.1"
edge-ha-router   | client=172.31.237.1 via=172.31.237.1:55844 [18/Aug/2026:18:09:26.180] edge_gateway elected_gateway/primary 0/0/0/1/1 200 862 "GET /health/ready HTTP/1.1"
edge-ha-router   | client=172.31.237.1 via=172.31.237.1:55856 [18/Aug/2026:18:09:26.182] edge_gateway elected_gateway/primary 0/0/0/40/40 200 1027 "POST /api/auth/login HTTP/1.1"
edge-ha-router   | client=172.31.237.1 via=172.31.237.1:55870 [18/Aug/2026:18:09:26.224] edge_gateway elected_gateway/primary 0/0/0/10/10 200 6041 "GET /api/monitoring/snapshots HTTP/1.1"
edge-ha-router   | client=172.31.237.1 via=172.31.237.1:55886 [18/Aug/2026:18:09:26.236] edge_gateway elected_gateway/primary 0/0/0/1/1 200 7662 "GET /api/tags/ HTTP/1.1"
edge-ha-router   | client=172.31.237.1 via=172.31.237.1:55900 [18/Aug/2026:18:09:26.238] edge_gateway elected_gateway/primary 0/0/0/7/7 201 937 "POST /api/migrations/ HTTP/1.1"
edge-ha-router   | client=172.31.237.1 via=172.31.237.1:55906 [18/Aug/2026:18:09:26.247] edge_gateway elected_gateway/primary 0/0/0/6/6 200 873 "PUT /api/migrations/5dcb65bfaff54247a76db19654638f06/mappings HTTP/1.1"
edge-ha-router   | client=172.31.237.1 via=172.31.237.1:55916 [18/Aug/2026:18:09:26.254] edge_gateway elected_gateway/primary 0/0/0/2/2 200 876 "POST /api/migrations/5dcb65bfaff54247a76db19654638f06/start-shadow HTTP/1.1"
mosquitto        | 1787076561: New connection from 127.0.0.1:60348 on port 1883.
mosquitto        | 1787076561: New client connected from 127.0.0.1:60348 as auto-F8359000-2392-65E9-726B-FE70DF6D4EC7 (p4, c1, k60).
mosquitto        | 1787076561: Client auto-F8359000-2392-65E9-726B-FE70DF6D4EC7 [127.0.0.1:60348] disconnected.
mosquitto        | 1787076562: New connection from 127.0.0.1:60350 on port 1883.
mosquitto        | 1787076562: New client connected from 127.0.0.1:60350 as auto-49180773-6473-018C-E89C-5A116A4E52BC (p4, c1, k60).
mosquitto        | 1787076562: Client auto-49180773-6473-018C-E89C-5A116A4E52BC [127.0.0.1:60350] disconnected.
mosquitto        | 1787076563: New connection from 127.0.0.1:60360 on port 1883.
mosquitto        | 1787076563: New client connected from 127.0.0.1:60360 as auto-55456B0D-C96E-3845-6667-1F37D5F02DE7 (p4, c1, k60).
mosquitto        | 1787076563: Client auto-55456B0D-C96E-3845-6667-1F37D5F02DE7 [127.0.0.1:60360] disconnected.
mosquitto        | 1787076564: New connection from 127.0.0.1:60362 on port 1883.
mosquitto        | 1787076564: New client connected from 127.0.0.1:60362 as auto-E0971D8A-6F06-7018-811B-9AD3111C5652 (p4, c1, k60).
mosquitto        | 1787076564: Client auto-E0971D8A-6F06-7018-811B-9AD3111C5652 [127.0.0.1:60362] disconnected.
mosquitto        | 1787076565: New connection from 127.0.0.1:60372 on port 1883.
mosquitto        | 1787076565: New client connected from 127.0.0.1:60372 as auto-4104845F-08CA-C83E-C072-F61626B582E1 (p4, c1, k60).
mosquitto        | 1787076565: Client auto-4104845F-08CA-C83E-C072-F61626B582E1 [127.0.0.1:60372] disconnected.
```
