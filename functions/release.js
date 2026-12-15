// Read the same GitHub redirect the download links follow, without sending visitor data.
export async function onRequestGet({ request, waitUntil }) {
  const key = new URL("/release", request.url).href;
  const cached = await caches.default.match(key);
  if (cached) return cached;

  const latest = await fetch("https://github.com/ugzv/snapario/releases/latest", {
    method: "HEAD", redirect: "manual", signal: AbortSignal.timeout(3000),
  }).catch(() => null);
  const tag = latest?.headers.get("location")?.match(/\/releases\/tag\/(v\d+\.\d+\.\d+)$/);
  if (!tag) return new Response(null, { status: 204 });

  const response = new Response(tag[1], { headers: { "Cache-Control": "public, max-age=300" } });
  waitUntil(caches.default.put(key, response.clone()));
  return response;
}
