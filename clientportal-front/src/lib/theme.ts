/**
 * The portal's themes. A person picks one in the top bar; the choice is kept in a cookie so the server can render the page in it from the
 * first byte (no flash of the default colors). Everything here is data: how a theme looks in Ant Design lives in
 * components/theme-provider.tsx, and how it looks for plain Tailwind classes lives in app/globals.css (keep the two in step with this list:
 * the `primary` and `canvas` values below are repeated there as `html[data-theme="..."]` rules).
 */
export type ThemeId = "teal" | "ocean" | "violet" | "sunset" | "midnight";

export interface PortalTheme {
  id: ThemeId;
  label: string;
  mode: "light" | "dark";
  /** Buttons, links, the selected menu item. */
  primary: string;
  /** The page behind the cards. */
  canvas: string;
  /** Cards, the header and the sidebar. White on the light themes. */
  surface: string;
}

export const THEMES: readonly PortalTheme[] = [
  { id: "teal", label: "Teal", mode: "light", primary: "#1DA081", canvas: "#f4f7f6", surface: "#ffffff" },
  { id: "ocean", label: "Ocean", mode: "light", primary: "#2563eb", canvas: "#f2f5fb", surface: "#ffffff" },
  { id: "violet", label: "Violet", mode: "light", primary: "#7c3aed", canvas: "#f6f4fb", surface: "#ffffff" },
  { id: "sunset", label: "Sunset", mode: "light", primary: "#ea580c", canvas: "#fbf6f2", surface: "#ffffff" },
  { id: "midnight", label: "Midnight", mode: "dark", primary: "#34d1ac", canvas: "#0f1722", surface: "#172230" },
];

export const DEFAULT_THEME: ThemeId = "teal";

/** The cookie that remembers the choice (readable by the page so a change can be written without a request). */
export const THEME_COOKIE = "cp_theme";

export function isThemeId(value: string | undefined): value is ThemeId {
  return THEMES.some((t) => t.id === value);
}

/** The theme for a stored id; anything unknown (an old value, a tampered cookie) is the default. */
export function themeOf(id: string | undefined): PortalTheme {
  return THEMES.find((t) => t.id === id) ?? THEMES[0];
}
