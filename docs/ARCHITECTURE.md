# EdgeGateway Architecture

EdgeGateway is intentionally a modular monolith. The runtime is one deployable gateway, while module boundaries protect the industrial data path from optional business and intelligence features.

## Architectural planes

### Foundation
Persistence, configuration and deployment primitives. Foundation code must not depend on business modules.

### Data plane
Protocols, telemetry ingestion, historian and alarm evaluation. The data plane is the reliability core: PLC acquisition and alarm processing must continue even when UI, reporting or AI are unavailable.

### Control plane
Identity/security, HA coordination and authenticated supervisory control. Physical writes are fenced by authorization, SBO/control policy and HA leadership.

### Intelligence plane
Maintenance, OEE/KPI, reporting and AI. These modules consume industrial data but must never become runtime dependencies of the data plane.

### Presentation
SCADA/HMI and API presentation concerns. Presentation orchestrates application services but does not own protocol or historian persistence semantics.

## Dependency rule

Dependencies point inward toward Foundation/Data capabilities. In particular:

- Data plane MUST NOT depend on Intelligence or Presentation.
- AI MUST remain advisory-only and MUST NOT own actuator/control paths.
- Control explicitly depends on Security, Protocols and High Availability.
- New modules must be registered in `ModuleCatalog` with explicit source ownership.
- Circular module dependencies are forbidden and tested in CI.

## Why not microservices?

An industrial edge gateway benefits from deterministic local operation, simple offline deployment and low operational overhead. Process boundaries will only be introduced when failure isolation or independent scaling provides measurable plant value. Module boundaries are therefore enforced in code before introducing distributed-system complexity.
