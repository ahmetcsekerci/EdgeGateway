# React + TypeScript + Vite

## Integrated browser stability gate

STAB-1 is run from the repository root with one command:

```bash
npm --prefix frontend run test:e2e
```

The command allocates an unused loopback port, builds the Release host and production frontend, creates a temporary SQLite database, provisions linked domain data and viewer/operator/supervisor/admin accounts, runs Chromium, and removes the database when the host exits. It requires the repository-pinned .NET 8 SDK and Node 24. Install the pinned browser (and Linux system libraries) once with:

```bash
npx --prefix frontend playwright install --with-deps chromium
```

Failures retain screenshots, video, Playwright traces, console/page/network diagnostics, and route timing/request artifacts under `frontend/test-results/`. CI caches `~/.cache/ms-playwright` using the lockfile hash and always publishes that diagnostics directory. The reset endpoint is unavailable unless both `ASPNETCORE_ENVIRONMENT=Testing` and `StabilityTesting:Enabled=true` are set; startup rejects any attempt to enable it in another environment, and every reset requires the process-scoped secret header.

This template provides a minimal setup to get React working in Vite with HMR and some Oxlint rules.

Currently, two official plugins are available:

- [@vitejs/plugin-react](https://github.com/vitejs/vite-plugin-react/blob/main/packages/plugin-react) uses [Oxc](https://oxc.rs)
- [@vitejs/plugin-react-swc](https://github.com/vitejs/vite-plugin-react/blob/main/packages/plugin-react-swc) uses [SWC](https://swc.rs/)

## React Compiler

The React Compiler is not enabled on this template because of its impact on dev & build performances. To add it, see [this documentation](https://react.dev/learn/react-compiler/installation).

## Expanding the Oxlint configuration

If you are developing a production application, we recommend enabling type-aware lint rules by installing `oxlint-tsgolint` and editing `.oxlintrc.json`:

```json
{
  "$schema": "./node_modules/oxlint/configuration_schema.json",
  "plugins": ["react", "typescript", "oxc"],
  "options": {
    "typeAware": true
  },
  "rules": {
    "react/rules-of-hooks": "error",
    "react/only-export-components": ["warn", { "allowConstantExport": true }]
  }
}
```

See the [Oxlint rules documentation](https://oxc.rs/docs/guide/usage/linter/rules) for the full list of rules and categories.
