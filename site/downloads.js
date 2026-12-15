// Only ask for a CPU on Windows. The Mac download is the same for every supported Mac.
export async function suggestedBuild({ userAgentData, userAgent = "", platform, maxTouchPoints }) {
  const os = userAgentData?.platform || platform || "";
  const mac = /^Mac/.test(os) || userAgent.includes("Macintosh");
  // iPadOS can ask for desktop sites and identify itself as a Mac.
  if (userAgentData?.mobile || /Android|iPhone|iPad|iPod|Windows Phone/.test(os + " " + userAgent) ||
      (mac && maxTouchPoints > 1)) return "mobile";

  if (/^Win/.test(os) || userAgent.includes("Windows NT")) {
    const cpu = await userAgentData?.getHighEntropyValues?.(["architecture", "bitness"]).catch(() => null);
    if (cpu?.bitness === "32") return;
    if (cpu?.architecture) return cpu.architecture === "arm" ? "arm64" : "x64";
    return /ARM64|aarch64/i.test(userAgent) ? "arm64" : "x64";
  }
  if (mac) return "mac";
}
