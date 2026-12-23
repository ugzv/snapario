// Counts copies of Snapario in use, without telling them apart. Each copy that has counting on
// says once a day which version it is and whether this is its first day this week or month, and
// that is added to a total in the D1 database of Tools/usage.sql. No ID and no address is
// stored, and the time only as a day.
const PLAIN = {
  platform: /^(mac|windows)$/,
  version: /^\d{1,3}\.\d{1,3}\.\d{1,6}$/,
  system: /^\d{1,3}(\.\d{1,6}){0,2}$/,
  chip: /^(arm64|x64)$/,
  age: /^(new|week|month|quarter|older)$/,
};

export async function onRequestPost({ request, env }) {
  const text = await request.text();
  let said;
  try { said = text.length < 500 && JSON.parse(text); } catch { said = null; }
  const known = said && Object.entries(PLAIN).every(([name, form]) => typeof said[name] === "string" && form.test(said[name]));
  if (!known || typeof said.week !== "boolean" || typeof said.month !== "boolean") return new Response(null, { status: 400 });

  // A failure is answered as one, and the copy tries again later.
  await env.COUNTS.prepare(`INSERT INTO counts (day, platform, version, system, chip, country, age, copies, week, month)
    VALUES (?1, ?2, ?3, ?4, ?5, ?6, ?7, 1, ?8, ?9)
    ON CONFLICT DO UPDATE SET copies = copies + 1, week = week + ?8, month = month + ?9`)
    .bind(new Date().toISOString().slice(0, 10), said.platform, said.version, said.system, said.chip,
      request.cf?.country ?? "XX", said.age, Number(said.week), Number(said.month))
    .run();
  return new Response(null, { status: 204 });
}
