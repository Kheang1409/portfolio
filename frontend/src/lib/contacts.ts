import type { ContactRequest, ContactResponse } from "@/lib/api/types";
import { getPublicBackendBaseUrl } from "@/lib/backend-url";

export async function postContact(
  payload: ContactRequest,
): Promise<ContactResponse> {
  const response = await fetch(`${getPublicBackendBaseUrl()}/api/contacts`, {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(payload),
    cache: "no-store",
  });

  if (!response.ok) {
    const text = await response.text().catch(() => "");
    throw new Error(text || `Request failed (${response.status})`);
  }

  return (await response.json()) as ContactResponse;
}
