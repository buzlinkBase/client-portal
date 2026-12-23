import { defineConfig } from "@playwright/test";

// Browser tests are named *.e2e.ts so that Vitest doesn't collect them.
export default defineConfig({
  testDir: "./e2e",
  testMatch: "**/*.e2e.ts",
  // The installed Google Chrome, so no browser download is needed.
  use: { baseURL: "http://localhost:3300", channel: "chrome", trace: "retain-on-failure" },
  projects: [
    { name: "desktop", use: { viewport: { width: 1440, height: 900 } } },
    { name: "phone", use: { viewport: { width: 390, height: 844 }, isMobile: true, hasTouch: true } },
  ],
  webServer: [
    {
      command: "pnpm dev",
      url: "http://localhost:3300",
      reuseExistingServer: true,
      timeout: 120_000,
    },
  ],
});
