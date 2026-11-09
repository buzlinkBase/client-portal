"use client";

import { MoonOutlined, SunOutlined } from "@ant-design/icons";
import { Button, Tooltip } from "antd";
import { useTheme } from "@/components/theme-provider";

/** The top-bar control for the portal's colors: one click flips light and dark, with the same sun and moon the HRIS shows. */
export function ThemePicker() {
  const { theme, setTheme } = useTheme();
  const dark = theme.mode === "dark";

  return (
    <Tooltip title={dark ? "Switch to light mode" : "Switch to dark mode"}>
      <Button aria-label="Toggle theme" icon={dark ? <SunOutlined /> : <MoonOutlined />} onClick={() => setTheme(dark ? "teal" : "dark")} />
    </Tooltip>
  );
}
