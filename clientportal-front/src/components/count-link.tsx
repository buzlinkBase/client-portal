"use client";

/** A count that opens the people behind it; zero is just a number. */
export function CountLink({ value, label, className = "", onClick }: { value: number; label: string; className?: string; onClick: () => void }) {
  if (!value) return <span>0</span>;
  return (
    <button
      type="button"
      aria-label={`${value} ${label}: show who`}
      className={`cursor-pointer border-0 bg-transparent p-0 font-[inherit] tabular-nums underline underline-offset-4 ${className || "text-[inherit]"}`}
      onClick={onClick}
    >
      {value}
    </button>
  );
}
