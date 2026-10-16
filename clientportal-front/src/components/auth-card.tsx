import type { ReactNode } from "react";
import type { BrandingView } from "@/lib/types";
import { BrandMark } from "./brand-mark";

export function AuthCard({ title, subtitle, branding, children }: { title: string; subtitle?: string; branding?: BrandingView | null; children: ReactNode }) {
  return (
    <main className="flex min-h-screen items-center justify-center bg-canvas px-4">
      <div className="w-full max-w-sm rounded-xl bg-white p-8 shadow-sm">
        <div className="mb-4 flex items-center gap-3">
          <BrandMark branding={branding} className="size-11 shrink-0" />
          <div className="min-w-0">
            {branding ? <div className="truncate text-base font-semibold text-primary">{branding.name}</div> : null}
            <span className="text-xs font-semibold tracking-widest text-gray-500 uppercase">Client Portal</span>
          </div>
        </div>
        <h1 className="m-0 text-xl font-semibold text-primary">{title}</h1>
        {subtitle ? <p className="mt-1 mb-6 text-sm text-gray-500">{subtitle}</p> : <div className="mb-6" />}
        {children}
      </div>
    </main>
  );
}
