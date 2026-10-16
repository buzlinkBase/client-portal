"use client";

import { BgColorsOutlined, CheckOutlined } from "@ant-design/icons";
import { Button, Dropdown } from "antd";
import { useTheme } from "@/components/theme-provider";
import { THEMES, type ThemeId } from "@/lib/theme";

/** The top-bar control for choosing the portal's colors. */
export function ThemePicker() {
  const { theme, setTheme } = useTheme();

  const items = THEMES.map((t) => ({
    key: t.id,
    label: (
      <span className="flex items-center gap-2">
        <svg className="size-3.5 shrink-0" viewBox="0 0 10 10" aria-hidden="true">
          <circle cx="5" cy="5" r="5" fill={t.primary} />
        </svg>
        <span className="flex-1">{t.label}</span>
        {t.mode === "dark" ? <span className="text-xs text-gray-500">Dark</span> : null}
        {t.id === theme.id ? <CheckOutlined className="text-primary" /> : null}
      </span>
    ),
  }));

  return (
    <Dropdown menu={{ items, selectedKeys: [theme.id], onClick: ({ key }) => setTheme(key as ThemeId) }} trigger={["click"]} placement="bottomRight">
      <Button aria-label="Choose a theme" icon={<BgColorsOutlined />} />
    </Dropdown>
  );
}
