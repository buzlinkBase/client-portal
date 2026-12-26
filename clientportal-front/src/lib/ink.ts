export interface Box {
  x: number;
  y: number;
  width: number;
  height: number;
}

/** From this brightness up, a pixel of an uploaded picture is paper, not ink. */
const PAPER = 190;

/** Clears the paper of a photographed or scanned signature, in place, so only the ink is left. */
export function removePaper(pixels: Uint8ClampedArray): void {
  for (let i = 0; i < pixels.length; i += 4) {
    const brightness =
      pixels[i]! * 0.299 + pixels[i + 1]! * 0.587 + pixels[i + 2]! * 0.114;
    if (brightness >= PAPER) pixels[i + 3] = 0;
  }
}

/** The smallest box around the ink with a small margin, or null when nothing is drawn. */
export function inkBox(
  pixels: Uint8ClampedArray,
  width: number,
  height: number,
  margin = 6,
): Box | null {
  let [left, top, right, bottom] = [width, height, -1, -1];
  for (let y = 0; y < height; y++) {
    for (let x = 0; x < width; x++) {
      if (pixels[(y * width + x) * 4 + 3] === 0) continue;
      left = Math.min(left, x);
      right = Math.max(right, x);
      top = Math.min(top, y);
      bottom = Math.max(bottom, y);
    }
  }
  if (right < 0) return null;
  left = Math.max(0, left - margin);
  top = Math.max(0, top - margin);
  return {
    x: left,
    y: top,
    width: Math.min(width, right + margin + 1) - left,
    height: Math.min(height, bottom + margin + 1) - top,
  };
}
