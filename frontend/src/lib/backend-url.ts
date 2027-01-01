export function getPublicBackendBaseUrl(): string {
  const configuredUrl = process.env.NEXT_PUBLIC_BACKEND_API_URL?.trim();

  if (!configuredUrl) {
    throw new Error(
      "NEXT_PUBLIC_BACKEND_API_URL is required for client-side API requests.",
    );
  }

  let url: URL;
  try {
    url = new URL(configuredUrl);
  } catch {
    throw new Error(
      "NEXT_PUBLIC_BACKEND_API_URL must be an absolute HTTP or HTTPS URL.",
    );
  }

  if (url.protocol !== "http:" && url.protocol !== "https:") {
    throw new Error("NEXT_PUBLIC_BACKEND_API_URL must use HTTP or HTTPS.");
  }

  return configuredUrl.replace(/\/+$/, "");
}
