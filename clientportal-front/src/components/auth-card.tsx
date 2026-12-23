import { ConfigProvider } from "antd";
import type { ReactNode } from "react";
import type { BrandingView } from "@/lib/types";
import { AgencyTheme } from "./agency-theme";
import { BrandMark } from "./brand-mark";

// The same field and button sizes as the sign-in card of the other One Punch apps.
const FIELD = { borderRadiusLG: 12, controlHeightLG: 40 };
const AUTH_THEME = { components: { Input: FIELD, Button: FIELD } };

export function AuthCard({ title, subtitle, branding, children }: { title: string; subtitle?: string; branding?: BrandingView | null; children: ReactNode }) {
  return (
    <AgencyTheme color={branding?.primaryColor}>
      <ConfigProvider theme={AUTH_THEME}>
        <main className="flex min-h-screen items-center justify-center bg-canvas p-4">
          <div className="w-full max-w-md rounded-xl border border-gray-100 bg-white p-6 sm:p-8 [&_.ant-form-item-label>label]:font-medium">
            <div className="mb-6 flex flex-col items-center gap-1 text-center">
              <BrandMark branding={branding} className="mb-2 size-10" />
              <span className="text-xs font-semibold tracking-widest text-gray-500 uppercase">{branding ? `${branding.name} · Client Portal` : "Client Portal"}</span>
              <h1 className="m-0 text-xl font-semibold text-gray-900">{title}</h1>
              {subtitle ? <p className="m-0 max-w-[300px] text-[13px] leading-[1.45] text-gray-500">{subtitle}</p> : null}
            </div>
            {children}
          </div>
        </main>
      </ConfigProvider>
    </AgencyTheme>
  );
}
