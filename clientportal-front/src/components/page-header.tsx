import type { ReactNode } from "react";

/** A page's title, one line on what it shows, and its actions on the right. */
export function PageHeader({ title, description, actions }: { title: ReactNode; description?: ReactNode; actions?: ReactNode }) {
  return (
    <header className="mb-4 flex flex-wrap items-start gap-3 border-b border-gray-100 pb-4">
      <div className="mr-auto min-w-0">
        <h1 className="m-0 text-[22px] leading-tight font-semibold text-gray-900">{title}</h1>
        {description ? <div className="mt-1 text-sm text-gray-500">{description}</div> : null}
      </div>
      {actions ? <div className="flex flex-wrap gap-2">{actions}</div> : null}
    </header>
  );
}
