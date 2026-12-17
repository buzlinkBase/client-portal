"use client";

import { App as AntApp, ConfigProvider } from "antd";
import { useMemo, type ReactNode } from "react";
import { antdConfig, useTheme } from "@/components/theme-provider";
import { buildBrandPalette, type BrandPalette } from "@/lib/brand-palette";

/** The portal's CSS variables (app/globals.css) in the agency's colour, for both modes, so switching light and dark needs nothing more. */
function brandCss(color: string): string {
  const light = buildBrandPalette(color, "light");
  const dark = buildBrandPalette(color, "dark");
  const shared = (p: BrandPalette) => ({
    "--cp-primary": p.primary,
    "--accent-fill": p.accentFill,
    "--brand-gradient-end": p.gradientEnd,
    "--scrollbar-thumb": `rgba(${p.rgb}, 0.3)`,
  });
  const rule = (mode: string, vars: Record<string, string>) =>
    `html[data-mode="${mode}"]{${Object.entries(vars).map(([name, value]) => `${name}:${value}`).join(";")}}`;

  return (
    rule("light", {
      ...shared(light),
      "--cp-text": light.textBase,
      "--btn-primary-bg": `linear-gradient(135deg, ${light.primary}, ${light.gradientEnd})`,
      "--bg-hover": light.bgHover,
      "--border-chip": light.borderChip,
      "--border-hover": light.borderHover,
      "--text-muted": light.textMuted,
      "--shadow-card": `0 12px 22px rgba(${light.rgb}, 0.06)`,
      "--color-gray-50": light.bgDisabled,
      "--color-gray-100": light.borderSubtle,
      "--color-gray-200": light.borderChip,
      "--color-gray-300": light.borderHover,
      "--color-gray-400": light.textPlaceholder,
      "--color-gray-500": light.textMuted,
      "--color-gray-600": light.textSecondary,
      "--color-gray-700": light.textContext,
      "--color-gray-800": light.textBase,
      "--color-gray-900": light.textHeading,
    }) + rule("dark", { ...shared(dark), "--btn-primary-bg": dark.accentFill })
  );
}

function Branded({ color, children }: { color: string; children: ReactNode }) {
  const { theme } = useTheme();
  const config = useMemo(() => antdConfig(theme, buildBrandPalette(color, theme.mode)), [theme, color]);

  return (
    <ConfigProvider theme={config}>
      {/* Rendered with the page, so the first paint is already in the agency's colour. */}
      <style>{brandCss(color)}</style>
      {/* Its own App, so messages and confirmations take the agency's colour too. */}
      <AntApp component={false}>{children}</AntApp>
    </ConfigProvider>
  );
}

/** Dresses what is inside in the agency's colour; with none set, the portal's teal stays. */
export function AgencyTheme({ color, children }: { color?: string | null; children: ReactNode }) {
  return color ? <Branded color={color}>{children}</Branded> : <>{children}</>;
}
