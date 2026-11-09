"use client";

import { ConfigProvider, theme as antdTheme, type ThemeConfig } from "antd";
import { createContext, useCallback, useContext, useMemo, useState, type ReactNode } from "react";
import { THEME_COOKIE, themeOf, type PortalTheme, type ThemeId } from "@/lib/theme";

interface ThemeContextValue {
  theme: PortalTheme;
  setTheme: (id: ThemeId) => void;
}

const ThemeContext = createContext<ThemeContextValue | null>(null);

const ONE_YEAR_SECONDS = 60 * 60 * 24 * 365;

// The HRIS's neutrals, so the same Ant Design component looks the same in both apps. Light: every gray antd would paint is a faint teal
// tint (text, borders, fills, placeholders). Dark: the HRIS's neutral dark borders and text.
const LIGHT_NEUTRALS = {
  colorText: "#17352f",
  colorTextSecondary: "#2f6b5e",
  colorTextTertiary: "#3d7a6c",
  colorTextQuaternary: "#8cc7b8",
  colorTextDisabled: "#8cc7b8",
  colorTextPlaceholder: "#7fb5a8",
  colorBorder: "#c8eee3",
  colorBorderSecondary: "#dcf3ec",
  colorSplit: "rgba(34, 181, 147, 0.12)",
  colorFill: "rgba(34, 181, 147, 0.14)",
  colorFillSecondary: "rgba(34, 181, 147, 0.09)",
  colorFillTertiary: "rgba(34, 181, 147, 0.06)",
  colorFillQuaternary: "rgba(34, 181, 147, 0.03)",
  colorBgContainerDisabled: "#f3fbf8",
};

const DARK_NEUTRALS = {
  colorText: "#f2f2f4",
  colorTextSecondary: "#a1a1a6",
  colorTextTertiary: "#8e8e93",
  colorBorder: "#3a3a3e",
  colorBorderSecondary: "#2e2e32",
};

/** How a theme looks to Ant Design: its light or dark algorithm, the brand color, the surfaces and the HRIS's neutrals. */
function antdConfig(theme: PortalTheme): ThemeConfig {
  const dark = theme.mode === "dark";
  return {
    algorithm: dark ? antdTheme.darkAlgorithm : antdTheme.defaultAlgorithm,
    token: {
      colorPrimary: theme.primary,
      borderRadius: 8,
      colorBgLayout: theme.canvas,
      ...(dark ? DARK_NEUTRALS : LIGHT_NEUTRALS),
      // The default light surface is already white; the dark theme names its own so cards, the header and menus agree with the page.
      ...(dark ? { colorBgContainer: theme.surface, colorBgElevated: theme.surface } : {}),
    },
    components: {
      Layout: { bodyBg: theme.canvas, headerBg: theme.surface, siderBg: theme.surface },
      Menu: { itemBg: theme.surface },
    },
  };
}

/** Holds the chosen theme, writes it to the cookie and the page when it changes, and gives Ant Design its look. */
export function ThemeProvider({ initial, children }: { initial: ThemeId; children: ReactNode }) {
  const [id, setId] = useState<ThemeId>(initial);
  const theme = themeOf(id);

  const setTheme = useCallback((next: ThemeId) => {
    const chosen = themeOf(next);
    setId(chosen.id);
    // The page's own variables (the Tailwind classes) follow at once; the cookie makes the next page load start in it.
    document.documentElement.dataset.theme = chosen.id;
    document.documentElement.dataset.mode = chosen.mode;
    document.cookie = `${THEME_COOKIE}=${chosen.id}; path=/; max-age=${ONE_YEAR_SECONDS}; samesite=lax`;
  }, []);

  const value = useMemo(() => ({ theme, setTheme }), [theme, setTheme]);
  const config = useMemo(() => antdConfig(theme), [theme]);

  return (
    <ThemeContext.Provider value={value}>
      <ConfigProvider theme={config}>{children}</ConfigProvider>
    </ThemeContext.Provider>
  );
}

export function useTheme(): ThemeContextValue {
  const value = useContext(ThemeContext);
  if (!value) throw new Error("useTheme must be used inside ThemeProvider.");
  return value;
}
