// snappario.com and the www names lead to snapario.com, keeping the path and query.
const ALIASES = ["www.snapario.com", "snappario.com", "www.snappario.com"];

export function onRequest({ request, next }) {
  const url = new URL(request.url);
  if (!ALIASES.includes(url.hostname)) return next();
  url.hostname = "snapario.com";
  return Response.redirect(url.toString(), 301);
}
