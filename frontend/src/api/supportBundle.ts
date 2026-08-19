import { getAccessToken, handleUnauthorizedResponse } from "./httpClient";

export interface DownloadedSupportBundle {
  blob: Blob;
  fileName: string;
}

export async function downloadSupportBundle(): Promise<DownloadedSupportBundle> {
  const controller = new AbortController();
  const timeout = window.setTimeout(() => controller.abort("timeout"), 60_000);
  try {
    const headers = new Headers();
    const token = getAccessToken();
    if (token) headers.set("Authorization", `Bearer ${token}`);
    const response = await fetch("/api/admin/support-bundle", {
      method: "POST",
      headers,
      signal: controller.signal,
    });
    handleUnauthorizedResponse(response);
    if (!response.ok) {
      const text = await response.text();
      throw new Error(text || `Support bundle failed with HTTP ${response.status}.`);
    }

    const disposition = response.headers.get("Content-Disposition") ?? "";
    const utf8 = disposition.match(/filename\*=UTF-8''([^;]+)/i)?.[1];
    const plain = disposition.match(/filename="?([^";]+)"?/i)?.[1];
    const fileName = decodeURIComponent(utf8 ?? plain ?? "edgegateway-support.zip");
    return { blob: await response.blob(), fileName };
  } finally {
    window.clearTimeout(timeout);
  }
}
