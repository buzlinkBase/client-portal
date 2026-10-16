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

/** How a theme looks to Ant Design: its light or dark algorithm, the brand color and the surfaces. */
function antdConfig(theme: PortalTheme): ThemeConfig {
  const dark = theme.mode === "dark";
  return {
    algorithm: dark ? antdTheme.darkAlgorithm : antdTheme.defaultAlgorithm,
    token: {
      colorPrimary: theme.primary,
      borderRadius: 8,
      colorBgLayout: theme.canvas,
      // The default light surface is already white; a dark theme names its own so cards, the header and menus agree with the page.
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
