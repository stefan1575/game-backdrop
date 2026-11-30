# Strict rules

`pwsh -NoProfile -File strict/check.ps1` runs all of it; exit 0 is a pass.

- **Presets.** `Directory.Build.props` turns on every .NET analyzer and every IDE style rule
  (`AnalysisLevel` and `AnalysisLevelStyle` `latest-all`, `EnforceCodeStyleInBuild`). The root
  `.editorconfig` sets the style *preferences* to what the code already does (`var`, braces only
  on multi-line bodies, expression bodies...). It turns some rules off by Stefan's call, each with
  its reason beside it: IDE0058, CA1303 (the app is English only), the library-API rules CA1002,
  CA1003 and CA2227, and IDE0010. Each of those lines is counted as a suppression in the baseline
  like any other.
- **Compiler warnings fail the build** (CS*, nullable included): the `StrictCompilerWarnings`
  target in `Directory.Build.targets` reads each compile's SARIF. Analyzer and style warnings
  don't fail the build; the baseline gates them.
- **IDE0005** (unnecessary `using`) only runs when the compiler processes documentation comments,
  so `check.ps1` builds a second time with `-p:StrictDocs=true` (into `bin/StrictDocs`,
  `obj/StrictDocs`) and takes only IDE0005 from it; that pass's CS1591 and other doc-comment
  warnings aren't gated.
- **Baseline.** `baseline.json` counts today's findings by project and rule, not by file, so
  renaming a file never fails it. (Moving one to another folder can: IDE0130 wants the namespace
  to follow the folder.) `check.ps1` fails, listing project, rule and every file:line of that
  rule in that project, when a count rises above the baseline or a new project/rule appears.
  It fails too when a count drops below the baseline, naming project, rule and both counts:
  slack there would let a new finding of that rule in unseen. So the baseline always equals
  today's findings: run `check.ps1 -Prune` in the change that fixes them, which lowers the
  counts (it never raises one). Counts are taken with
  the .NET SDK on this PC (11.0.100); another SDK can bring other rules.
- **Suppressions** are counted into the same baseline by `Scan` (Roslyn, so strings and comments
  don't count): `#pragma warning disable`, `#nullable disable`, `[SuppressMessage]`,
  `GlobalSuppressions.cs`, null-forgiving `!`, `NoWarn`, `WarningsNotAsErrors`, an
  `.editorconfig`/`.globalconfig` severity of `none`/`silent`/`suggestion`/`default`,
  `generated_code = true`, and a project overriding the strict properties. Today's are counted,
  so they can only go. xUnit's own diagnostic suppressors (public test classes, no
  `ConfigureAwait` in tests) are the tool's, not ours, and aren't counted.
- **Import boundaries.** `GameBackdrop.Core` bans P/Invoke, `Microsoft.Win32` and WinForms
  (`src/GameBackdrop.Core/BannedSymbols.txt`; RS0030 is a build error). Project references only
  point inward, by the table in `Directory.Build.targets`: Core nothing of ours, Windows only
  Core, the app Core and Windows, each test project its own target.
- **Unused code** (IDE0051/52/60, CA1812, CA1823...) is in the presets and baselined the same way.
- Only generated code (`obj/`, `bin/`, `*.g.cs`) is excluded.
