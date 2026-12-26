"use client";

import { useRef, useState, type PointerEvent } from "react";
import { App, Button, Upload } from "antd";
import { ClearOutlined, UploadOutlined } from "@ant-design/icons";
import { inkBox, removePaper } from "@/lib/ink";

const WIDTH = 600;
const HEIGHT = 200;

/** The ink on the canvas as a trimmed PNG in base64, or null when it is empty. */
function read(canvas: HTMLCanvasElement): string | null {
  const box = inkBox(
    canvas.getContext("2d")!.getImageData(0, 0, WIDTH, HEIGHT).data,
    WIDTH,
    HEIGHT,
  );
  if (!box) return null;
  const trimmed = document.createElement("canvas");
  trimmed.width = box.width;
  trimmed.height = box.height;
  trimmed.getContext("2d")!.drawImage(canvas, -box.x, -box.y);
  return trimmed.toDataURL("image/png").split(",")[1] ?? null;
}

/** Draw a signature with a mouse, finger or pen, or upload a picture of one. */
export function SignaturePad({
  onChange,
}: {
  onChange: (image: string | null) => void;
}) {
  const { message } = App.useApp();
  const canvas = useRef<HTMLCanvasElement>(null);
  const drawing = useRef(false);
  const [empty, setEmpty] = useState(true);

  const changed = () => {
    const image = read(canvas.current!);
    setEmpty(!image);
    onChange(image);
  };

  const point = (e: PointerEvent<HTMLCanvasElement>) => {
    const box = e.currentTarget.getBoundingClientRect();
    return [
      ((e.clientX - box.left) * WIDTH) / box.width,
      ((e.clientY - box.top) * HEIGHT) / box.height,
    ] as const;
  };

  const start = (e: PointerEvent<HTMLCanvasElement>) => {
    if (e.button !== 0) return;
    e.currentTarget.setPointerCapture(e.pointerId);
    const context = e.currentTarget.getContext("2d")!;
    context.lineWidth = 3;
    context.lineCap = "round";
    context.lineJoin = "round";
    context.strokeStyle = "#111827";
    context.beginPath();
    context.moveTo(...point(e));
    // A tap leaves a dot.
    context.lineTo(...point(e));
    context.stroke();
    drawing.current = true;
    setEmpty(false);
  };

  const move = (e: PointerEvent<HTMLCanvasElement>) => {
    if (!drawing.current) return;
    const context = e.currentTarget.getContext("2d")!;
    context.lineTo(...point(e));
    context.stroke();
  };

  const stop = () => {
    if (!drawing.current) return;
    drawing.current = false;
    changed();
  };

  const clear = () => {
    canvas.current!.getContext("2d")!.clearRect(0, 0, WIDTH, HEIGHT);
    changed();
  };

  const upload = async (file: File) => {
    try {
      const picture = await createImageBitmap(file);
      const context = canvas.current!.getContext("2d")!;
      const scale = Math.min(WIDTH / picture.width, HEIGHT / picture.height);
      const [width, height] = [picture.width * scale, picture.height * scale];
      context.clearRect(0, 0, WIDTH, HEIGHT);
      context.drawImage(
        picture,
        (WIDTH - width) / 2,
        (HEIGHT - height) / 2,
        width,
        height,
      );
      picture.close();
      const pixels = context.getImageData(0, 0, WIDTH, HEIGHT);
      removePaper(pixels.data);
      context.putImageData(pixels, 0, 0);
      changed();
      if (!inkBox(pixels.data, WIDTH, HEIGHT))
        message.warning(
          "No signature was found in that picture. Use dark ink on white paper.",
        );
    } catch {
      message.error("That file could not be opened as a picture.");
    }
  };

  return (
    <div>
      <div className="relative">
        <canvas
          ref={canvas}
          width={WIDTH}
          height={HEIGHT}
          aria-label="Draw your signature here"
          className="block w-full cursor-crosshair touch-none rounded border border-solid border-[var(--ant-color-border)] bg-white"
          onPointerDown={start}
          onPointerMove={move}
          onPointerUp={stop}
          onPointerCancel={stop}
        />
        {empty && (
          <span className="pointer-events-none absolute inset-0 flex items-center justify-center text-gray-500">
            Sign here
          </span>
        )}
      </div>
      <div className="mt-2 flex flex-wrap gap-2">
        <Button icon={<ClearOutlined />} disabled={empty} onClick={clear}>
          Clear
        </Button>
        <Upload
          accept="image/png,image/jpeg,image/webp"
          showUploadList={false}
          beforeUpload={(file) => {
            void upload(file);
            return false;
          }}
        >
          <Button icon={<UploadOutlined />}>Upload a picture</Button>
        </Upload>
      </div>
    </div>
  );
}
