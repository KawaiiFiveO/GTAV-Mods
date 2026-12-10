# DriftPhysicsV tests

Unit tests for DriftPhysicsV's code with no game calls, with xUnit on .NET Framework 4.8. Game behavior is tested in game.

## Running

To run the tests, at the workspace root:

```
dotnet test DriftPhysicsV.Tests
```

To see each test's time:

```
dotnet test DriftPhysicsV.Tests --logger "console;verbosity=normal"
```

The first test of each class takes about 350 ms longer, for loading; classes run in parallel.

## Guidelines

### Scope

- New code with no game calls gets tests in the same commit.
- Internal types are reached through `InternalsVisibleTo`. Test methods are public, so their parameters can't be internal types; pass an `int` or `string` and convert it.

### Speed

- A test takes under 100 ms, aside from the first of its class. `MergeIniTests` runs MSBuild once, in about 1 s.
- A simulation runs the shortest game time that shows its property, from the code's own times.
- Cases share a theory, a loop, or one MSBuild run, instead of one process or file each.

### Results

- Each run gives the same result. Randomness the test passes in is `new Random(1)`. Where the code has its own unseeded `Random`, such as `DashMount`, the test checks only what holds for any seed, or sets the randomness's scale to 0.
- Limits come from the code: constants such as `MaxPuffs`, INI ranges, or a formula such as a spring's steady lean. With none, the test checks only that values are finite.
- Tests check rules, not tuned numbers, so a tuning change doesn't break a test.
- A failure in a loop names the time and values:

```
Assert.True(ok, $"{angle} deg at {t} s");
```

### Culture and files

- Code that parses or formats numbers, or names files, is tested under `Culture.Run` with pt-BR or de-DE, which use a decimal comma, and th-TH, which uses the Buddhist calendar.
- Files go in a `TempDir`. Tests use no game folder and no network.

### Names

- One class for each type under test, `<Type>Tests`, in `<Type>Tests.cs`. Shared helpers are in `TestFiles.cs`.
- Method names state the behavior: `LastChangeWins`, `TeleportStartsOver`.
