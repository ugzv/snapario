import { test } from "node:test";
import assert from "node:assert/strict";
import { suggestedBuild } from "../site/downloads.js";

test("Mac browsers can report MacIntel even on Apple silicon", async () => {
  assert.equal(await suggestedBuild({ platform: "MacIntel" }), "mac");
});

test("An iPad using a desktop user agent should get sharing, not the Mac installer", async () => {
  assert.equal(await suggestedBuild({ platform: "MacIntel", maxTouchPoints: 5 }), "mobile");
  assert.equal(await suggestedBuild({ userAgent: "Mozilla/5.0 (iPhone; CPU iPhone OS like Mac OS X)" }), "mobile");
  assert.equal(await suggestedBuild({ userAgentData: { platform: "Android" } }), "mobile");
});

test("Windows uses the CPU hint even when the browser advertises x64", async () => {
  const device = { userAgent: "Windows NT 10.0; Win64; x64", platform: "Win32", maxTouchPoints: 10 };
  for (const [architecture, expected] of [["arm", "arm64"], ["x86", "x64"]]) {
    const userAgentData = { platform: "Windows", getHighEntropyValues: async () => ({ architecture, bitness: "64" }) };
    assert.equal(await suggestedBuild({ ...device, userAgentData }), expected);
  }
});

test("Windows without CPU hints uses an explicit Arm marker or defaults to x64", async () => {
  const blocked = { platform: "Windows", getHighEntropyValues: async () => { throw Error("Blocked"); } };
  assert.equal(await suggestedBuild({ userAgentData: blocked }), "x64");
  assert.equal(await suggestedBuild({ userAgent: "Windows NT 10.0; ARM64" }), "arm64");
  assert.equal(await suggestedBuild({ platform: "Win32" }), "x64");
});

test("Unsupported systems keep the manual choices", async () => {
  assert.equal(await suggestedBuild({ platform: "Linux x86_64" }), undefined);
  const win32 = { platform: "Windows", getHighEntropyValues: async () => ({ architecture: "x86", bitness: "32" }) };
  assert.equal(await suggestedBuild({ userAgentData: win32 }), undefined);
});
