/**
 * The portal's themes: the same two the HRIS has, a light one (brand teal on white, every neutral a faint teal tint) and a dark one (the
 * HRIS's near-black surfaces with its deeper teal). A person picks one in the top bar; the choice is kept in a cookie so the server can render
 * the page in it from the first byte (no flash of the default colors). Everything here is data: how a theme looks in Ant Design lives in
 * components/theme-provider.tsx, and how it looks for plain Tailwind classes lives in app/globals.css (keep the two in step with this list: the
 * `primary` and `canvas` values below are repeated there).
 */
export type ThemeId = "teal" | "dark";

export interface PortalTheme {
  id: ThemeId;
  label: string;
  mode: "light" | "dark";
  /** Buttons, links, the selected menu item. */
  primary: string;
  /** The page behind the cards. */
  canvas: string;
  /** Cards, the header and the sidebar. White on the light theme. */
  surface: string;
}

export const THEMES: readonly PortalTheme[] = [
  { id: "teal", label: "Light", mode: "light", primary: "#22B593", canvas: "#f3fbf8", surface: "#ffffff" },
  { id: "dark", label: "Dark", mode: "dark", primary: "#1DA081", canvas: "#111113", surface: "#1c1c1e" },
];

export const DEFAULT_THEME: ThemeId = "teal";

/** The cookie that remembers the choice (readable by the page so a change can be written without a request). */
export const THEME_COOKIE = "cp_theme";

/** Themes that used to exist: a cookie still holding one of them opens the closest of the two that remain. */
const RETIRED: Record<string, ThemeId> = { ocean: "teal", violet: "teal", sunset: "teal", midnight: "dark" };

export function isThemeId(value: string | undefined): value is ThemeId {
  return THEMES.some((t) => t.id === value);
}

/** The theme for a stored id; a retired one maps to its closest, anything else unknown (a tampered cookie) is the default. */
export function themeOf(id: string | undefined): PortalTheme {
  const wanted = id !== undefined && id in RETIRED ? RETIRED[id] : id;
  return THEMES.find((t) => t.id === wanted) ?? THEMES[0];
}
