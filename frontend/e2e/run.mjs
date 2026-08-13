import { createServer } from "node:net";
import { spawn } from "node:child_process";
import { randomBytes } from "node:crypto";

const server = createServer();
await new Promise((resolve, reject) => server.once("error", reject).listen(0, "127.0.0.1", resolve));
const { port } = server.address();
await new Promise((resolve) => server.close(resolve));
const child = spawn(process.platform === "win32" ? "npx.cmd" : "npx", ["playwright", "test", ...process.argv.slice(2)], {
  cwd: new URL("..", import.meta.url),
  stdio: "inherit",
  env: {
    ...process.env,
    E2E_PORT: String(port),
    E2E_BASE_URL: `http://127.0.0.1:${port}`,
    STABILITY_TEST_SECRET: randomBytes(32).toString("base64url"),
  },
});
child.on("exit", (code, signal) => process.exit(signal ? 1 : (code ?? 1)));
