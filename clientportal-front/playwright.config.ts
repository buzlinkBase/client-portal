import { defineConfig } from "@playwright/test";

const PORT = 3310;

// The portal against stand-in APIs, on ports of its own so a running dev set-up isn't touched. Run `pnpm build` first.
// Browser tests are named *.e2e.ts so that Vitest doesn't collect them.
export default defineConfig({
  testDir: "./e2e",
  testMatch: "**/*.e2e.ts",
  // The installed Google Chrome, so no browser download is needed.
  use: { baseURL: `http://localhost:${PORT}`, channel: "chrome", trace: "retain-on-failure" },
  projects: [
    { name: "desktop", use: { viewport: { width: 1440, height: 900 } } },
    { name: "phone", use: { viewport: { width: 390, height: 844 }, isMobile: true, hasTouch: true } },
  ],
  webServer: [
    { command: "node e2e/fake-apis.mjs", url: "http://localhost:3497/health" },
    {
      command: `pnpm exec next start --port ${PORT}`,
      url: `http://localhost:${PORT}/icon.svg`,
      timeout: 60_000,
      env: {
        SESSION_SECRET: Buffer.alloc(32, 1).toString("base64"),
        COOKIE_SECURE: "false",
        AUTH_API_URL: "http://localhost:3497",
        TENANT_API_URL: "http://localhost:3497",
        SHELL_SIGNING_KEY: "browser-tests-only",
        PORTAL_API_URL: "http://localhost:3497",
        PORTAL_HUB_URL: "",
        HRIS_APP_URL: "",
        CLIENT_ADMIN_URL: "http://localhost:3400",
        CLIENT_PORTAL_URL: `http://localhost:${PORT}`,
        ONE_PATROL_URL: "http://localhost:5176",
      },
    },
  ],
});
