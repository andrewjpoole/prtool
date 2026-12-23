// RA-4: checks the WI-06 schemas in the consumer's engine (ajv 8, JSON Schema 2020-12, ECMA-262
// regex), in both unicode (u) and non-unicode regex modes. Not run in CI (no npm in CI); run by
// hand when a schema or vector changes. See README.md in this directory.
//   NODE_PATH=<dir with ajv@8 and ajv-formats@3 installed>/node_modules node check-with-ajv.cjs <repo root>
"use strict";
const fs = require("fs");
const path = require("path");
const Ajv2020 = require("ajv/dist/2020").default;
const addFormats = require("ajv-formats").default;

const root = process.argv[2];
const vectors = path.join(root, "tests", "PrTooling.Store.Tests", "SchemaVectors");
const schemaDir = path.join(root, "docs", "schema");
const read = (f) => JSON.parse(fs.readFileSync(f, "utf8"));
const manifestId = "urn:prtool:schema:snapshot-manifest:1";
const findingsId = "urn:prtool:schema:security-findings:1";

// Every schema location that carries the rule's pattern or length bounds (both schemas): each vector
// runs against each of them.
const patternTargets = {
  owner: [[manifestId, "#/$defs/owner"], [findingsId, "#/properties/pr/properties/owner"]],
  repo: [[manifestId, "#/$defs/repo"], [findingsId, "#/properties/pr/properties/repo"]],
  sha: [[manifestId, "#/$defs/sha"], [findingsId, "#/properties/pr/properties/headSha"]],
  sha256: [[manifestId, "#/$defs/sha256"]],
  policyVersion: [[manifestId, "#/$defs/policyVersion"], [findingsId, "#/properties/redactionPolicyVersion"]],
  toolVersion: [[manifestId, "#/properties/toolVersion"]],
  reason: [
    [manifestId, "#/$defs/excludedFile/properties/reason"],
    [manifestId, "#/$defs/diffSource/properties/reason"],
    [findingsId, "#/$defs/excludedFile/properties/reason"],
  ],
  gitVersion: [[manifestId, "#/$defs/diffSource/properties/gitRecipe/properties/gitVersion"]],
  gitArgument: [[manifestId, "#/$defs/diffSource/properties/gitRecipe/properties/arguments/items"]],
  repoPath: [[manifestId, "#/$defs/repoPath"], [findingsId, "#/$defs/repoPath"]],
  storedPath: [[manifestId, "#/$defs/storedFile/properties/path"]],
  timestamp: [[manifestId, "#/$defs/timestamp"], [findingsId, "#/properties/scannedAt"]],
  findingId: [[findingsId, "#/$defs/finding/properties/id"]],
  category: [[findingsId, "#/$defs/finding/properties/category"]],
  detectorId: [[findingsId, "#/$defs/finding/properties/detectorId"]],
  placeholderId: [[findingsId, "#/$defs/finding/properties/placeholderId"]],
};

// A vector's value: "value", or "repeat" {prefix, unit, count}. Same rule as ManifestTests.VectorValue.
const vectorValue = (v) => {
  if (Object.prototype.hasOwnProperty.call(v, "value")) return v.value;
  if (!v.repeat || typeof v.repeat.unit !== "string" || !Number.isInteger(v.repeat.count) || typeof v.repeat.prefix !== "string") {
    throw new Error(`vector for ${v.rule} has neither value nor a well-formed repeat`);
  }
  return v.repeat.prefix + v.repeat.unit.repeat(v.repeat.count);
};

let failures = 0;
let checks = 0;
for (const unicodeRegExp of [true, false]) {
  const mode = unicodeRegExp ? "u" : "non-u";
  // strictRequired is off: if/then legitimately requires members declared on the parent schema.
  const ajv = new Ajv2020({ strict: true, strictRequired: false, allErrors: true, unicodeRegExp });
  addFormats(ajv);
  ajv.addSchema(read(path.join(schemaDir, "snapshot-manifest.v1.schema.json")));
  ajv.addSchema(read(path.join(schemaDir, "security-findings.v1.schema.json")));

  const check = (label, ok, expected) => {
    checks++;
    if (ok !== expected) {
      failures++;
      console.log(`FAIL [${mode}] ${label}: expected ${expected ? "valid" : "invalid"}`);
    }
  };

  const schemaFor = (file) => (file.startsWith("manifest") ? manifestId : findingsId);
  for (const file of fs.readdirSync(vectors).filter((f) => f.endsWith(".valid.json"))) {
    check(file, ajv.validate(schemaFor(file), read(path.join(vectors, file))), true);
  }

  for (const file of fs.readdirSync(path.join(vectors, "invalid"))) {
    check(`invalid/${file}`, ajv.validate(schemaFor(file), read(path.join(vectors, "invalid", file))), false);
  }

  for (const v of read(path.join(vectors, "pattern-vectors.json"))) {
    const target = patternTargets[v.rule];
    if (!target) {
      failures++;
      console.log(`FAIL [${mode}] unknown rule ${v.rule}`);
      continue;
    }

    const value = vectorValue(v);
    const label = v.repeat ? `${JSON.stringify(v.repeat.prefix)}+${JSON.stringify(v.repeat.unit)}x${v.repeat.count}` : JSON.stringify(value);
    for (const [schemaId, pointer] of target) {
      check(`${v.rule} ${label} @ ${pointer}`, ajv.validate({ $ref: schemaId + pointer }, value), v.valid);
    }
  }
}

console.log(`${checks} checks, ${failures} failures`);
process.exit(failures === 0 ? 0 : 1);
