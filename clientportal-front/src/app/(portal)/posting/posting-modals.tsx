"use client";

import { App, Checkbox, DatePicker, Form, Input, Modal, Select } from "antd";
import dayjs, { type Dayjs } from "dayjs";
import { usePostingAction } from "@/lib/posting-queries";
import type { PostingPost, PostingProperty } from "@/lib/types";

const DATE = "YYYY-MM-DD";

/** Runs one change and says why when the server refuses it. */
function useSubmit() {
  const { message } = App.useApp();
  const action = usePostingAction();
  const submit = async (path: string, method: "POST" | "PUT", json: unknown, done: () => void) => {
    try {
      await action.mutateAsync({ path, method, json });
      done();
    } catch (e) {
      message.error(e instanceof Error ? e.message : "The request failed.");
    }
  };
  return { submit, saving: action.isPending };
}

interface PostForm {
  code: string;
  name: string;
  position: string;
  armed: boolean;
  notes?: string;
}

export function PostModal({ propertyId, post, onClose }: { propertyId: string; post: PostingPost | null; onClose: () => void }) {
  const { submit, saving } = useSubmit();
  const [form] = Form.useForm<PostForm>();
  const path = `properties/${propertyId}/posts${post ? `/${post.id}` : ""}`;
  return (
    <Modal open title={post ? "Edit post location" : "Add post location"} okText="Save" confirmLoading={saving} onCancel={onClose} onOk={() => form.submit()}>
      <Form
        form={form}
        layout="vertical"
        requiredMark={false}
        initialValues={{ code: post?.code, name: post?.name, position: post?.position, armed: post?.armed ?? false, notes: post?.notes ?? "" }}
        onFinish={(v) => submit(path, post ? "PUT" : "POST", { ...v, notes: v.notes || null }, onClose)}
      >
        <Form.Item label="Code" name="code" rules={[{ required: true, message: "Enter a code." }]}>
          <Input maxLength={40} />
        </Form.Item>
        <Form.Item label="Name" name="name" rules={[{ required: true, message: "Enter a name." }]}>
          <Input maxLength={200} placeholder="Main gate" />
        </Form.Item>
        <Form.Item label="Position needed" name="position" rules={[{ required: true, message: "Say who the post needs." }]}>
          <Input maxLength={100} placeholder="Regular guard" />
        </Form.Item>
        <Form.Item name="armed" valuePropName="checked">
          <Checkbox>Armed post</Checkbox>
        </Form.Item>
        <Form.Item label="Notes" name="notes">
          <Input.TextArea rows={2} maxLength={500} />
        </Form.Item>
      </Form>
    </Modal>
  );
}

interface PlaceForm {
  propertyId: string;
  postId?: string;
  effectiveDate: Dayjs;
}

export function PlaceModal({ ids, properties, onClose, onPlaced }: { ids: string[]; properties: PostingProperty[]; onClose: () => void; onPlaced: () => void }) {
  const { submit, saving } = useSubmit();
  const [form] = Form.useForm<PlaceForm>();
  const propertyId = Form.useWatch("propertyId", form);
  const posts = properties.find((p) => p.id === propertyId)?.posts ?? [];
  return (
    <Modal open title={`Assign ${ids.length} guard${ids.length === 1 ? "" : "s"}`} okText="Assign" confirmLoading={saving} onCancel={onClose} onOk={() => form.submit()}>
      <Form
        form={form}
        layout="vertical"
        requiredMark={false}
        initialValues={{ propertyId: properties.length === 1 ? properties[0].id : undefined, effectiveDate: dayjs() }}
        onFinish={(v) =>
          submit("place", "POST", { deploymentIds: ids, propertyId: v.propertyId, postId: v.postId ?? null, effectiveDate: v.effectiveDate.format(DATE) }, onPlaced)
        }
      >
        <Form.Item label="Property" name="propertyId" rules={[{ required: true, message: "Choose a property." }]}>
          <Select options={properties.map((p) => ({ value: p.id, label: p.name }))} onChange={() => form.setFieldValue("postId", undefined)} />
        </Form.Item>
        <Form.Item label="Post location (optional)" name="postId">
          <Select allowClear disabled={!propertyId} options={posts.map((p) => ({ value: p.id, label: `${p.code} - ${p.name}` }))} />
        </Form.Item>
        <Form.Item label="From" name="effectiveDate" extra="Where they were before this date stays in their history." rules={[{ required: true, message: "Choose a date." }]}>
          <DatePicker className="w-full" disabledDate={(d) => d.isBefore(dayjs(), "day")} />
        </Form.Item>
      </Form>
    </Modal>
  );
}
