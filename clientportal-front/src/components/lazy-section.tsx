"use client";

import { Skeleton } from "antd";
import type { ReactNode } from "react";
import { useInView } from "@/lib/use-in-view";

/**
 * Holds a section's place with its title and a skeleton until it is scrolled near, then mounts it. Put the section's data hook inside the
 * children's component so nothing is fetched (or rendered) before then.
 */
export function LazySection({ title, children, tall }: { title: string; children: ReactNode; tall?: boolean }) {
  const { ref, seen } = useInView<HTMLElement>();
  if (seen) return <>{children}</>;
  return (
    <section ref={ref} aria-busy="true" className={`rounded-xl bg-white p-4 sm:p-6 ${tall ? "min-h-80" : "min-h-48"}`}>
      <h2 className="m-0 mb-3 text-base font-semibold">{title}</h2>
      <Skeleton active paragraph={{ rows: tall ? 6 : 3 }} title={false} />
    </section>
  );
}
