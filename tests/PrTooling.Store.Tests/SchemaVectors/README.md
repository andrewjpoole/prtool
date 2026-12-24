# WI-06 schema vectors (RA-4)

Cross-engine vectors for `docs/schema/snapshot-manifest.v1.schema.json`. All data is synthetic.
(The security-findings schema and its vectors were removed in WI-07: no fetch-time scan in M0, ADR-0002.)

| File | What it is | Checked by |
|---|---|---|
| `*.valid.json` | The writer's exact output for fixed synthetic input. | `ManifestTests.Golden_vectors_are_the_writers_exact_output` (byte for byte), the .NET structural check, and ajv (must be valid). |
| `invalid/*.json` | One-change mutations of the valid files. Each fails on exactly one keyword (column fields, a value field, a missing `bodyEditedAfterReview`, U+2028 traversal, trailing LF, and so on). | ajv (must be invalid). |
| `pattern-vectors.json` | Values for every schema pattern, including U+2028/U+2029 and trailing-LF cases, and max / max+1 vectors for every bounded quantifier and maxLength (ASCII and astral). A vector is `value`, or `repeat` `{prefix, unit, count}` for long values. Each rule runs against every schema location that carries it. | ajv against the schema subschema, and `ManifestTests.The_dotnet_port_of_each_schema_pattern_agrees_with_the_vectors` against the .NET port (`\A...\z`). |

## Regenerating the valid files

When the writer's output changes on purpose:

```sh
PRTOOL_UPDATE_SCHEMA_VECTORS=1 dotnet test --project tests/PrTooling.Store.Tests
```

Then regenerate the invalid mutations if their base changed, and re-run ajv.

## Running ajv (JSON Schema 2020-12, ECMA-262 regex, u and non-u modes)

Install ajv in a scratch directory outside the repository, then:

```sh
npm install --ignore-scripts ajv@8 ajv-formats@3      # in the scratch directory
NODE_PATH=<scratch>/node_modules node tests/PrTooling.Store.Tests/SchemaVectors/check-with-ajv.cjs "$PWD"
```

It prints `N checks, 0 failures` on success. Last run (WI-07): ajv 8, ajv-formats 3, 258 checks, 0 failures.
