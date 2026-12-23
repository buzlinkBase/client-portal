"use client";

import { DeleteOutlined, EditOutlined, PlusOutlined } from "@ant-design/icons";
import { App, Button, Checkbox, Form, Input, Modal, Tag } from "antd";
import { useMemo, useState } from "react";
import { PageHeader } from "@/components/page-header";
import { RowAction } from "@/components/row-action";
import { useCreateRole, useDeleteRole, usePermissionCatalog, useRoles, useUpdateRole } from "@/lib/queries";
import type { PermissionInfo, PortalRole } from "@/lib/types";
import { FitTable } from "@/components/fit-table";

interface RoleForm {
  name: string;
  description: string;
  permissions: string[];
}

export function RolesView({ canEdit }: { canEdit: boolean }) {
  const { message, modal } = App.useApp();
  const roles = useRoles();
  const catalog = usePermissionCatalog();
  const create = useCreateRole();
  const update = useUpdateRole();
  const remove = useDeleteRole();

  const [editing, setEditing] = useState<PortalRole | "new" | null>(null);
  const [form] = Form.useForm<RoleForm>();

  // Group the permissions by portal section; only ones the caller may hand out are selectable.
  const groups = useMemo(() => {
    const byModule = new Map<string, PermissionInfo[]>();
    for (const p of catalog.data ?? []) byModule.set(p.module, [...(byModule.get(p.module) ?? []), p]);
    return [...byModule.entries()];
  }, [catalog.data]);

  const describe = (key: string) => catalog.data?.find((p) => p.key === key)?.description ?? key;

  function open(role: PortalRole | "new") {
    setEditing(role);
    form.setFieldsValue(role === "new" ? { name: "", description: "", permissions: [] } : { name: role.name, description: role.description ?? "", permissions: role.permissions });
  }

  async function submit(values: RoleForm) {
    try {
      const input = { name: values.name, description: values.description ?? "", permissions: values.permissions ?? [] };
      if (editing === "new") await create.mutateAsync(input);
      else if (editing) await update.mutateAsync({ id: editing.id, input });
      message.success("Role saved.");
      setEditing(null);
    } catch (e) {
      message.error(e instanceof Error ? e.message : "The request failed.");
    }
  }

  function confirmDelete(role: PortalRole) {
    modal.confirm({
      title: `Delete "${role.name}"?`,
      content: "Roles still assigned to users cannot be deleted.",
      okButtonProps: { danger: true },
      onOk: async () => {
        try {
          await remove.mutateAsync(role.id);
          message.success("Role deleted.");
        } catch (e) {
          message.error(e instanceof Error ? e.message : "The request failed.");
        }
      },
    });
  }

  return (
    <div className="cp-card p-4 sm:p-6">
      <PageHeader
        title="Roles"
        description="What your people may see and do in the portal."
        actions={
          <>
            {canEdit ? (
              <Button type="primary" icon={<PlusOutlined />} onClick={() => open("new")}>
                New role
              </Button>
            ) : null}
          </>
        }
      />

      <FitTable<PortalRole>
        rowKey="id"
        loading={roles.isLoading}
        dataSource={roles.data ?? []}
        pagination={false}
        columns={[
          {
            title: "Role",
            render: (_, r) => (
              <div>
                <span className="font-medium">{r.name}</span> {r.isBuiltIn ? <Tag>Built-in</Tag> : null}
                {r.description ? <div className="text-xs text-gray-500">{r.description}</div> : null}
              </div>
            ),
          },
          { title: "Permissions", render: (_, r) => <span className="text-sm text-gray-600">{r.permissions.map(describe).join(", ") || "None"}</span> },
          {
            title: "Actions",
            align: "right",
            render: (_, r) =>
              canEdit && !r.isBuiltIn ? (
                <div className="flex justify-end gap-2">
                  <RowAction title="Edit" icon={<EditOutlined />} onClick={() => open(r)} />
                  <RowAction title="Delete" danger icon={<DeleteOutlined />} onClick={() => confirmDelete(r)} />
                </div>
              ) : null,
          },
        ]}
      />

      <Modal
        title={editing === "new" ? "New role" : "Edit role"}
        open={editing !== null}
        onCancel={() => setEditing(null)}
        onOk={() => form.submit()}
        confirmLoading={create.isPending || update.isPending}
        width={640}
        destroyOnHidden
      >
        <Form form={form} layout="vertical" onFinish={submit} requiredMark={false}>
          <Form.Item label="Name" name="name" rules={[{ required: true, min: 2, max: 80, message: "Enter a name (2-80 characters)." }]}>
            <Input />
          </Form.Item>
          <Form.Item label="Description" name="description">
            <Input />
          </Form.Item>
          <Form.Item label="Permissions" name="permissions" extra="You can only grant permissions that you hold yourself.">
            <Checkbox.Group className="w-full">
              <div className="flex flex-col gap-3">
                {groups.map(([module, items]) => (
                  <div key={module}>
                    <div className="mb-1 text-xs font-semibold tracking-wide text-gray-500 uppercase">{module}</div>
                    <div className="grid grid-cols-1 gap-1 sm:grid-cols-2">
                      {items.map((p) => (
                        <Checkbox key={p.key} value={p.key} disabled={!p.available}>
                          {p.description}
                        </Checkbox>
                      ))}
                    </div>
                  </div>
                ))}
              </div>
            </Checkbox.Group>
          </Form.Item>
        </Form>
      </Modal>
    </div>
  );
}
