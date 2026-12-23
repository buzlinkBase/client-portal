"use client";

import { useLayoutEffect, useRef, useState, type ReactNode } from "react";
import { Table, type TableProps } from "antd";

/** Fewer rows than this are not worth scrolling in, so the grid takes a full window instead. */
const MIN_TABLE_BODY_HEIGHT = 240;
// App header (64px) plus the column headings, both above the rows once scrolled to.
const HEADINGS_HEIGHT = 104;

interface FitTableMeasure {
  viewportHeight: number;
  /** Top of the rows, measured from the top of the document. */
  bodyTop: number;
  /** Room needed under the rows: summary, pagination and page padding. */
  below: number;
}

/** Height of the rows that keeps the sideways scrollbar and pagination in the window. */
function fitTableHeight({
  viewportHeight,
  bodyTop,
  below,
}: FitTableMeasure): number {
  const left = Math.floor(viewportHeight - bodyTop - below);
  if (left >= MIN_TABLE_BODY_HEIGHT) return left;
  return Math.max(
    MIN_TABLE_BODY_HEIGHT,
    Math.floor(viewportHeight - HEADINGS_HEIGHT - below),
  );
}

const PAGE_BOTTOM_PADDING = 24;
// Until measured. A constant, so server and browser render the same markup.
const INITIAL_HEIGHT = 480;

type FitTableProps<T extends object> = TableProps<T> & {
  /** The table to render, e.g. ResponsiveTable. Defaults to antd's Table. */
  component?: (props: TableProps<T>) => ReactNode;
};

/**
 * A list table sized to the window: the rows scroll inside it, so the column headings, the
 * sideways scrollbar and the pagination stay on screen.
 */
export function FitTable<T extends object>({
  component,
  scroll,
  ...props
}: FitTableProps<T>) {
  const ref = useRef<HTMLDivElement>(null);
  const [height, setHeight] = useState(INITIAL_HEIGHT);

  useLayoutEffect(() => {
    const wrapper = ref.current;
    if (!wrapper) return;

    const measure = () => {
      const body = wrapper.querySelector(".ant-table-body");
      // No body on a phone's card list; no size while its tab is hidden.
      if (!body || wrapper.offsetParent === null) return;
      const rows = body.getBoundingClientRect();
      setHeight(
        fitTableHeight({
          viewportHeight: window.innerHeight,
          bodyTop: rows.top + window.scrollY,
          below:
            wrapper.getBoundingClientRect().bottom -
            rows.bottom +
            PAGE_BOTTOM_PADDING,
        }),
      );
    };

    measure();
    // The body catches filters or banners above the table pushing it down.
    const observer = new ResizeObserver(measure);
    observer.observe(document.body);
    observer.observe(wrapper);
    window.addEventListener("resize", measure);
    return () => {
      observer.disconnect();
      window.removeEventListener("resize", measure);
    };
  }, []);

  const Component: (props: TableProps<T>) => ReactNode = component ?? Table;

  return (
    <div ref={ref} className="min-w-0">
      <Component
        {...props}
        scroll={{ x: "max-content", ...scroll, y: height }}
      />
    </div>
  );
}
