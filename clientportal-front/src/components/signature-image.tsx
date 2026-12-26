/** A signature on white, so dark ink can be read in dark mode too. */
export function SignatureImage({ image, name }: { image: string; name: string }) {
  return (
    <div className="flex h-20 items-center justify-center rounded border border-solid border-[var(--ant-color-border)] bg-white p-2">
      {/* eslint-disable-next-line @next/next/no-img-element -- the picture is inline data, so there is nothing for next/image to load */}
      <img className="max-h-full max-w-full object-contain" src={`data:image/png;base64,${image}`} alt={`Signature of ${name}`} />
    </div>
  );
}
