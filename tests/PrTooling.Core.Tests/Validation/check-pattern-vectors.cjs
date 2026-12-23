// RA-4 oracle check for schema-pattern-vectors.json: every vector's "valid" must be ajv 8's result
// (draft 2020-12, unicodeRegExp on and off) and RegExp's (u and non-u), and every location must still
// hold the recorded pattern. Not run by dotnet test; run it by hand when a schema pattern or a vector changes:
//   npm install ajv@8   (in a scratch directory, never in the repository)
//   node tests/PrTooling.Core.Tests/Validation/check-pattern-vectors.cjs <that directory>/node_modules
const path = require('path');
const fs = require('fs');
const [modules] = process.argv.slice(2);
const Ajv2020 = require(path.join(modules, 'ajv/dist/2020')).default;
const root = path.join(__dirname, '..', '..', '..');
const docs = {
  'urn:prtool:schema:prstory:1': JSON.parse(fs.readFileSync(path.join(root, 'docs/schema/prstory.v1.schema.json'), 'utf8')),
  'urn:prtool:schema:reviewstate:1': JSON.parse(fs.readFileSync(path.join(root, 'docs/schema/reviewstate.v1.schema.json'), 'utf8')),
};
const get = (doc, ptr) => ptr.split('/').slice(1).map(t => t.replace(/~1/g, '/').replace(/~0/g, '~')).reduce((o, k) => o[k], doc);
const file = JSON.parse(fs.readFileSync(path.join(__dirname, 'schema-pattern-vectors.json'), 'utf8'));
let failures = 0;
let runs = 0;
for (const p of file.patterns) {
  const pattern = get(docs[p.schema], p.location).pattern;
  if (pattern !== p.pattern) {
    failures++;
    console.log(`FAIL ${p.schema}#${p.location}: the schema pattern changed`);
    continue;
  }

  const engines = [];
  for (const unicodeRegExp of [true, false]) {
    const v = new Ajv2020({ strict: false, unicodeRegExp }).compile({ type: 'string', pattern });
    engines.push([`ajv8 unicodeRegExp=${unicodeRegExp}`, s => v(s)]);
  }

  engines.push(['RegExp u', s => new RegExp(pattern, 'u').test(s)]);
  engines.push(['RegExp', s => new RegExp(pattern).test(s)]);
  for (const vector of p.vectors) {
    const input = vector.units ? String.fromCharCode(...vector.units) : vector.input;
    for (const [name, test] of engines) {
      runs++;
      if (test(input) !== vector.valid) {
        failures++;
        console.log(`FAIL ${name} ${p.location} ${JSON.stringify(input)}: expected ${vector.valid}`);
      }
    }
  }
}

console.log(`${runs} checks, ${failures} failures`);
process.exit(failures ? 1 : 0);
