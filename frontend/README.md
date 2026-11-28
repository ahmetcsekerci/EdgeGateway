# EdgeGateway frontend

The operator interface uses React, TypeScript and Vite. It talks to the ASP.NET API through typed clients in `src/api` and receives live updates through SignalR.

## Development

Use Node.js 22.12 or newer in the Node 22 line. From the repository root:

```bash
npm --prefix frontend ci
npm --prefix frontend run dev
```

Vite's development server proxies `/api` and `/hubs` to `http://localhost:5000`. Start the backend separately as described in [Installation](../docs/INSTALLATION.md).

## Structure

| Path | Purpose |
| --- | --- |
| `src/pages` | Application screens |
| `src/components` | Shared components, designer and SCADA widgets |
| `src/api` | API clients and transport types |
| `src/auth` | Authentication state |
| `src/layouts` | Application shells |
| `e2e` | Playwright setup and browser tests |
| `public` | Icons, branding and other static source assets |

## Checks and build

```bash
npm --prefix frontend run lint
npm --prefix frontend run test
npm --prefix frontend run build
```

The build writes to `../src/EdgeGateway.Host/wwwroot`. Docker runs this step automatically; source publishing requires it first. Generated output is excluded from Git.

## Browser tests

Install Chromium once:

```bash
npm --prefix frontend exec playwright install chromium
```

Then run `npm --prefix frontend run test:e2e`. The harness builds the UI and backend, chooses a loopback port and provisions an isolated test database with role-specific accounts. Failures retain traces, screenshots and other diagnostics under `frontend/test-results/`.

Test reset endpoints require the Testing environment, an explicit fixture flag and a process-scoped secret. They must never be enabled in a deployed demo or field installation.
