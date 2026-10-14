import type { ReactNode } from "react";

export function AuthCard({ title, subtitle, children }: { title: string; subtitle?: string; children: ReactNode }) {
  return (
    <main className="flex min-h-screen items-center justify-center bg-[#f4f7f6] px-4">
      <div className="w-full max-w-sm rounded-xl bg-white p-8 shadow-sm">
        <h1 className="m-0 text-xl font-semibold text-[#1DA081]">{title}</h1>
        {subtitle ? <p className="mt-1 mb-6 text-sm text-gray-500">{subtitle}</p> : <div className="mb-6" />}
        {children}
      </div>
    </main>
  );
}
