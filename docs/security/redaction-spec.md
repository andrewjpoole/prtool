# Redaction specification (v1, policy version `1.1.0`)

**Status (2026-12-23): deferred (ADR-0002, CLI-first).** prtool has no LLM client, so no enforcement point E2 to E4 exists. The merged engine (WI-R1) stays dormant. This specification may return as a filter inside `prtool fetch` (E1) if the user's assumption that an engineer's approved agent may read what the engineer may view is not confirmed by their security or compliance team. Treat everything below as the design for that filter.

Status: draft v1, revised 2026-12-09 to reconcile with `docs/adr/ADR-0001-solution-layout-and-stack.md`, `docs/schema/README.md` and `docs/M0-plan.md`; revised again 2026-12-09 by Bilbo to clear Elrond's review, and by Gimli to clear Elrond's re-review RR4 (both pre-implementation, so the policy version stays `1.0.0`); revised 2026-12-10 by Faramir for the WI-R1 review findings B1-B4 (§2, §3.1, §3.7, §3.8). WI-R1 had not merged or produced any stored, cached or egressed output, so the policy version still stays `1.0.0`; any change after WI-R1 merges bumps it per §4. Revised 2026-12-11 by Galadriel for WI-R2 (§3.2 A13 left boundaries, §3.3 known-public probes, §3.4 unquoted-identifier tightening and masked matching, §3.5 rule interplay, §3.6 separator-bounded IBAN/PAN parts and CUSTOM_TERM input, §3.7 A1 integrity forms): policy version `1.1.0`. Reviewed 2026-12-11 by Faramir (WI-15): choices approved with the corrections in §3.2 (unbounded GitHub and Entra tokens, ASCII right boundary for AWS), §3.3 (tie-break ruling), §3.4 (digit rule also covers the call/index skip), §3.6 (IBAN/PAN window coverage, CUSTOM_TERM allowlist exemption and capacity), the §3.6 residuals list and §7 (columns internal only); these corrections are part of `1.1.0`, which has not merged. Owner: Faramir. Implementers: Galadriel (the redaction engine, types, detectors and §3.9 limits per `docs/M0-plan.md` WI-R1/WI-R2; LLM egress, response scan, cache, debug capture), Gimli (wiring the fetch-time scan into `prtool fetch` and the file-backed key provider, WI-07s; **[forward]** trace capture). Tests: Samwise. Gate: Elrond.
Companion: `docs/security/threat-model.md` (threat IDs referenced as T-xx-n).

## 1. Principles

1. **Fail closed.** If the redactor throws, times out, or cannot scan an input, nothing is sent and nothing is persisted to a sink that requires redaction. Never fall back to the raw text.
2. **Preserve lines.** Redaction never adds or removes a line break. Line N of the input is line N of the output, so diff anchors, `HunkRef`s and `Anchor` line ranges stay valid. Columns may shift; any column-based anchor must be computed against redacted text.
3. **Over-redaction is the accepted failure direction.** A redacted benign value costs a little model context. A missed secret is an incident.
4. **No value leaves the redactor.** Findings and logs carry category, location, detector id and placeholder id. Never the value, a prefix, a suffix, a length, or an unsalted hash.
   - Corollary for derived artefacts: identifiers in anything that may be sent to an LLM or shared (`PrStory`, `ReviewState`, exports) are **content-blind**. HunkRefs (`h1-`, `f1-`) and the diff fingerprint (`dfp1-`) hash only paths, hunk-header numbers and line-prefix characters, never line content (`docs/schema/README.md` §4). Content binding comes from `prRef.baseSha`/`headSha`.
   - Content hashes are allowed only as local integrity or cache keys that stay under `fixtures/raw/` or `.prtool/` (snapshot `diffSha256` and per-file `sha256`, LLM cache key, egress-audit payload hash over redacted text). They are never copied into a story, finding, log, span or export.
5. **Redaction by type, not by discipline.** The LLM client, debug-capture writer, cache writer and trace writer accept only `RedactedText` (or a type built from it), which only the redactor can construct.
6. **Pure and deterministic.** The redactor is a pure function of (input, context, installation key, policy version). Home: its own pure, BCL-only assembly `PrTooling.Redaction` (ADR-0001 §2), not `PrTooling.Core`, so the only code that can construct `RedactedText` is one small project. The key is passed in as bytes through `IRedactionKeyProvider`; the file-backed provider (`.prtool/redaction.key`, 0600) lives in `PrTooling.Cli` and is delivered by `docs/M0-plan.md` WI-07s, which owns its acceptance tests. The one exception: `prtool llm ping` always uses a temporary in-memory key (constant prompt, no ids emitted, no key file written; M0-plan WI-08). Type rules are in §4.

## 2. Placeholder format

```
[[REDACTED:<CATEGORY>:<id>]]
```

- `CATEGORY`: one of the upper-snake-case categories in §3 (`[A-Z0-9_]+`), plus `UNSCANNABLE`, `EXCLUDED_FILE` and `KNOWN_PUBLIC`. The set is **closed**: text is recognised as an existing placeholder (for idempotence, the §3.7 allowlist, line-context masking and the §3.9 length cap) only when its category is in this set (`RedactionCategories.All`; a new category must be added there). An open `[A-Z0-9_]+` grammar would let the category field hide a value such as an AWS access key id or a digits-only identifier.
- `id`: first 8 lowercase hex characters of `HMAC-SHA256(key, utf8(matchedValue))`.
- `key`: 32 random bytes in `.prtool/redaction.key`, created on first use with mode `0600` inside a `0700` `.prtool/` by the file-backed `IRedactionKeyProvider` in `PrTooling.Cli` (`docs/M0-plan.md` WI-07s), and reused on later runs. Never committed, never logged, never sent, never printed (not even its length). An existing key that cannot be read, or is not 32 bytes, fails closed: the command stops and no new key is generated silently. If the key is deliberately deleted, ids change and the LLM cache misses; nothing else breaks. Exception: `prtool llm ping` uses a temporary in-memory key (§1.6).

Properties:

- **Stable**: the same value gets the same id across files, the diff, touched-file contents, prompts and runs on this machine, so the model (and a human) can see "the same key is used in three places" without seeing it.
- **Non-reversible**: the HMAC key stops dictionary attacks on low-entropy values (an unsalted hash of `hunter2` is trivially reversed).
- **Safe in every carrier**: ASCII only; no `<>` (HTML), no `{}` (format strings, templates), no `"` or `\` (JSON, C# strings), no newline.
- **Unique enough**: `[[REDACTED:` does not occur in normal C# (nested collection expressions are `[[1, 2]]`, not followed by `REDACTED:`). Placeholders are themselves allowlisted so redaction is idempotent, but only the text they cover: a detected span that lies wholly inside existing placeholders is dropped; a span that also covers text outside them is redacted in each part outside them (each part gets its own placeholder). The id is not checked (it cannot be without the value), so a placeholder-shaped string never protects anything but itself. Exception: the single-line private-key span (§3.1) is kept whole even if it covers a placeholder, so no BEGIN marker survives.

Replacement scope:

- **Value-group detectors** (connection-string keys, keyword assignments, SAS `sig`, URL passwords) replace only the value and keep the key name, so the model still sees `Password=[[REDACTED:DB_PASSWORD:3f1a9c0e]]`.
- **Whole-token detectors** (JWT, provider tokens, key blobs) replace the full match.
- **Multi-line blocks** (PEM private keys): each line inside the block, `BEGIN` and `END` lines included, becomes the block's placeholder; the id is computed over the whole block. Leading whitespace and the diff prefix are kept.
- **Unscannable lines** (over the length cap, or a regex timeout): the whole line content after the diff prefix becomes `[[REDACTED:UNSCANNABLE:<id>]]`.

Diff handling:

- Lines in a hunk keep their first character (`+`, `-`, space). Scan and replace only `line[1..]`.
- File-header lines are not scanned, and are recognised only in a file header (after `diff --git`, or a `---` line directly followed by `+++`). Path-bearing headers (`diff --git`, `---`, `+++`, `rename from/to`, `copy from/to`, `Binary files … differ`) are recognised by prefix. Headers without a path are recognised only in their exact shape: `index <hex>..<hex>[ <6 octal>]`, `(new file|deleted file|old|new) mode <6 octal>`, `(dis)similarity index <n>%`, `GIT binary patch`, and `literal|delta <n>` inside a binary patch. Any other line is content and is scanned (fail closed). On `@@ -a,b +c,d @@ <context>` lines, scan only `<context>`.
- `\r` before `\n` is preserved. Only the exact line `\ No newline at end of file` is a marker and left untouched; any other line starting `\` is content and is scanned. Inside a hunk it also ends the hunk, and the rest of the hunk is scanned in full.
- Base and head file contents are redacted with the same key, so ids match between the diff and the files.
- HunkRefs and the diff fingerprint are computed by our code over the raw (stored) diff, never by the model. Because redaction preserves line count and prefix characters, the redacted diff gives the same values (§8 test 32).

## 3. Detectors

All patterns are .NET regexes. Compile with `RegexOptions.CultureInvariant | RegexOptions.NonBacktracking` (add `IgnoreCase` where marked `[i]`). Patterns avoid lookarounds and backreferences so they are NonBacktracking-compatible. Where a pattern cannot be, use a 250 ms match timeout and treat a timeout as unscannable (§2).

Run order: §3.1 multi-line state machine, then §3.2 to §3.6 single-line detectors in the order listed. Collect spans, merge overlaps (§4), then replace right to left.

Severity drives behaviour at fetch (§6): **CRITICAL** (live-looking credential), **HIGH** (likely credential), **MEDIUM** (personal or financial data), **LOW** (identifier), **INFO** (record only).

### 3.1 Private keys (multi-line) — `PRIVATE_KEY`, CRITICAL

- Begin: `-----BEGIN[A-Z0-9 ]*PRIVATE KEY( BLOCK)?-----` (covers RSA, EC, DSA, OPENSSH, ENCRYPTED, PGP).
- End: `-----END[A-Z0-9 ]*PRIVATE KEY( BLOCK)?-----`.
- State machine per file / per hunk side: from the BEGIN line, redact every line through the END line. If there is no END within 200 lines, or before the end of the hunk or file, redact to that boundary (fail closed).
- Single-line form (escaped `\n` inside a JSON or C# string): if a line contains a BEGIN marker, redact from the marker to the END marker or, if none, to the end of the line.
- Choosing between the two forms: a BEGIN marker is **closed** when an END marker follows it on the same line. A line whose BEGIN markers are all closed uses the single-line form only. A line with an unclosed BEGIN starts a multi-line block (through END, the 200-line cap, or the hunk side / file boundary):
  - if an escaped `\n` follows the unclosed BEGIN on that line (a key in a C# / JS string concatenation, or a wrapped JSON string), the BEGIN line keeps its single-line span and the block covers the following lines;
  - otherwise the BEGIN line is itself the first block line.
  The block id is computed over the BEGIN line through the last block line. A line that ends one block (its END marker) can start the next one if an unclosed BEGIN follows that END on the same line.
- Out of scope for v1 (accepted residual, `[forward]` WI-R2): a key body with no BEGIN marker in the scanned view (a hunk that changes only body lines of a key in a non-`.pem` file, or whose BEGIN line appears only in the `@@` function context); a BEGIN marker split across string literals or lines; lowercase markers. `.pem`/`.crt` diffs are covered by §3.8 regardless.
- Also: lines starting `PuTTY-User-Key-File-`. Redact that line and the following `Private-Lines` block.

### 3.2 Provider tokens and structured secrets — whole-token

| Category | Severity | Pattern (replace the group shown, otherwise the whole match) |
|---|---|---|
| `JWT` | HIGH | `eyJ[A-Za-z0-9_-]{10,}\.eyJ[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]*` |
| `GITHUB_TOKEN` | CRITICAL | `gh[pousr]_[A-Za-z0-9]{36,}\|github_pat_[A-Za-z0-9_]{22,}` (no left word boundary, so `100644ghp_…` is detected; WI-R1 A13). No upper bound and no right `\b` (WI-R2, Faramir): an upper bound with a trailing boundary leaves a token glued to a longer run unmatched, and .NET `\b` is Unicode, so `ghp_…é` was missed. The greedy run is redacted whole (fail closed). |
| `LLM_API_KEY` | CRITICAL | `(^\|[^A-Za-z])(sk-[A-Za-z0-9_-]{20,})`, group 2 (OpenAI, Anthropic `sk-ant-`, LiteLLM virtual keys). A letter before `sk-` (`task-`, `disk-`) still blocks it; a digit or `_` does not (A13). |
| `AWS_ACCESS_KEY` | CRITICAL | `(^\|[^A-Za-z])((AKIA\|ASIA)[0-9A-Z]{16})($\|[^A-Za-z0-9])`, group 2 (a digit before the prefix no longer hides it; A13). The right boundary is an ASCII class, not `\b`, so a following non-ASCII letter does not hide the key. |
| `WEBHOOK_SECRET` | CRITICAL | `whsec_[A-Za-z0-9+/=]{16,}` (no left word boundary; A13) |
| `AZURE_CLIENT_SECRET` | CRITICAL | `[A-Za-z0-9_~.]{3}[0-9]Q~[A-Za-z0-9_~.-]{31,}` (Entra app secret format). WI-R2 (Faramir): no boundary groups and no upper bound. The `{31,34}` bound with a trailing class boundary missed a secret followed by `.`, `-` or `~` (a sentence-ending full stop in a PR body) or preceded by `_`, `-` or `.`; `[0-9]Q~` is distinctive enough on its own. A trailing `.`/`-`/`~` is redacted with the secret (fail closed). |
| `AZURE_STORAGE_KEY` | CRITICAL | `(^\|[^A-Za-z0-9+/])([A-Za-z0-9+/]{86}==)`, group 2 (64-byte base64: Storage and Cosmos account keys). See the lockfile exclusion in §3.7. |
| `AZURE_SAS` | CRITICAL | [i] `[?&]sig=([A-Za-z0-9%+/=_-]{16,})`, group 1. Flag the whole URL in the finding. |
| `AZURE_FUNCTION_KEY` | HIGH | [i] `[?&]code=([A-Za-z0-9_%=-]{20,})`, group 1; and [i] `x-functions-key["']?\s*[:=,]\s*["']?([A-Za-z0-9_=-]{20,})`, group 1 |
| `AUTH_HEADER` | HIGH | [i] `\b(bearer\|basic\|sharedaccesssignature)\s+([A-Za-z0-9._~+/%=-]{16,})`, group 2 |
| `URL_CREDENTIALS` | HIGH | `\b[a-z][a-z0-9+.-]{1,20}://([^/\s:@"']+):([^/\s@"']+)@`, group 2 (password only) |
| `CERTIFICATE_BLOB` | CRITICAL if the line matches [i] `pfx\|p12\|pkcs12\|privatekey\|private_key`, else INFO | `\bMII[A-Za-z0-9+/]{200,}={0,2}` (DER base64), or any base64 run of 200+ characters on a line matching [i] `pfx\|p12\|pkcs12\|cert\|certificate\|privatekey\|rawdata`. Redacted in both cases. |

(In the table, `\|` is a literal `|` in the regex; it is escaped only for Markdown.)

### 3.3 Connection strings — value-group, `[i]`

Applies only to lines that look like connection strings: the line matches `\b(Endpoint|AccountName|AccountEndpoint|DefaultEndpointsProtocol|Server|Data Source|Host)\s*=` and contains `;`.

On such lines, redact the value of every sensitive key:

```
\b(AccountKey|SharedAccessKey|SharedAccessSignature|Secret|Password|Pwd|AccessKey|ClientSecret|Id)\s*=\s*([^;"'\s]+)
```

Replace group 2. Category by context, first match wins:

| Line contains | Category | Severity |
|---|---|---|
| `.azconfig.io` (`Endpoint=…;Id=…;Secret=…`) | `AZURE_APPCONFIG_CONNSTR` | CRITICAL (`Secret`), LOW (`Id`) |
| `sb://` or `SharedAccessKeyName` | `AZURE_SB_CONNSTR` (Service Bus, Event Hubs) | CRITICAL |
| `AccountEndpoint=` | `AZURE_COSMOS_KEY` | CRITICAL |
| `AccountName=` or `DefaultEndpointsProtocol=` | `AZURE_STORAGE_CONNSTR` | CRITICAL |
| `Server=`, `Data Source=`, `Host=` | `DB_PASSWORD` | CRITICAL |
| otherwise | `CONNSTR_SECRET` | HIGH |

The key `Id` is redacted only on `.azconfig.io` lines.

Known-public probes (WI-R2, so the §3.7 entries for the Storage emulator are reachable): on any line, the value of `AccountName` ([i] `\bAccountName\s*=\s*([^;"'\s]+)`, group 1, detector `cs.devstore-account`) and the whole of [i] `\bUseDevelopmentStorage\s*=\s*[^;"'\s]+` (detector `cs.devstore-shortcut`) are checked against the §3.7 known-public set. A known-public value is recorded as INFO `KNOWN_PUBLIC`; any other value is neither redacted nor recorded, so account names stay visible (§8 case 7). The emulator keys are already reachable through `cs.accountkey` and `AZURE_STORAGE_KEY`. When two detectors find the same known-public span it is recorded once.

Tie-break (ruled by Faramir, WI-R2): §4 step 4 stands. With equal severity the earlier detector wins, so an 88-character `AccountKey` value in a Storage or Cosmos connection string is reported as `AZURE_STORAGE_KEY` / `tok.azure-storage-key` (§3.2), not `AZURE_STORAGE_CONNSTR` / `AZURE_COSMOS_KEY`. Shorter values get the §3.3 category. Reasons: both are CRITICAL and redact the same span, so only the label differs; `AZURE_STORAGE_KEY` is defined as "Storage and Cosmos account keys"; and moving §3.3 ahead of §3.2 would mislabel provider tokens used as connection-string values (a `ghp_` token as `Password=` would become `DB_PASSWORD`). Tests cover both rows: an 88-character key (`AZURE_STORAGE_KEY`) and a shorter key (the §3.3 category).

### 3.4 Keyword assignments (generic) — `GENERIC_SECRET`, HIGH, value-group, `[i]`

```
([A-Za-z0-9_.-]*(secret|passw(or)?d|pwd|token|api[_-]?key|access[_-]?key|private[_-]?key|client[_-]?secret|signing[_-]?key|hmac[_-]?key|credential|conn(ection)?[_-]?str(ing)?)[A-Za-z0-9_.-]*)["']?\s*(:|=>|:=|=)\s*(@?"|'|`)?([^"'`\s;,)]{6,})
```

Covers C# (`string password = "…"`, `ClientSecret = "…"`), JSON (`"ClientSecret": "…"`), YAML (`token: …`), env files and shell (`API_KEY=…`), Bicep and ARM parameter defaults. Replace the last group, subject to these guards:

- **Quoted value** (group 5 captured): redact if the value has 6+ characters and is not allowlisted (§3.7).
- **Unquoted value**: skip a value **that contains no digit** and is wholly code-shaped: `^[A-Za-z_@$][A-Za-z0-9_.]*([(\[][A-Za-z0-9_.]*\]?)?$`, that is an identifier or member access (`configuration`, `options.ClientSecret`), optionally followed by one call or index opener and an identifier argument (`configuration[` from `configuration["X"]`, `GetSecret(` from `GetSecret("X")`, `config[key]`). The value group itself can contain `(` and `[`, so the check is on the whole value, not on the character after it. WI-R2 (Faramir): the digit rule covers the call/index form too, and the call/index form must cover the whole value, otherwise `DB_PASSWORD=Summer[2024]!` and `password=abc(Xy7kQ9zP` were skipped. Otherwise redact if the value has 8+ characters and Shannon entropy ≥ 3.0 bits per character. WI-R2: without the digit condition every letter-first alphanumeric env value (`API_KEY=Kq7Wm2xP`) would be skipped, which fails open against the env-file case this detector exists for. (Below 8 characters entropy cannot reach 3.0, so the length bar is implied.)
- Skip when the key is a type or member declaration with no value (`public string ClientSecret { get; set; }` does not match, because there is no assignment operator).
- §3.3 to §3.6 patterns run on the line with existing placeholders blanked (same offsets), so placeholder text (for example the category name `GENERIC_SECRET`) never acts as a key, value or delimiter.

### 3.5 High-entropy literals — `HIGH_ENTROPY`, LOW

Quoted string literals (`"…"`, `'…'`, `@"…"`, `"""…"""` on one line) whose content is:

- base64 or base64url charset, 32+ characters, entropy ≥ 4.0; or
- hex, 40+ characters, entropy ≥ 3.0, **and** not a pure 40-character or 64-character hex string on a line matching [i] `sha|commit|hash|digest|etag|checksum`.

Redacted. Severity LOW: these are reported in the summary count, not one line per finding. A pure-hex value is also within the base64 charset, so both rules apply to it; the 40/64-character hash-context exception applies to both. The charset is the union of base64 and base64url.

### 3.6 Personal, financial and identifier data

| Category | Severity | Rule |
|---|---|---|
| `EMAIL` | MEDIUM | `\b[A-Za-z0-9._%+-]{1,64}@[A-Za-z0-9.-]{1,253}\.[A-Za-z]{2,24}\b`. Allowlisted domains (not redacted, ASCII case-insensitive): exactly `example.com`, `example.org`, `example.net` (not their subdomains), and any domain ending `.example`, `.test`, `.invalid`, `.localhost`. Allowlisted addresses: `git@github.com`, `git@ssh.dev.azure.com`. `users.noreply.github.com` and company domains are **not** allowlisted. |
| `PHONE_UK` | MEDIUM | `(\+44 ?7[0-9]{3}\|\b07[0-9]{3}) ?[0-9]{3} ?[0-9]{3}\b`; also `\+44 ?[1-3][0-9 ]{8,12}[0-9]`. Allowlist the Ofcom drama ranges (`07700 900000` to `07700 900999`, and `+44 7700 900…`). |
| `UK_SORT_CODE` | MEDIUM | `\b[0-9]{2}-[0-9]{2}-[0-9]{2}\b`, only when the line matches [i] `sort.?code`. |
| `UK_ACCOUNT_NUMBER` | MEDIUM | `\b[0-9]{8}\b`, only when the line matches [i] `account.?(no\|num\|number)`. |
| `IBAN` | MEDIUM | `\b[A-Z]{2}[0-9]{2}( ?[A-Z0-9]{4}){3,7}( ?[A-Z0-9]{1,4})?\b` **and** passes ISO 13616 mod-97. Allowlist the published example `GB82WEST12345698765432`. The greedy pattern can swallow a neighbouring four-character word or group, so the longest part of the match that starts and ends at a space and passes is redacted (fail closed). **Window coverage** (WI-R2, Faramir): every separator-bounded window of the line that the pattern could reach is checked, not only windows inside the first match. After a match, scanning resumes at the next separator after the match start (or after the redacted part, if one passed), and every disjoint passing part of a match is redacted, so `AB12 CDEF GHIJ KLMN <IBAN>` and two IBANs in one match are both caught. |
| `CARD_PAN` | MEDIUM | `\b([0-9][ -]?){12,18}[0-9]\b` **and** passes Luhn **and** first digit is 2 to 6 **and** has 13 to 19 digits. Allowlist published test PANs (exactly `4111111111111111`, `4242424242424242`, `5555555555554444`, `378282246310005` in v1.1.0). As for IBAN, the longest part bounded by a space or `-` that passes is redacted, with the same window coverage: the 19-digit cap otherwise ends the match inside a PAN that follows a digit group (`0001 4929 … 9012 5678`), and the PAN was missed. |
| `NI_NUMBER` | MEDIUM | Case-sensitive `\b[A-CEGHJ-PR-TW-Z][A-CEGHJ-NPR-TW-Z] ?[0-9]{2} ?[0-9]{2} ?[0-9]{2} ?[A-D]\b`; reject prefixes `BG GB NK KN NT TN ZZ`. Allowlist the `QQ` prefix (HMRC example `QQ123456C`). |
| `AZURE_ID` | LOW | GUID `[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}`, only when the line matches [i] `(tenant\|client\|app(lication)?\|subscription\|object\|principal\|directory)[_ -]?id\|instrumentationkey\|azure_(tenant\|client)_id`. Allowlist the all-zero GUID and GUIDs made of one repeated hex digit. |
| `CUSTOM_TERM` | MEDIUM | Case-insensitive literal match against a user-maintained list in `.prtool/denylist.txt` (customer names, tenant names, real customer hostnames). The list itself is sensitive, so it lives in `.prtool/` and is gitignored. Empty by default. Passed in as data (`new Redactor(key, customTerms)`): terms are trimmed, blank terms ignored, a term containing a line break is refused, and no exception quotes a term. Reading the file is the caller's job (WI-07s). WI-R2 (Faramir): the §3.7 value allowlists (placeholder words and shapes, one repeated character, known-public values) do **not** apply to `CUSTOM_TERM`; the user's denylist wins, so a customer called `Example` or `Todo` is redacted. Capacity: at least 10,000 terms of up to 100 characters must construct and match (split the terms over several matchers if one regex exceeds the engine's limits); construction failure throws a `RedactionException` that quotes no term, and callers must not fall back to a redactor without the terms. |
| `PUBLIC_IP` | INFO | IPv4 outside private, loopback, link-local and documentation ranges (`192.0.2.0/24`, `198.51.100.0/24`, `203.0.113.0/24`), not on a line matching [i] `version`, each octet ≤ 255. **Flag only, not redacted** in v1; the §3.7 value allowlists do not apply to a flag. |

Not detected by pattern (manual review and `CUSTOM_TERM` only): personal names, postal addresses, customer company names, real webhook endpoint hostnames, low-entropy bespoke passwords outside an assignment.

Known residuals of v1.1.0 (accepted by Faramir, WI-R2; candidates for a later policy version): an unquoted assignment value with no digit that is identifier-shaped (`DB_PASSWORD=CorrectHorseBatteryStaple`) or contains `;` or `,`; a quoted value containing an escaped quote; `sk-` keys directly after a letter (A13 trade-off for `task-`, `disk-`); a PAN or IBAN directly after a letter or `_` (`card_4…`); 15-character IBANs (the pattern's minimum is 16 characters); lowercase NI numbers; and non-ASCII case folding in `CUSTOM_TERM` (`ß`/`SS`).

### 3.7 Allowlists and exclusions

Allowlisted values are left in place and produce no finding, except where noted.

- **Placeholders**: a value matching
  `^(<[^>]*>|\$\{[^}]*\}|\{\{[^}]*\}\}|#\{[^}]*\}#|%[A-Za-z0-9_]+%|__[A-Za-z0-9_]+__|\$\([^)]*\)|\[\[REDACTED:(<CATEGORY>):[0-9a-f]{8}\]\])$`, where `<CATEGORY>` is the alternation of the closed §2 category set (not `[A-Z0-9_]+`),
  or (case-insensitive) one of `changeme`, `change_me`, `replace_me`, `your-secret-here`, `placeholder`, `redacted`, `dummy`, `fake`, `example`, `todo`, `SAS_KEY_VALUE`, or a value made of one repeated character (`xxxxxxxx`, `********`).
- **Known public emulator values**: the Azurite / Storage Emulator well-known account key, the Cosmos DB emulator well-known key, `UseDevelopmentStorage=true`, `devstoreaccount1`. Store these in source **as SHA-256 hashes of the value, not as literals**, so our own repository does not trip gitleaks, GitHub secret scanning or Aikido. Take the values from Microsoft's documentation when computing the hashes. Recorded as INFO `KNOWN_PUBLIC` in the findings file and not redacted.
- **Lockfile and integrity hashes**: in `packages.lock.json`, `*.nupkg.metadata`, `pnpm-lock.yaml`, `package-lock.json` and `yarn.lock`, and on any line matching `"contentHash"\s*:`, `"integrity"\s*:`, `integrity\s*[:=]` or `sha512-` (case-sensitive), skip `AZURE_STORAGE_KEY` and `HIGH_ENTROPY`. Policy 1.1.0 (WI-R1 A1): the bare word `integrity` (for example a `// integrity` comment) no longer skips them. SHA-512 base64 hashes are exactly the 88-character `==` shape of a storage key. Every other detector still runs on these files.
- **Strong-name public keys**: skip `HIGH_ENTROPY` on lines matching `PublicKey=` (for example `InternalsVisibleTo`).

### 3.8 File-level exclusions (fetch time)

Never stored in a snapshot and never sent: files with extension `.pfx`, `.p12`, `.snk`, `.jks`, `.keystore`, `.key`, `.der`, `.kdbx`, `.ppk`; `.pem` and `.crt` files containing a private-key BEGIN marker; and any file GitHub reports as binary. A `.pem`/`.crt` file whose content is not available counts as containing the marker (fail closed). In a diff, a hunk may show only part of the file, so a `.pem`/`.crt` diff entry is **excluded by default**. It is stored only when every `.pem`/`.crt` path of the entry (both paths of a rename or copy) is affirmatively cleared (`RedactionContext.ClearedPaths` / the `clearedPaths` argument of `ExcludeFiles`), and even then a BEGIN marker anywhere in its hunks (including removed lines and the `@@` context) excludes it. A path may be cleared only from `FileExclusion.Classify(path, isBinary, content) == null` with the file's full content supplied (WI-07s), and the set must use ordinal (case-sensitive) comparison. Extension matching is ASCII case-insensitive. Each is recorded in the manifest `excludedFiles[]` as `{ path, side, reason }` and omitted from `files/base/**` and `files/head/**`.

In the stored `diff.patch` (matches `docs/M0-plan.md` WI-06), an excluded **text** file gets a **line-preserving** replacement:

- Every hunk body line keeps its prefix character (`' '`, `'+'`, `'-'`) and its content becomes `[[REDACTED:EXCLUDED_FILE:<id>]]`, with `id` computed per §2 over the file path. A trailing `\r` is kept.
- `\ No newline at end of file` marker lines are kept unchanged (they carry no content).
- `diff --git`, `index`, mode, rename, `---` and `+++` lines and the `@@ -oS,oC +nS,nC @@` ranges are kept unchanged, so hunk counts, line numbers, HunkRefs and the `dfp1-` fingerprint are identical to the original diff.
- **The hunk-header function context** (the text after the closing `@@`) is replaced by the same placeholder, or dropped. Git fills it from the nearest preceding line that starts with a letter, `_` or `$`, which in a key file is a base64 line of the key itself. It is outside HunkRef and fingerprint input, so this changes neither.
- Binary files are already hunk-less in the diff (`Binary files … differ`); nothing to replace.

Replacing each hunk side with a single line (the earlier draft) is withdrawn: it breaks hunk-header counts, §1.2 line preservation and the diff fingerprint.

### 3.9 Limits

- Line length cap: 8,192 characters. Longer lines are `UNSCANNABLE` (fail closed).
- Per-input cap: 20 MiB. Larger inputs are rejected; the caller must chunk.
- Regex timeout (non-NonBacktracking patterns only): 250 ms. A timeout makes the line `UNSCANNABLE`.

## 4. Algorithm

```
Redact(text, context) -> (RedactedText, IReadOnlyList<RedactionRecord>)
  context = { Kind: DiffText | FileContent | PromptText | LlmResponse | TraceValue | LogText,
              Path?, Side?, PolicyVersion }
  1. Split on '\n' (keep '\r'). For DiffText, classify each line (header / hunk-header / hunk-body).
  2. Run the §3.1 state machine; mark whole lines.
  3. Per line (content after the diff prefix): if length > cap -> UNSCANNABLE.
     Else run §3.2 to §3.6 detectors; apply §3.7 allowlists; collect spans
     {start, end, category, severity, detectorId}.
  4. Merge overlapping or adjacent spans: the merged span takes the highest severity, ties
     broken by detector order. One placeholder per merged span.
  5. Replace spans right to left with the §2 placeholder.
  6. Emit records {path, side, line, startCol, endCol (redacted coordinates), category,
     severity, detectorId, placeholderId}. Never the value.
  7. Rejoin with '\n'. Assert line count unchanged (throw if not; callers fail closed).
```

`RedactedText` carries the text, the records and the policy version, and has no public constructor. Prompt builders concatenate `RedactedText` values through a builder that only accepts `RedactedText` or compile-time constant prompt templates.

Construction rules (the type boundary is only as strong as these; enforced by §8 test 40):

- `RedactedText` lives in `PrTooling.Redaction` and is a `sealed class` with an `internal` constructor. Not a `record` (a `with` expression would copy it with raw text), not a `struct` (`default` would bypass the constructor), no public or `init` setters, no implicit conversion from `string`.
- `InternalsVisibleTo` is granted only to `PrTooling.Redaction.Tests`. No other assembly.
- It is not deserialisable: no `[JsonConstructor]`, no converter, no source-gen contract that can create one. Text read back from cache or debug files is passed through the redactor again (idempotent, §8 test 31) to obtain a `RedactedText`.
- Reflection can bypass any of this; the boundary protects against mistakes, not against hostile code in our own process.

**Policy version.** `RedactionPolicyVersion = "1.1.0"` (1.0.0 was WI-R1; 1.1.0 adds the WI-R2 detectors and the changes listed in the Status line). Bump the minor version for any detector, allowlist or limit change, and the major version for a placeholder-format change. The version goes into the LLM cache key, every egress audit record, the snapshot manifest's scan record and `PrStory.Producer`.

## 5. Enforcement points (where it MUST run)

| # | Point | Input kinds | Rule | Owner |
|---|---|---|---|---|
| E1 | `prtool fetch`, after download, before writing | Diff (from `gh pr diff` or the read-only git fallback), touched files, PR body, commit messages | **Scan only** (detect, record findings, flag the user, §6). Raw snapshot content is stored unredacted under `fixtures/raw/` so anchors stay faithful; it is local, gitignored, owner-only and the content already exists in GitHub. **Exceptions applied before disk**: §3.8 file exclusions (line-preserving in `diff.patch`); commit author and committer emails dropped; only the fields in `docs/security/snapshot-field-allowlist.md` written to snapshot JSON, with email addresses in author-visible text and in commit messages replaced (its rule 5, WI-14 (a)); Bugbot block stripped from the author-visible body; post-review commits written to `eval-only/` (threat model T-EV-2). | Gimli |
| E2 | Before any LLM request | Every prompt part, including the LLM judge's inputs (story text, human reviewer comments; threat model O-4) | **Redact, mandatory, fail closed.** The client API accepts only `RedactedText`. | Galadriel |
| E3 | After any LLM response, before use | Response text | **Redact**, then validate against the schema. A finding in a response is logged as a warning (category and count only): the model either echoed a placeholder's neighbour or produced something secret-shaped. | Galadriel |
| E4 | LLM cache and debug captures (`.prtool/cache/`, `.prtool/debug/`) | Request (already E2) and response (already E3) | Writers accept only `RedactedText`. Debug capture off by default, on per run. | Galadriel |
| E5 | Logs, console, OTel spans, exception messages | Any text derived from snapshot or LLM content | **No content by default.** Where content is unavoidable (for example a parse error quoting a line), pass it through the redactor first. Tokens and keys never reach this point. | All |
| E6 | **[forward]** Debugger trace capture, before persisting | Variable names, types, values | Name and type rules (threat model T-DB-1), then value detectors with `context.Kind = TraceValue`, then the caps in T-DB-2. Fail closed per variable (replace the value with `[[REDACTED:UNSCANNABLE:<id>]]`). | Gimli |
| E7 | **[forward]** Trace or `PrStory` sent for narration | Trace steps, story text | As E2. | Galadriel |
| E8 | Anything leaving the machine other than the LLM (write-ups, issues, exported `PrStory`, any derived file proposed for commit) | Any | Redact, **plus** human review. Committing derived output needs a recorded user decision. | Bilbo, Elrond |

Not a redaction point: the local viewer may show the raw local snapshot to the local user, who already has repository access. Placeholders inside `PrStory` text are shown as visible badges, never expanded.

## 6. On detection in a PR (fetch time)

1. **Flag immediately.** Print one line per CRITICAL or HIGH finding to stderr while fetch runs:
   ```
   SECURITY: possible AZURE_STORAGE_CONNSTR (CRITICAL) in example-org/example-repo#42 src/Foo/appsettings.json head L42 (added) id=3f1a9c0e
   ```
   `added`, `removed` or `context` comes from the diff line prefix; `file-only` means it was found in a touched file outside the hunks. **Removed lines still count**: the value is in git history and needs rotation.
2. Print a summary of MEDIUM, LOW and INFO counts by category.
3. **Record without the value** in `fixtures/raw/<owner>/<repo>/<n>/security-findings.json`:
   ```json
   {
     "schemaVersion": "1",
     "redactionPolicyVersion": "1.1.0",
     "pr": { "owner": "...", "repo": "...", "number": 42, "headSha": "..." },
     "scannedAt": "2026-12-09T12:00:00Z",
     "findings": [
       { "id": "F-0001", "category": "AZURE_STORAGE_CONNSTR", "severity": "CRITICAL",
         "detectorId": "cs.accountkey", "path": "src/Foo/appsettings.json", "side": "head",
         "line": 42, "diffChange": "added", "placeholderId": "3f1a9c0e" }
     ],
     "excludedFiles": [ { "path": "tests/certs/client.pfx", "side": "head", "reason": "key-material-extension" } ],
     "counts": { "AZURE_STORAGE_CONNSTR": 1, "EMAIL": 3 }
   }
   ```
4. **Exit code 10** ("completed with security findings") when any CRITICAL or HIGH finding exists; 0 otherwise. The snapshot is still written, because the redactor protects egress and the user needs the snapshot to finish the experiment.
5. `prtool author` and `prtool eval` re-print a one-line reminder while any CRITICAL finding for that PR exists in the findings file.
6. The tool does not rotate, report or contact anyone. The user raises a real secret through the organisation's normal security incident route. Faramir can help triage.
7. Redaction cannot be switched off by a flag in v1. Changing behaviour means changing the policy and bumping its version.

## 7. Schema accommodations (for Gandalf)

- **Snapshot manifest** (`fixtures/raw/<owner>/<repo>/<n>/manifest.json`, defined in `docs/M0-plan.md` WI-06): `redactionPolicyVersion` used for the scan, `excludedFiles[]`, SHA-256 per stored file, `diffSha256` (local integrity only, never copied into stories), `emailsDropped: true`, `firstReviewAt`, `bodyEditedAfterReview`, and the partition (`author-visible` / `eval-only`) per file.
- **HunkRef and diff binding** are content-blind (`h1-`, `f1-`, `dfp1-`; `docs/schema/README.md` §4). No line-content hash appears in `PrStory` or `ReviewState`.
- **`SecretFinding`** type as in §6 (no value field, ever).
- **`RedactionRecord`** `{ path, side, line, startCol, endCol, category, severity, detectorId, placeholderId }`, attached to `RedactedText`. `startCol` and `endCol` are **engine-internal** (user decision 2026-12-11): the redactor uses them to order replacements, and they are never written to disk, logged, or shown in any API, CLI or UI. Debug captures (E6/WI-09) may persist only the line-level fields `{ path, side, line, category, severity, detectorId, placeholderId }`; `security-findings.json` is line-only (§6).
- **`PrStory.producer.redactionPolicyVersion`** next to `model` and `promptVersion` (required for `retroAuthor` producers in schema v1).
- **Anchors** stay line-based. Any future column-based anchor is defined against redacted text, or must carry which text it refers to.
- **[forward]** `Trace` variable entries carry `redacted: bool`, `redactionCategory?`, `truncated: bool`, `omittedReason?` (`depth`, `size`, `denylisted-type`, `unscannable`).

## 8. Tests (Samwise)

Rules for test data:

- **Never** put a real secret, or a literal that looks exactly like one, in source. Build fake secrets at runtime with a seeded `FakeSecretFactory` (for example `"ghp_" + Random(seed).NextAlnum(36)`), so gitleaks (run in CI and locally, ADR-0001 §8), and later GitHub secret scanning, push protection and Aikido, do not fire on this repository.
- Do not use repeated-character values as fakes: they are allowlisted placeholders (§3.7).
- All test fixtures are synthetic (`fixtures/synthetic/`). No real snapshot content.

**Detector cases (one positive and at least one negative each):**

1. PEM RSA private key across 27 lines in a `+` hunk: all 27 lines become the same placeholder, the line count is unchanged, and each `+` prefix is preserved.
2. PEM key without an END marker before the hunk ends: redacted to the hunk boundary.
3. PEM key embedded as an escaped `\n` single-line JSON string.
4. JWT in a C# string; negative: `eyJ` followed by too-short segments.
5. `ghp_`, `gho_`, `github_pat_` tokens; negative: `ghp_short`.
6. `sk-` and `sk-ant-` keys in JSON and env-file syntax.
7. Storage connection string: `AccountKey` value redacted, `AccountName` and `EndpointSuffix` kept.
8. Bare 88-character `==` storage-key shape in a string; negative: the same shape as `"contentHash"` in `packages.lock.json`, and as `sha512-` in `pnpm-lock.yaml`.
9. SAS URL: only the `sig` value redacted; `sv`, `se`, `sp` kept.
10. Service Bus connection string: `SharedAccessKey` redacted, `SharedAccessKeyName` kept.
11. App Configuration connection string: `Id` and `Secret` redacted; negative: `Id=` on a line that is not a connection string.
12. Cosmos connection string (`AccountEndpoint` + `AccountKey`).
13. SQL connection string with `Password=` and with `Pwd=`.
14. Entra client secret (`…8Q~…` format) in `appsettings.json` and in C#.
15. Azure Functions `?code=` and the `x-functions-key` header.
16. `Authorization: Bearer …`, `Basic …`; negative: `Bearer` followed by a short word.
17. URL credentials `amqp://user:pass@host`: password redacted, user kept.
18. Keyword assignment: `string password = "hunter2"` redacted; `options.ClientSecret = configuration["X"]` not redacted; `public string ClientSecret { get; set; }` not redacted; `"ClientSecret": "${CLIENT_SECRET}"` not redacted (placeholder); `"ClientSecret": "<your-secret>"` not redacted.
19. `.pfx` base64 blob assigned to a `PfxBase64` variable: CRITICAL `CERTIFICATE_BLOB`.
20. Email: a company address redacted; `jane@example.com` and `x@foo.test` kept; `git@github.com` kept; `123+user@users.noreply.github.com` redacted.
21. UK mobile redacted; Ofcom drama number `07700 900123` kept.
22. Sort code only with `sortCode` context; a date `12-05-24` with no context kept.
23. IBAN valid mod-97 redacted; invalid checksum kept; `GB82WEST12345698765432` kept.
24. Card PAN passing Luhn redacted; failing Luhn kept; `4111111111111111` kept.
25. NI number redacted; `QQ123456C` kept; `GB123456A` kept (invalid prefix).
26. Tenant-id GUID with `TenantId` context redacted; a `ProjectGuid` in a `.csproj` kept; the all-zero GUID kept.
27. `CUSTOM_TERM` from a test denylist, case-insensitive.
28. Known-public emulator keys (supplied by the test from its own hashed fixture source) kept and recorded as INFO `KNOWN_PUBLIC`.
29. File exclusion: a `.pfx` (binary) in the diff is not stored and is listed in `excludedFiles[]`. A `.key` or private-key `.pem` text file in the diff: every hunk body line keeps its prefix and becomes `EXCLUDED_FILE`, `\` marker lines are unchanged, the hunk-header function context holds no key text, and the HunkRefs and `dfp1-` fingerprint equal those of the original diff.

**Format and invariant cases (property-based where marked P):**

30. P: for any input, output line count equals input line count, and the `\r\n` versus `\n` endings are preserved per line.
31. P: idempotence: `Redact(Redact(x)) == Redact(x)`.
32. P: diff prefix characters and the `@@` header ranges are unchanged.
33. Same value in the diff and in the head file content, and in two different files, gets the same placeholder id; two different values get different ids; a different installation key changes the ids.
34. Placeholder text matches the grammar in §2 and triggers no detector.
35. Overlapping matches (a JWT inside a keyword assignment, a SAS URL inside a connection string) produce exactly one placeholder with the higher severity.
36. P (fuzz): random and adversarial input (very long lines, nested quantifier bait such as `aaaa…!` repeated, invalid UTF-16) never throws, finishes within the time budget, and over-length lines become `UNSCANNABLE`.
37. Fail closed: a redactor that throws (injected fault) means no HTTP request is sent, and no cache or debug file is written.

**End-to-end canary (the most important test):**

38. A synthetic PR snapshot with one planted fake value per §3 category is run through fetch-scan, prompt build, the LLM client (fake `HttpMessageHandler` capturing raw request bytes), response handling (the fake response echoes some planted values), cache write, debug capture and logging (in-memory logger and OTel exporter). Assert that **no planted value appears in any byte** of: outbound requests, cache files, debug captures, log output, spans, the egress audit file and `security-findings.json`. Assert that findings exist for every planted CRITICAL value, with the right line numbers and `diffChange`.
39. Credential canary (threat model T-CR-1, T-CR-2, T-CR-5):
    - A fake gh token set in the environment (`GH_TOKEN`) appears **nowhere** in our process's outputs: not in any argv prtool builds, outbound LLM requests, logs, spans, exceptions, console output, cache files, debug captures, the egress audit or any file prtool writes. Our process never reads it; `gh` uses its own store.
    - Fake credential headers set in `ANTHROPIC_CUSTOM_HEADERS` appear **only** in the headers of the outbound LLM request captured by the fake handler, and nowhere else: not in logs, spans, exceptions (force a 401, a timeout and a malformed-header parse error), console output, cache files, debug captures, the egress audit, any file prtool writes, or anything under `.squad/`.
    - A redirect from the fake handler to a non-allowlisted host is refused, and the headers are not sent to it.
40. Architecture test: `PrTooling.Authoring` has no reference to eval-only snapshot types or loaders; the LLM client has no public overload that accepts `string` prompt content; `RedactedText` is declared only in `PrTooling.Redaction`, is a sealed non-record class with no public, protected or `init` member that sets its text; `PrTooling.Redaction` grants `InternalsVisibleTo` only to `PrTooling.Redaction.Tests`; `PrTooling.Redaction` references only the BCL.
