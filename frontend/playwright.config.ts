import { defineConfig } from "@playwright/test";

const port = Number(process.env.E2E_PORT);
if (!Number.isInteger(port) || port < 1) throw new Error("E2E_PORT must be allocated by e2e/run.mjs");

export default defineConfig({
  testDir: "./e2e",
  timeout: 45_000,
  fullyParallel: false,
  retries: process.env.CI ? 1 : 0,
  reporter: [["line"], ["html", { outputFolder: "test-results/html", open: "never" }]],
  outputDir: "test-results/artifacts",
  use: {
    baseURL: `http://127.0.0.1:${port}`,
    viewport: { width: 1440, height: 900 },
    trace: "retain-on-failure",
    screenshot: "only-on-failure",
    video: "retain-on-failure",
  },
  webServer: {
    command: "bash e2e/start-host.sh",
    url: `http://127.0.0.1:${port}/health`,
    timeout: 180_000,
    reuseExistingServer: false,
    stdout: "pipe",
    stderr: "pipe",
  },
  projects: [
    { name: "auth-setup", testMatch: /auth\.setup\.ts/, use: { browserName: "chromium" } },
    {
      name: "chromium",
      testIgnore: /auth\.setup\.ts/,
      dependencies: ["auth-setup"],
      use: { browserName: "chromium", storageState: "test-results/auth/admin.json" },
    },
  ],
});
