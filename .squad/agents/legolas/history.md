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
