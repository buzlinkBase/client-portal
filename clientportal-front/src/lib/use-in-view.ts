"use client";

import { useCallback, useState } from "react";

/**
 * True once the element has come within `margin` of the screen, and stays true: a section starts loading just before it is scrolled to
 * and keeps its data after. Browsers without IntersectionObserver load at once.
 */
export function useInView<T extends Element>(margin = "300px") {
  const [seen, setSeen] = useState(false);

  const ref = useCallback(
    (element: T | null) => {
      if (!element || seen) return;
      if (typeof IntersectionObserver === "undefined") {
        setSeen(true);
        return;
      }
      const observer = new IntersectionObserver(
        (entries) => {
          if (entries.some((e) => e.isIntersecting)) {
            setSeen(true);
            observer.disconnect();
          }
        },
        { rootMargin: margin },
      );
      observer.observe(element);
      // React 19 runs a callback ref's returned cleanup when the element goes away.
      return () => observer.disconnect();
    },
    [margin, seen],
  );

  return { ref, seen };
}
