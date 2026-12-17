import type { ReactNode } from "react";
import type { BrandingView } from "@/lib/types";
import { AgencyTheme } from "./agency-theme";
import { BrandMark } from "./brand-mark";

export function AuthCard({ title, subtitle, branding, children }: { title: string; subtitle?: string; branding?: BrandingView | null; children: ReactNode }) {
  return (
    <AgencyTheme color={branding?.primaryColor}>
      <main className="flex min-h-screen items-center justify-center bg-canvas px-4 py-6">
        <div className="cp-card w-full max-w-sm overflow-hidden">
          <div className="brand-chip flex items-center gap-3 px-8 py-5 text-white">
            {branding?.logoUrl ? <BrandMark branding={branding} className="size-11 shrink-0" /> : null}
            <div className="min-w-0">
              {branding ? <div className="truncate text-base font-semibold">{branding.name}</div> : null}
              <span className="text-xs font-semibold tracking-widest text-white/85 uppercase">Client Portal</span>
            </div>
          </div>
          <div className="p-8 pt-6">
          <h1 className="m-0 text-xl font-semibold text-gray-900">{title}</h1>
          {subtitle ? <p className="mt-1 mb-6 text-sm text-gray-500">{subtitle}</p> : <div className="mb-6" />}
          {children}
          </div>
        </div>
      </main>
    </AgencyTheme>
  );
}
