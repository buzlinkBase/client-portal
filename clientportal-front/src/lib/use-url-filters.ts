"use client";

import { usePathname, useRouter, useSearchParams } from "next/navigation";
import { useCallback, useMemo } from "react";

type Defaults = Record<string, string>;

/**
 * Filters kept in the page address so a filtered view can be shared or reloaded.
 * A value equal to its default is left out of the address to keep links short.
 */
export function useUrlFilters<T extends Defaults>(defaults: T) {
  const router = useRouter();
  const pathname = usePathname();
  const params = useSearchParams();

  const values = useMemo(() => {
    const result = { ...defaults } as Defaults;
    for (const key of Object.keys(defaults)) result[key] = params.get(key) ?? defaults[key];
    return result as T;
    // `defaults` is a stable literal at each call site.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [params]);

  const set = useCallback(
    (patch: Partial<T>) => {
      const next = new URLSearchParams(params.toString());
      for (const [key, value] of Object.entries(patch)) {
        if (value === undefined || value === defaults[key]) next.delete(key);
        else next.set(key, String(value));
      }
      const query = next.toString();
      // Asking for the address the page is already on would re-render it on the server for nothing (and, called from a render or an
      // effect, over and over).
      if (query === params.toString()) return;
      router.replace(query ? `${pathname}?${query}` : pathname, { scroll: false });
    },
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [params, pathname, router],
  );

  const clear = useCallback(() => {
    if (params.toString() === "") return;
    router.replace(pathname, { scroll: false });
  }, [params, pathname, router]);
  const active = Object.keys(defaults).some((key) => values[key] !== defaults[key]);

  return { values, set, clear, active };
}
