/** The client portal's mark (the same drawing as the favicon, src/app/icon.svg). Size it with a Tailwind class, e.g. `className="size-10"`. */
export function Logo({ className = "size-10" }: { className?: string }) {
  return (
    <svg className={className} viewBox="0 0 64 64" fill="none" role="img" aria-label="Client Portal" xmlns="http://www.w3.org/2000/svg">
      <defs>
        <linearGradient id="cp-logo-bg" x1="6" y1="2" x2="58" y2="62" gradientUnits="userSpaceOnUse">
          <stop stopColor="#34D1AC" />
          <stop offset="1" stopColor="#128068" />
        </linearGradient>
      </defs>
      <rect width="64" height="64" rx="16" fill="url(#cp-logo-bg)" />
      <rect x="14" y="14" width="23" height="38" rx="3" fill="#fff" />
      <rect x="39" y="27" width="11" height="25" rx="3" fill="#fff" fillOpacity="0.85" />
      <g fill="#128068">
        <rect x="19" y="20" width="5" height="5" rx="1" />
        <rect x="27" y="20" width="5" height="5" rx="1" />
        <rect x="19" y="29" width="5" height="5" rx="1" />
        <rect x="27" y="29" width="5" height="5" rx="1" />
        <rect x="19" y="38" width="5" height="5" rx="1" />
        <rect x="27" y="38" width="5" height="5" rx="1" />
        <rect x="22" y="45" width="8" height="7" rx="1" />
        <rect x="42" y="32" width="5" height="5" rx="1" />
        <rect x="42" y="41" width="5" height="5" rx="1" />
      </g>
      <circle cx="49" cy="15" r="6" fill="#FFC53D" stroke="#fff" strokeWidth="2.5" />
    </svg>
  );
}
