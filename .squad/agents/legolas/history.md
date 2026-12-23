# Legolas — History

## Core Context

- **Role:** Full-Stack Developer
- **Joined:** 2026-12-09

## Learnings

<!-- Append new learnings below -->

### 2026-12-09: M0 WI-01 revision, Elrond W1-R1 (successor to Gimli, who is locked out)
- `prtool` is real: PrTooling.Cli sets `<AssemblyName>prtool</AssemblyName>`. RootNamespace, project name and telemetry source name stay `PrTooling.Cli`. Removed the inert ToolCommandName instead of making Cli packable: IsPackable=false is a repo-wide supply-chain choice, and M0 has no packaging decision.
- Architecture.Tests key rules by project name. RepoLayout.AssemblyName(project) reads the csproj, and LoadedAssemblies maps metadata names back to projects (ProjectForAssembly). AssemblyNameTests checks every built dll's definition name against the mapping, so a props-level rename fails closed (shown by a mutation: Llm renamed in a props file gives 5 failures). Only Cli may rename.
- Gotcha: AssemblyName set in Directory.Build.targets does NOT rename the dll (TargetName is already fixed); only deps.json changes. Use a props file to test a real rename.
- Gotcha: the committed lock files had a stale `prtooling.github -> PrTooling.Llm` dependency, left over from a mutation demonstration. Locked restore did not flag it. Regenerating the test lock files for the rename dropped it.
- PrtoolExecutableTests (Cli.Tests) runs src/PrTooling.Cli/bin/<cfg>/<tfm>/prtool --version through ArgumentList, with no shell, and expects `^0\.1\.0\+[0-9a-f]{40}$`. It sets DOTNET_ROOT from the running runtime when unset.
- Follow-up: `dotnet restore src/PrTooling.Cli --force-evaluate` removed the same stale GitHub->Llm entry from src/PrTooling.Cli/packages.lock.json. A scan of all 14 lock files found no other drift. New guard: RepositoryRules/LockFileProjectGraphTests compares each lock file's Project entries with the transitive project references, and each entry's project dependencies with its csproj ProjectReferences (keys are package ids, mapped case-insensitively through RepoLayout.AssemblyName). It has a self-test; the stale-line mutation fails 2 tests.

### 2026-12-10: M0 WI-03 core types (branch m0/wi-03-core-types, commit 75c91f0)
- Final outcome: PrStory and ReviewState records, a strict source-generated STJ context, the PrToolJson canonical reader and writer with INV-VER-1 checked first, PrLink/CommentLink/GroupLink, LinkExtractor and IntervalSet, in src/PrTooling.Core. 259 Core tests, including CsCheck properties. The full gate is green.
- Gotcha: STJ RespectNullableAnnotations does not cover collection elements, so `[null]` reaches a non-nullable list. Guard it in IJsonOnDeserialized.
- Gotcha: JsonStringEnumConverter accepts integers and case variants. Use explicit-table converters to match schema enums exactly.
- Gotcha: UnsafeRelaxedJsonEscaping still writes non-BMP characters as surrogate escapes. It is deterministic, so I pinned it in the tests.
- Gotcha: a literal U+2028 written into a C# file breaks the string constant. Always write it as an escape.
- Gotcha: CsCheck 5 has Gen.OneOf(params T[]) for constants. There is no OneOfConst.
- SchemaConformanceTests compares each record's JsonTypeInfo property order and required set with the schema files. Use it as a guard whenever the schema changes.

### 2026-12-10: M0 WI-02 revision, Elrond W2-R1/W2-R2 (successor to Gimli, who is locked out)
- Final outcome: commit 429c68b on m0/wi-02-diff-parser. DiffParser.IsValidPath now counts code points (skip low surrogates, same as RepoPath.IsValid). New DiffPathRuleTests (15 cases) cover the length bound in ASCII, astral and mixed form, a leading '/', TAB/LF/SOH/0x1F/DEL in a quoted path, and 0x20 accepted. Gate green: 307 total, 292 passed, 15 skipped.
- Learning: JSON Schema maxLength counts code points. C# string.Length counts UTF-16 units. Any length rule that mirrors a schema needs a test with astral characters at the boundary, or the two rules drift apart without any test failing.
- Learning: in a mutation pass, `if (false)` fails the build under -warnaserror (CS0162 unreachable code), and a grep for test results then prints nothing. Use a mutation that compiles (`codePoints < 0`), and check that each mutation run actually produced test output.
- Each clause needs its own boundary test. Without the 0x20 test, `c <= 0x20` was caught only by fixture tests, and those break for unrelated reasons.

### 2026-12-10: M0 WI-05 revision, Faramir B1 + Elrond W5-R1/R2/R3/A6 (successor to Gimli, who is locked out)
- Final outcome: on m0/wi-05-gh-config. SecureConfigFile.RealPath reads the open file's path from the handle (macOS fcntl F_GETPATH, Linux /proc/self/fd readlink, Windows GetFinalPathNameByHandleW) and runs the fixtures/.prtool refusal on it. It fails closed when the path cannot be read, and that path is the one returned and printed. New tests: RealPathTests (folded ﬁxtures/fixtureſ via --config and via a link target, a pipe handle, a link named fixtures/.prtool to a safe dir, the Windows 8.3 case), pid-based kill tests, and single-rule redactor inputs. Every required mutant was killed.
- Gotcha: fcntl is variadic. On Apple arm64, variadic arguments go on the stack, so a plain 3-argument DllImport passes the buffer in x2, where fcntl never reads it. Declare six nint padding arguments (x2-x7) so the buffer lands in the first stack slot. x64 passes it in a register as normal. Any variadic libc call (fcntl, ioctl, open with a mode) needs this on macOS arm64.
- Learning: a string check on a path is not a check on the file when the filesystem folds names (APFS folds Unicode and case; Windows has 8.3 names). Run the check on the path the kernel reports for the open handle.
- Learning: to test that a process is killed, send the sleeper's stdout/stderr to /dev/null and use a sleep far longer than the test waits. Otherwise a survivor holds the pipe, the runner waits for it to exit, and "the process is gone" passes for the wrong reason. Wrap the run in WaitAsync with a bound.
- Learning: the Linux container run via `su` has umask 0002. ConfigTestTree's intermediate directories then become group-writable, and the parent-directory check refuses them. This is an environment artefact, not a regression. Use umask 022 to match CI.
