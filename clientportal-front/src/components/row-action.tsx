import { Button, Tooltip, type ButtonProps } from "antd";

/** An icon button in a table's Actions column; its name shows on hover. */
export function RowAction({ title, ...button }: Omit<ButtonProps, "title" | "children"> & { title: string }) {
  return (
    <Tooltip title={title}>
      <Button type="text" size="small" aria-label={title} {...button} />
    </Tooltip>
  );
}
