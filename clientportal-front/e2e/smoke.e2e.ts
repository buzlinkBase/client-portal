import { expect, test } from "@playwright/test";

test("first screen renders and fits the window", async ({ page }, testInfo) => {
  const errors: string[] = [];
  page.on("pageerror", (error) => errors.push(error.message));

  await page.goto("/");
  await page.waitForLoadState("networkidle");
  await expect(page.locator("body")).toContainText(/\S/);
  await page.screenshot({ path: testInfo.outputPath("screen.png"), fullPage: true });

  const width = await page.evaluate(() => document.documentElement.scrollWidth);
  expect.soft(width, "page scrolls sideways").toBeLessThanOrEqual(page.viewportSize()!.width);
  expect(errors, "uncaught errors").toEqual([]);
});
