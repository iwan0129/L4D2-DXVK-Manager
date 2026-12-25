import test from "node:test";
import assert from "node:assert/strict";
import { normalizeLaunchArguments } from "../../DxvkManager.Desktop/wwwroot/app.js";

test("normalizeLaunchArguments trims and collapses whitespace", () => {
  assert.equal(normalizeLaunchArguments("  -game   csgo \n "), "-game csgo");
});

test("normalizeLaunchArguments handles empty input", () => {
  assert.equal(normalizeLaunchArguments(""), "");
  assert.equal(normalizeLaunchArguments("   "), "");
});