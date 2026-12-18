/**
 * Builds a whole brand palette from the agency's one colour, so the portal looks as the HRIS does for that company. A copy of the HRIS's
 * core/theme/brand-palette.ts: keep the two in step. The portal takes its own CSS variables from it (components/agency-theme.tsx).
 */

export type BrandMode = "light" | "dark";

export const DEFAULT_PRIMARY_LIGHT = "#22B593";
export const DEFAULT_PRIMARY_DARK = "#1DA081";
const DARK_SURFACE = "#1c1c1e";

export interface BrandPalette {
  primary: string;
  /** "r, g, b" of the primary, for rgba() shadows and focus rings. */
  rgb: string;
  /** Solid fills in dark mode (checkbox, switch, radio, primary button). */
  accentFill: string;
  accentFillHover: string;
  gradientEnd: string;
  bgSelected: string;
  bgHover: string;
  borderSubtle: string;
  borderChip: string;
  borderHover: string;
  borderCardHead: string;
  textBase: string;
  textSecondary: string;
  textMuted: string;
  textHeading: string;
  textChip: string;
  textContext: string;
  textQuaternary: string;
  textPlaceholder: string;
  bgDisabled: string;
  tableHeaderColor: string;
  rowHover: string;
  tooltipBg: string;
  tooltipText: string;
  fieldActive: string;
  /** CSS variables to set on <html>; empty for the default palette (index.css supplies them). */
  cssVars: Record<string, string>;
}

const HEX_RE = /^#[0-9a-fA-F]{6}$/;

export const isValidHexColor = (value: unknown): value is string =>
  typeof value === "string" && HEX_RE.test(value);

type Rgb = [number, number, number];

const parseHex = (hex: string): Rgb => [
  parseInt(hex.slice(1, 3), 16),
  parseInt(hex.slice(3, 5), 16),
  parseInt(hex.slice(5, 7), 16),
];

const toHex = ([r, g, b]: Rgb): string =>
  `#${[r, g, b]
    .map((v) =>
      Math.round(Math.min(255, Math.max(0, v)))
        .toString(16)
        .padStart(2, "0"),
    )
    .join("")}`;

const clamp = (v: number, min: number, max: number) =>
  Math.min(max, Math.max(min, v));

const rgbToHsl = ([r, g, b]: Rgb): [number, number, number] => {
  const rn = r / 255;
  const gn = g / 255;
  const bn = b / 255;
  const max = Math.max(rn, gn, bn);
  const min = Math.min(rn, gn, bn);
  const l = (max + min) / 2;
  if (max === min) return [0, 0, l];
  const d = max - min;
  const s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
  let h: number;
  if (max === rn) h = (gn - bn) / d + (gn < bn ? 6 : 0);
  else if (max === gn) h = (bn - rn) / d + 2;
  else h = (rn - gn) / d + 4;
  return [h * 60, s, l];
};

const hslToRgb = (h: number, s: number, l: number): Rgb => {
  const c = (1 - Math.abs(2 * l - 1)) * s;
  const hp = (((h % 360) + 360) % 360) / 60;
  const x = c * (1 - Math.abs((hp % 2) - 1));
  let rgb: Rgb;
  if (hp < 1) rgb = [c, x, 0];
  else if (hp < 2) rgb = [x, c, 0];
  else if (hp < 3) rgb = [0, c, x];
  else if (hp < 4) rgb = [0, x, c];
  else if (hp < 5) rgb = [x, 0, c];
  else rgb = [c, 0, x];
  const m = l - c / 2;
  return [(rgb[0] + m) * 255, (rgb[1] + m) * 255, (rgb[2] + m) * 255];
};

const hsl = (h: number, s: number, l: number): string =>
  toHex(hslToRgb(h, clamp(s, 0, 1), clamp(l, 0, 1)));

const luminance = ([r, g, b]: Rgb): number => {
  const lin = (v: number) => {
    const c = v / 255;
    return c <= 0.03928 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4;
  };
  return 0.2126 * lin(r) + 0.7152 * lin(g) + 0.0722 * lin(b);
};

/** WCAG contrast ratio between two hex colors. */
export const contrastRatio = (a: string, b: string): number => {
  const la = luminance(parseHex(a));
  const lb = luminance(parseHex(b));
  return (Math.max(la, lb) + 0.05) / (Math.min(la, lb) + 0.05);
};

/** White or near-black, whichever reads better on the given background. */
export const getReadableOnColor = (bg: string): string =>
  contrastRatio(bg, "#ffffff") >= contrastRatio(bg, "#111113")
    ? "#ffffff"
    : "#111113";

/** Shifts a color's lightness by `step` until it reaches 3:1 against the surface. */
const ensureContrast = (hex: string, surface: string, step: number): string => {
  const [h, s, l0] = rgbToHsl(parseHex(hex));
  let l = l0;
  let out = hex;
  while (contrastRatio(out, surface) < 3 && l > 0.05 && l < 0.95) {
    l += step;
    out = hsl(h, s, l);
  }
  return out;
};

const DEFAULT_LIGHT: BrandPalette = {
  primary: DEFAULT_PRIMARY_LIGHT,
  rgb: "34, 181, 147",
  accentFill: DEFAULT_PRIMARY_LIGHT,
  accentFillHover: "#2ac7a2",
  gradientEnd: "#2ac7a2",
  bgSelected: "#e6f8f2",
  bgHover: "#edfaf6",
  borderSubtle: "#dcf3ec",
  borderChip: "#c8eee3",
  borderHover: "#a8e6d5",
  borderCardHead: "#e6f7f1",
  textBase: "#17352f",
  textSecondary: "#2f6b5e",
  textMuted: "#3d7a6c",
  textHeading: "#12443a",
  textChip: "#1d6b59",
  textContext: "#224d44",
  textQuaternary: "#8cc7b8",
  textPlaceholder: "#7fb5a8",
  bgDisabled: "#f3fbf8",
  tableHeaderColor: "#1d6b59",
  rowHover: "#f3fcf9",
  tooltipBg: "#16302a",
  tooltipText: "#c8e6df",
  fieldActive: DEFAULT_PRIMARY_LIGHT,
  cssVars: {},
};

const DEFAULT_DARK: BrandPalette = {
  ...DEFAULT_LIGHT,
  primary: DEFAULT_PRIMARY_DARK,
  rgb: "29, 160, 129",
  accentFill: "#115e4e",
  accentFillHover: "#17735f",
  gradientEnd: "#17735f",
  bgSelected: "#16352e",
  fieldActive: "#17876d",
  cssVars: {},
};

export function buildBrandPalette(
  color: string | null | undefined,
  mode: BrandMode,
): BrandPalette {
  if (!isValidHexColor(color)) {
    return mode === "dark" ? DEFAULT_DARK : DEFAULT_LIGHT;
  }
  return mode === "dark" ? buildDark(color) : buildLight(color);
}

function buildLight(color: string): BrandPalette {
  // Darkened until white button text stays legible.
  const primary = ensureContrast(color.toLowerCase(), "#ffffff", -0.02);
  const [h, s0, l0] = rgbToHsl(parseHex(primary));
  const s = clamp(s0, 0.35, 0.9);
  const rgb = parseHex(primary).join(", ");
  const strong = hsl(h, s0, l0 + 0.06);
  const palette: BrandPalette = {
    primary,
    rgb,
    accentFill: primary,
    accentFillHover: strong,
    gradientEnd: strong,
    bgSelected: hsl(h, s, 0.94),
    bgHover: hsl(h, s, 0.96),
    borderSubtle: hsl(h, s, 0.92),
    borderChip: hsl(h, s, 0.87),
    borderHover: hsl(h, s, 0.78),
    borderCardHead: hsl(h, s, 0.94),
    textBase: hsl(h, 0.38, 0.15),
    textSecondary: hsl(h, 0.38, 0.31),
    textMuted: hsl(h, 0.36, 0.36),
    textHeading: hsl(h, 0.55, 0.17),
    textChip: hsl(h, 0.55, 0.26),
    textContext: hsl(h, 0.38, 0.22),
    textQuaternary: hsl(h, 0.34, 0.65),
    textPlaceholder: hsl(h, 0.3, 0.6),
    bgDisabled: hsl(h, s, 0.975),
    tableHeaderColor: hsl(h, 0.55, 0.26),
    rowHover: hsl(h, s, 0.975),
    tooltipBg: hsl(h, 0.4, 0.14),
    tooltipText: hsl(h, 0.3, 0.84),
    fieldActive: primary,
    cssVars: {},
  };
  palette.cssVars = {
    "--primary": primary,
    "--primary-strong": strong,
    "--primary-rgb": rgb,
    "--primary-soft": `rgba(${rgb}, 0.1)`,
    "--brand-gradient-end": strong,
    "--bg-hover": palette.bgHover,
    "--bg-selected": palette.bgSelected,
    "--border-subtle": palette.borderSubtle,
    "--border-chip": palette.borderChip,
    "--border-hover": palette.borderHover,
    "--border-card": palette.borderSubtle,
    "--border-card-head": palette.borderCardHead,
    "--text-base": palette.textBase,
    "--text-secondary": palette.textSecondary,
    "--text-muted": palette.textMuted,
    "--text-heading": palette.textHeading,
    "--text-chip": palette.textChip,
    "--text-context": palette.textContext,
    "--shadow-card": `0 12px 22px rgba(${rgb}, 0.06)`,
    "--shadow-menu-icon": `0 8px 16px rgba(${rgb}, 0.24)`,
    "--scrollbar-thumb": `rgba(${rgb}, 0.3)`,
  };
  return palette;
}

function buildDark(color: string): BrandPalette {
  const [h, s0, l0] = rgbToHsl(parseHex(color));
  const s = clamp(s0, 0.35, 0.9);
  // Keep the accent readable on near-black surfaces.
  const primary = ensureContrast(
    hsl(h, s0, clamp(l0, 0.4, 0.62)),
    DARK_SURFACE,
    0.02,
  );
  const rgb = parseHex(primary).join(", ");
  const accentFill = hsl(h, s * 0.8, 0.26);
  const accentFillHover = hsl(h, s * 0.8, 0.31);
  const gradientEnd = accentFillHover;
  const bgSelected = hsl(h, s * 0.5, 0.15);
  const strong = hsl(h, s0, rgbToHsl(parseHex(primary))[2] + 0.06);
  const palette: BrandPalette = {
    ...DEFAULT_DARK,
    primary,
    rgb,
    accentFill,
    accentFillHover,
    gradientEnd,
    bgSelected,
    fieldActive: hsl(h, s * 0.7, 0.4),
    cssVars: {},
  };
  palette.cssVars = {
    "--primary": primary,
    "--primary-strong": strong,
    "--primary-rgb": rgb,
    "--primary-soft": `rgba(${rgb}, 0.1)`,
    "--bg-selected": bgSelected,
    "--accent-fill": accentFill,
    "--brand-gradient-end": gradientEnd,
    "--glow-strong": `rgba(${rgb}, 0.05)`,
    "--glow-soft": `rgba(${rgb}, 0.03)`,
  };
  return palette;
}
