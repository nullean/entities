# Nullean.Entities — contributor and agent conventions

Constraint-checked domain entities: a plain sync core (`Nullean.Entities`), a temporal/stream
layer over `IObservable<T>` (`Nullean.Entities.Reactive`), and a property-test driving layer
(`Nullean.Entities.CsCheck`) that also bundles the CsCheck/Bogus bridge for reproducible fake data.

## Build and test

`mise install` provides the toolchain: the .NET 11 SDK pinned in `global.json`, plus the net10.0 runtime every package
and test project also targets. The everyday tasks have the same names as in every nullean repository:

```sh
mise run build     # clean + compile
mise run test      # build + run the example apps + every test project on every target framework
mise run pack      # build, pack the NuGet packages and validate them
mise run ci        # what CI's build job runs: test, pack and validate every package, then curb check
mise run docs      # build the docs-builder site, apply the landing page, serve it
mise run format    # format the repository with curb
mise run check     # formatting drift (curb) and workflow security checks (zizmor)
mise run clean     # delete build output
mise run release   # show the release draft; `mise run release publish` releases
```

`./build.sh` runs the same targets, and the ones without a task (`aot`, `apps`, and `release`, the rehearsal, which is
not what `mise run release` does):

```sh
./build.sh build   # clean + compile
./build.sh test    # build + run every test project (see Layout for the list)
./build.sh aot     # publish examples/Nullean.Entities.AotSmoke NativeAOT (trim/AOT warnings are errors) and run it
./build.sh apps    # run every console app under examples/Apps (`Paths.Apps`); one that exits non-zero fails the build. `test` depends on it
./build.sh pack    # build + test + pack NuGet packages
./build.sh docs    # build the docs-builder site, apply the landing page, serve it (--noserve to only build, --port <n>)
./build.sh release # pristine checkout check + pack + public API changes: a rehearsal, it publishes nothing (see RELEASING.md)
```

The build script is `build/scripts/Program.fs` ([Runna.Fs](https://www.nuget.org/packages/Runna.Fs), net11.0):
one `Target` DU, and every target body is its commands as Proc.Fs `sh $"…"` lines; values come from `text`/`lines`
inside `shell { }` (`Versions.fs`). Do not call the C# `ProcNet` API from the build. `./build.sh --help` lists the
targets; `-s` runs one without what it `requires`.
Test projects are TUnit and are run with `dotnet run`, one project at a time (`Paths.TestProjects`).

## Releasing

release-drafter keeps a draft release current from the labels of merged pull requests; every pull request carries
exactly one release label (`pr-labels.yml` enforces it). **Publishing the draft** releases: it creates the tag and runs
`ci.yml` on it, and once the build and AOT jobs pass, the `release` job (in the `nuget` environment) pushes the
packages to nuget.org and appends the public API changes to the notes. Pushing a tag on its own does nothing. In 0.x a
`breaking` label bumps the minor version; 1.0 is the maintainer's call. See [RELEASING.md](RELEASING.md), the
[releasing](.claude/skills/releasing/SKILL.md) and [breaking-changes](.claude/skills/breaking-changes/SKILL.md) skills,
and `mise run release` for the current draft.

## Layout

| Path | What |
|---|---|
| `src/Nullean.Entities` | The core: `Constraint<T>`, `ConstraintSet<T>`, `Violation`, `Result<T>`, plus the `Idempotent`/`Monotonic`/`Conserves` constraint shapes and the `TimeProvider`-aware `NotInFuture`/`NotOlderThan`/`Always((x, now) => ...)`. `Apply` returns `Result<T>`; `ApplyDetailed` returns `ApplyOutcome<T>` (Applied/Noop/Failure). A type that constrains itself gets `Type.Constraints`; a companion class gets `Companion.All`. Both also get a generated `Actions` (`EntityActions<T>`: the entity's public methods returning `T` with at most one argument), reachable cross-assembly through `Companion.Instance.Actions` / `T.Actions`. No CsCheck, no System.Reactive dependency — deliberately. Also: `TimeProvider` everywhere it matters plus a public `ManualTimeProvider`; async `ApplyAsync`/`ApplyAllAsync`/`ValidateAsync`; and `Temporal<TEvent>` (pure temporal monitors over timestamped events: `Trace.Check`, `TemporalMonitor`, `MonitorAsync`) with `Verdict`, which moved here from Reactive. Reactive is unchanged and is differential-tested against it. |
| `src/Nullean.Entities.Reactive` | Lifts constraints onto `IObservable<TEvent>` streams: structural (`Never`, `NeverTwice`, `Always`, `Transitions`) and temporal (`After().Then().Within()`, `Eventually<T>` for unbounded liveness) operators, a predicate-based counterpart of each (`Never(isT1,isT2,pair)`, `AfterUntil(...)`, etc. — for event shapes where a case can't satisfy `where T : TEvent`, e.g. C# 11 unions), `MonitoredConstraintSet<TEvent>.AnyViolated`/`.Violations`, plus `ConstraintSet<T>.ToReactive()` to bridge the sync core onto a stream. |
| `src/Nullean.Entities.CsCheck` | `Script<TSut>` + `SampleWith` on a `ManualTimeProvider` over core `Temporal<TEvent>` rules (optionally with `Coverage<TEvent>`, which fails a sample that passed vacuously), the nine named axis tests (`AutoTest<T>` for the state axes, `EventAutoTest<TSut,TEvent>` for absence/temporal/liveness, over an in-memory log or an `IAsyncEnumerable` stream), and `EntitySpec<T>` (`ConstraintSet<T>.Spec(initial, Actions)` → Exhaustive/Sample/Mermaid/Snapshot/Faults/Conform/Commutes/Idempotent over CsCheck's `Spec<S>`), plus `Gen<T>.Valid`/`ShouldSatisfy` and the AutoBogus-driven `ForAll`/`Preserves`/`Probe`/`RejectsInvalid` (`Properties.cs`): drives a SUT under CsCheck (`Gen.Operation<TSut,Unit>` + `SampleModelBased`'s replay/shrink machinery) and checks core temporal rules against the events it recorded — implemented and tested, see below. This package has no System.Reactive dependency (a test guards it); the Rx terminals live in `src/Nullean.Entities.CsCheck.Reactive` — plus `ScriptExtensions.Metamorphic` for confluence testing, `PcgRandom`/`PcgRandomizer`, `HubFaker<T>`, `Gen.Faker<T>()`, `GenAuto.Of<T>()` (an own, lock-free, adversarial-aware structural generator; `GenAutoBogus.Of<T>()` in the optional AutoBogus package is the AutoBogus-backed one) so seeds are reproducible and failures shrink. Also `EntityModels.cs`: other ways to declare a state machine, all producing an `EntitySpec` (declared `StateMachine<,>` via `.Spec()`/`.ConformTo()`, `FromReducer`, `EventSourced` Decide/Evolve with `SampleEvents`, `ForMutable` replay). |
| `src/Nullean.Entities.CsCheck.AutoBogus` | Optional. `GenAutoBogus.Of<T>(configure)`: the AutoBogus-backed generator (plausible data, takes Bogus's global lock). Not the default; see `docs/autobogus-decision.md`. |
| `tests/Nullean.Entities.CsCheck.AutoBogus.Tests` | Determinism, configure-once-per-thread, shrinking and thread-safety of that generator. |
| `tests/Nullean.Entities.Tests` | Sync constraint core tests, including `Idempotent`/`Monotonic`/`Conserves`. |
| `tests/Nullean.Entities.Reactive.Tests` | Reactive operator (typed and predicate-based) + `ToReactive()` bridge + `AnyViolated`/`Violations` tests. |
| `src/Nullean.Entities.CsCheck.Reactive` | Opt-in: `SampleWith(IScheduler …)`, `SampleParallelWith`, `RunWith` over `ReactiveConstraintSet<TEvent>` on an Rx `HistoricalScheduler`. Tested in `tests/Nullean.Entities.CsCheck.Reactive.Tests`. |
| `tests/Nullean.Entities.CsCheck.Tests` | `Script<TSut>`/`SampleWith`/`Metamorphic`, `AutoTest`/`EventAutoTest` and a no-Rx closure guard (`NoReactiveTests`) tests against a small `Counter` SUT, plus determinism tests for the Bogus-backed generators (same seed → same object). |
| `tests/Nullean.Entities.CsCheck.{Xunit,NUnit,MSTest}.Tests` | The `AutoTest` one-liner in xUnit v3, NUnit and MSTest (`CaseNames` + `Case(name)`; `AsDataSource()` is TUnit's). Each is a Microsoft.Testing.Platform executable so `dotnet run` works, and each runs itself again (`tests/Shared/TestFrameworks`) to check it lists one test per axis and that a broken axis fails only its own test. The only place these frameworks are referenced: the libraries depend on none. |
| `docs/spikes/docs-builder` | A spike (not in the solution) that runs these libraries against docs-builder's real `feature/erd-model` domain types: generation, ported rules compared with theirs, NativeAOT, performance. Findings in `AUTOTEST_NOTES.md` section 7. |
| `src/Nullean.Entities.FileSystem` | Constraint shapes for `IFileInfo`/`IDirectoryInfo` (System.IO.Abstractions): `Files<T>.Exist`, `StayInside`, `NotSymlink`, `NoHiddenSegments`, `HaveExtension`. Trim/AOT clean (the smoke app publishes it). |
| `src/Nullean.Entities.CsCheck.FileSystem` | `AutoOptions.UseFileSystem()`: one `MockFileSystem` world per generated value, shared by every file-system member, with missing/empty/symlinked/hidden/outside-the-root/wrong-case files. Needs `AutoOptions.NeedsScope()`/`AutoScope` from the CsCheck package. |
| `src/Nullean.Entities.Extensions.DependencyInjection` | `AddConstraints<T>()` / `ConstraintRegistry` (type-erased `TryValidate(object)`, no reflection), `OptionsBuilder<T>.ValidateConstraints()`, `ViolationErrors`. What the two framework packages below build on. Trim/AOT clean. |
| `src/Nullean.Entities.AspNetCore` | `ValidateWith<T>()` / `ValidateConstraints()` endpoint filters, `ConstraintViolationExceptionHandler` (`AddConstraintProblemDetails()`), `Result<T>`/`ApplyOutcome<T>.ToHttpResult()`, MVC `ConstraintActionFilter`. |
| `src/Nullean.Entities.Argh` | `ArghConstraints.Register<T>()`: registers a constraint set as a Nullean.Argh `ArghValidation` validator, so a violation prints as `Error: --flag: message` + the flag help rows + the usage line, exit 2, for `[AsParameters]` and global/namespace options and `TryParseArgh`. Needs Nullean.Argh 0.28 (`ArghValidation`). |
| `src/Nullean.Entities.SourceGenerators/Annotations.cs` | Part of the `[Constraint]` generator: DataAnnotations (`[Required]`, `[Range]`, `[StringLength]`, `[MaxLength]`, `[MinLength]`, `[Length]`, `[RegularExpression]`, `[EmailAddress]`, `[Url]`, `[Phone]`, `[Base64String]`, `[CreditCard]`, `[FileExtensions]`, `[AllowedValues]`, `[DeniedValues]`, `[Compare]` and `[EnumDataType]`) become generated constraints on every `[Constraints]` type, not opt-in, with the attribute's message (`ErrorMessage` with `{0}` the `[Display(Name)]` and `{1}`/`{2}` filled per attribute; a resource message is read when the message is built, NECG013 when it cannot be read); the checks that are more than a comparison live in core's `AnnotationChecks`, held to the BCL attributes by `AnnotationAttributesTests`; any other validation attribute gets the warning NECG010 (`[ConstraintIgnore]` on the property acknowledges it). Non-nullable reference members that are `required` or get-only auto properties also get a null-only `<Property>Required` rule (`ImplicitRequired = false` on the attribute opts out). `[Constraints(ValidatableObject = true)]` (opt-in) also makes the type implement `IValidatableObject` over its set, skipping the attribute-generated rules; NECG011/NECG012 guard misuse. |
| `src/Nullean.Entities.Diagnostics` | `ConstraintDiagnostics` (`services.AddConstraintDiagnostics()`): `Result<T>`/`ApplyOutcome<T>`/`TemporalMonitor<T>.ReportTo(diagnostics)` and `Report<T>(violations)` write LoggerMessage logs (event ids 4100/4101/4110/4111, evidence only with `IncludeEvidence`), counters `entities.violations`/`entities.rejections` on the meter `Nullean.Entities`, and `Activity.Current` events. Depends only on `Microsoft.Extensions.Logging.Abstractions`; no OpenTelemetry. The monitor hook is core's `TemporalMonitor.VerdictChanged`. Trim/AOT clean (the smoke app publishes it). Tested in `tests/Nullean.Entities.Diagnostics.Tests`. |
| `src/Nullean.Entities.Blazor` | `<ConstraintValidator Constraints="..." />`: an `EditForm` validator (plain C# `ComponentBase`, no Razor SDK) that writes violations into a `ValidationMessageStore` keyed by `Violation.Member` (no member: model-level). Whole model on submit; on a field change, that field's messages are refreshed and stale ones elsewhere removed. Errors only unless `MinimumSeverity`. Depends on `Microsoft.AspNetCore.Components.Forms` 10.0.0; tested with bUnit (`tests/Nullean.Entities.Blazor.Tests`, a Razor SDK test project). |
| `src/Nullean.Entities.ComponentModel` | `ConstraintErrors<T>`: an `INotifyDataErrorInfo` a view model owns and delegates to (constraint set + a projection that builds the domain value from the view model; `Validate()` / `Validate(previous)` diff per property and raise `ErrorsChanged` only for changed ones; no `Member` = entity-level errors; `ConstraintErrorsOptions` for severity and domain-member → property names), and the optional `ConstraintViewModel<T>` base (INPC + INDEI, revalidates in `SetProperty`). BCL only, trim/AOT clean (the smoke app publishes it). Tested against CommunityToolkit.Mvvm and a real Avalonia 12 headless binding (`HeadlessUnitTestSession` driven by hand: there is no TUnit adapter). |
| `src/Nullean.Entities.ReactiveUI` | `viewModel.ValidateConstraints(set, vm => project(vm), options)`: re-validates a constraint set on every `PropertyChanged` of a view model and reports the violations on its ReactiveUI.Validation `ValidationContext` (one shared pass; a property component per `Violation.Member`, so `BindValidation(vm => vm.Email, ...)` works; member-less violations show in `ValidationContext.Text`). Errors only by default (`MinimumSeverity`), `PropertyFor` maps a domain member to a view model property. Not trim/AOT clean: ReactiveUI.Validation's `ValidationContext` and `BindValidation` require unreferenced/dynamic code. Unrelated to `Nullean.Entities.Reactive`. Tested in `tests/Nullean.Entities.ReactiveUI.Tests`. |
| `src/Nullean.Entities.FluentValidation` | Both directions with FluentValidation 12: `set.ToValidator()` / `ConstraintValidator<T>` / `RuleFor(...).SatisfiesConstraints(set)` turn violations into `ValidationFailure`s (`PropertyName` from `Violation.Member` under the rule's property path, `ErrorCode` the rule id, severities mapped, `CustomState` the `Violation`); `Constraints<T>.FromValidator(validator)` (a C# 14 static extension) / `validator.ToConstraintSet()` turn an existing validator into a named constraint for `Probe`/`ShouldSatisfy`. Not AOT clean (FluentValidation compiles expressions and is not annotated). Tested in `tests/Nullean.Entities.FluentValidation.Tests`. |
| `src/Nullean.Entities.EntityFrameworkCore` | `optionsBuilder.UseConstraints(c => c.Add<Order>())`: a `SaveChangesInterceptor` (`ConstraintSaveChangesInterceptor`) that validates Added entities and checks Modified ones from `OriginalValues.ToObject()` to the current entity, sync and async, and throws one `ConstraintViolationException` for every offending entry; warnings go to `EntityConstraints.OnNotices`. Sets match by CLR type and base types. Built on EF Core 11 for net11.0 and the latest EF Core 10.0.x for net10.0 (EF Core 11 targets net11.0 only). Not marked AOT compatible (EF Core NativeAOT is experimental). Tested on SQLite in memory in `tests/Nullean.Entities.EntityFrameworkCore.Tests`. |
| `src/Nullean.Entities.SystemCommandLine` | `command.ValidateConstraints(bind)` (or `(bind, set, members)`): wraps a System.CommandLine 2.0 command's action, binds the options with the user's `Func<ParseResult, T>` and checks the set first; an error prints `--option: message` + the help like a parse error, exit 1, action not run. Wraps the action, not `Command.Validators`, because 2.0 runs command validators before option defaults are filled in. Member to option by kebab-case name/alias, or a `members` map. Trim/AOT clean (in the AOT smoke). |
| `examples/Nullean.Entities.AotSmoke` | Published NativeAOT by `./build.sh aot`: proves the core and Reactive packages are trim/AOT clean (they build with `IsAotCompatible`; the CsCheck packages and the generator do not). |
| `examples/Nullean.Entities.Integration.Examples` | Recipes that need only the shared framework: an ASP.NET Core endpoint filter (`ValidationProblem` keyed by `Violation.Member`) and a Marten-style event-sourced aggregate. EF Core is a package (`src/Nullean.Entities.EntityFrameworkCore`); the MassTransit recipe is in `docs/integration/` only. |
| `examples/Nullean.Entities.Recipes` | Recipes for frameworks with no package here, each a few lines over `IConstraintRegistry` or `T.Constraints`: martinothamar Mediator 3 and Wolverine 6 pipeline behaviours/middleware, a Grpc.AspNetCore server interceptor (INVALID_ARGUMENT + `google.rpc.BadRequest`), a HotChocolate 16 field middleware (GraphQL errors with `member`/`code`). Not packed. Pages: `docs/integration/mediators.md`, `grpc.md`, `graphql.md`. |
| `tests/Nullean.Entities.Recipes.Tests` | Runs each recipe against the real framework in process: Mediator `Send`, a Wolverine host's `InvokeAsync`, gRPC over `TestServer` + `Grpc.Net.Client`, HotChocolate's request executor. |
| `examples/Nullean.Entities.Examples/Docs/DocsPlatform` | The docs-eng-team domain (catalog, documentation set, site, pipeline events) as constraints, a lifecycle machine and temporal rules. See `AUTOTEST_NOTES.md` section 6. |
| `examples/Nullean.Entities.Reactive.Examples` | A ladder from simple to complex: a search box (temporal debounce with `UnlessInterruptedBy`), a retry client (exponential backoff), an order state machine — record-hierarchy events on net10.0 (`OrderStateExamples.cs`) and, on net11.0 only, the identical domain re-expressed with a real C# union and the predicate-based operators (`OrderStateExamplesNet11.cs`, `#if NET11_0_OR_GREATER`) — plus a design sketch (`StateMachineSketch.cs`) comparing four ways to attach constraints to a domain type. |
| `tests/Nullean.Entities.Examples.Tests` | Every example domain is tested with AutoTest one-liners next to its hand-written `Validate_*`/`Channel_*` tests (`Instance.Spec().Enforced().Exhaustive()`, `ForAll`, `Preserves`, `RejectsInvalid`, ...); `AutoTests/AutoTestExamples.cs` is the showcase. `AUTOTEST_NOTES.md` records what did not convert and what the conversion found in the domains. |
| `examples/Apps/*` | Eight console apps (OrderFulfilment, Banking, SupportDesk, EventSourcedCart, Inventory, DataAudit, OrgChart, DocsSiteBuild), each an Exe with a narrated `Program.cs` that exits non-zero when a scenario stops behaving, a service wired through `Microsoft.Extensions.DependencyInjection` (the libraries do not depend on it), and a README of what to copy. `examples/Apps/Shared/Narrator.cs` is linked into each. New app: add the folder, a `ProjectReference` in `tests/Nullean.Entities.Apps.Tests`, the slnx entry and `Paths.Apps`. |
| `tests/Nullean.Entities.Apps.Tests` | Tests the apps' services the way a user would: by example, against the declared machine (`ConformsTo`), by the rules on the state they expose (`SampleState`), as properties, and with `Probe`/`Laws` on generated data. |
| `docs/first-use-review.md` | A review of the library from six points of view (newcomer, DDD expert, DBA, functional programmer, property-test expert, verification student): what each expected, what was built, what is open. |
| `build/scripts` | F# build runner (Runna.Fs, commands in Proc.Fs). |
| `build/keys` | Nullean strong-name key — never regenerate, it breaks strong-naming. |

## Multi-targeting: net10.0 and net11.0

Every `src`/`tests`/`examples` project multi-targets `net10.0;net11.0` (set once in the root
`Directory.Build.props`). `src/Nullean.Entities.SourceGenerators` is the one exception — it stays
pinned to `netstandard2.0` (a Roslyn analyzer runs inside the host compiler process, not the
consuming project's TFM) by clearing the inherited `TargetFrameworks` and setting a single
`TargetFramework` explicitly; clearing it first matters, since a non-empty inherited
`TargetFrameworks` wins over a project-local `TargetFramework` otherwise.

`global.json` pins the .NET 11 SDK (11.0.100) rather than .NET 10, because a newer SDK can always
build older TFMs but the reverse does not hold.

C# 11's discriminated unions (`readonly union Name(Case1, Case2, ...);`) only parse under
`LangVersion=preview` in the .NET 11 SDK pinned in `global.json` (a release candidate) — `LangVersion=latest` resolves to
the stable C# version that ships with it and rejects `union` outright with CS1001. `Directory.Build.props`
sets `LangVersion=preview` conditionally, scoped to `'$(TargetFramework)' == 'net11.0'` only, so
net10.0 stays on `latest` and does not silently pick up other preview syntax never exercised
against it.

**Union case types are not subtypes of the union.** `readonly union OrderStateEventUnion(Placed,
Confirmed, ...)` compiles to a sealed type; `Placed` etc. are ordinary top-level sibling types with
compiler-synthesized pattern-matching support, not classes deriving from the union — confirmed by
hand: `where T : OrderStateEventUnion` is rejected outright with CS0701 ("not a valid constraint"),
so no case type can ever satisfy it either. Every operator in `Constraints<TEvent>` that reads
`where T1 : TEvent` (`Never<T1,T2>`, `NeverTwice<T>`, `Always<T>`, `After<TTrigger>`, `Eventually<T>`)
is therefore unusable against a union — hence the predicate-based counterparts (`Never(isT1,isT2,pair)`,
`NeverTwice(isRelevant,key)`, `Always(isRelevant,predicate)`, `Eventually(scope,from,isTarget)`,
`AfterUntil(isTrigger,isNext,window,isInterrupt)`), which classify via `Func<TEvent,bool>`/pattern
matching instead of a type parameter and work identically whether `TEvent` is a record hierarchy or
a union. `Transitions(Func<TEvent,TEvent,bool>)` already took no type parameter and needed no
change. `OrderStateExamplesNet11.cs` is the worked example: the same domain, spec, and `Script<TSut>`
run as `OrderStateExamples.cs`, expressed with a union and the predicate-based operators, with a
`switch` over all four cases and no discard arm proving compiler-enforced exhaustiveness (delete a
case and rebuild — CS8509, a hard failure under `TreatWarningsAsErrors`).

A union's case list also does not auto-nest its cases the way a record hierarchy's nested records
do — `readonly union Name(Case1, Case2);` names pre-existing sibling types, it does not declare and
nest them, so there is no `Name.Case1`. Group cases in a plain container class instead
(`OrderStateEventCases.Placed`) for the closest equivalent to `OrderStateEvent.Placed` dotted access.

## Non-negotiables

- **`Nullean.Entities` has zero CsCheck/System.Reactive dependency.** Constraints must be
  expressible and checkable without either. The Reactive and CsCheck packages layer on top; they
  never move logic back down into the core.
- **`PcgRandom` must override every virtual `System.Random` method**: `Next()`, `Next(int)`,
  `Next(int,int)`, `NextInt64` ×3, `NextDouble`, `NextSingle`, `NextBytes(byte[])`,
  `NextBytes(Span<byte>)`, and `Sample()`. Missing one breaks reproducibility silently.
- **`FakerGen<T>` uses a `ThreadLocal`** so one `Faker<T>` per thread avoids the global Bogus lock
  during multi-threaded CsCheck runs. Do not change this to a single shared instance.
- **`Size` is derived from draw count and magnitude.** Do not record `DateTime`, `Guid`, or any
  draw that is always the same regardless of value (like a flag). Record only draws that represent
  domain data.
- **`Script<TSut>`, `ScriptExtensions.SampleWith`/`Metamorphic` and, in `Nullean.Entities.CsCheck.Reactive`, `ReactiveScriptExtensions.SampleWith`/`RunWith`/`SampleParallelWith` are implemented and
  tested.** The paragraph below describes the Rx variant;
  the default one drives a `ManualTimeProvider` instead. `Script<TSut>` builds a `Gen.OneOf` over named/generated steps and drives CsCheck's own
  `SampleModelBased` replay/shrink machinery against a fresh SUT (and a fresh `HistoricalScheduler`)
  per generated run; `SampleWith` attaches a `ReactiveConstraintSet<TEvent>` to the resulting event
  stream and uses `MonitoredConstraintSet.AnyViolated` as CsCheck's own `equal` check, so a
  violation *is* a CsCheck failure with a real reproducible seed. `RunWith` is the same thing as an
  `IObservable<EntityEvent>` for a caller that wants the play-by-play (`IterationStarted`,
  `ConstraintResolved`, `SmallerFailure`, `Completed`) instead of an exception. See
  `tests/Nullean.Entities.CsCheck.Tests/ScriptTests.cs` for the full behaviour, including the
  virtual-time semantics: `AdvanceBy` only runs before each step (its own pre-delay), never after
  the last one, so an obligation still pending when a run ends stays `Pending`, not `Violated`.

## Bogus internals relied on

- `Randomizer.localSeed` is `protected`. A subclass can assign it in its constructor.
- `Faker.Random` is a settable property.
- `Faker<T>.FakerHub` is `protected internal`. Access it through `sealed class HubFaker<T> : Faker<T>`.
- Bogus takes a **global lock** on every draw. Multi-threaded CsCheck runs serialise through it —
  document this, do not fight it.
- Use **Soenneker.Utils.AutoBogus** (not the abandoned nickdodd79/AutoBogus). Set
  `autoFaker.Faker.Random = new PcgRandomizer(pcgRandom)` per-generate, not once at construction.

## Spiked and dropped: ASP.NET Core built-in validation resolver

An `IValidatableInfoResolver` (Microsoft.Extensions.Validation) would let `services.AddValidation()` validate registered constraint types with no per-endpoint filter. Not shipped:
on net10.0 the whole surface is flagged evaluation-only (ASP0029, "subject to change or removal"), and net11.0 already changed it (`IValidatableTypeInfo` / `IValidatableParameterInfo` out
parameters replace `IValidatableInfo`, so one source file cannot serve both TFMs). Revisit once it is stable; until then `ValidateWith`/`ValidateConstraints()` cover the minimal-API case.

## Suppressing warnings

**Never add a file-wide `#pragma warning disable`.** Either:

- Move it to a `PropertyGroup`'s `<NoWarn>` in `Directory.Build.props` (or the project's own
  `.csproj`) if it applies to a whole class of files (e.g. `CS1591` — no doc comments yet in
  `src/`), or
- Wrap only the specific lines with a `#pragma warning disable X` / `#pragma warning restore X`
  pair (e.g. `IDE0060` around the no-op stub methods in `Script.cs`, `CA1000` around a static
  member on a generic type in `ReactiveConstraints.cs`).

Always raise it in review rather than deciding unilaterally — a suppression is a decision about
what the build is allowed to stop catching.

## Code Style

Mechanical formatting is fully enforced by `.editorconfig` and [curb](https://curb.nullean.net)
via the MSBuild integration (auto-rewrites on `dotnet build` in Debug mode) and the Husky.Net
pre-commit hook (`dotnet tool run curb -- check .`). To fix manually: `dotnet tool run curb -- format .`.
Never use `--no-verify`.

`examples/` is held to the same `TreatWarningsAsErrors=true` bar as `src/` and `tests/` — example
code is real code.

## Signing

CsCheck is strong-named (public key token `0F2B8F68260A8866`, checked on 4.9.1 and 5.0.1), so a
signed assembly referencing it raises no CS8002.

## Spike questions (answer before 1.0; answers go here)

1. **Shrinking quality.** Measured with `docs/spikes/shrinking` (200 runs per variant; the failing property is "more than 3 lines and a quantity over 50", so the minimum is
   4 lines). How sizes combine decides what "simpler" means, and the same random draws give different results:

   | Size combined as | Shrunk to exactly 4 lines | Shrunk max quantity (median; best 51) | Property calls |
   |---|---|---|---|
   | Chained, `Append` per part (a hand-chained CsCheck generator behaves the same: 200/200, quantity 85) | 200/200 | 84 | 932 |
   | Packed: draw count in the high bits, magnitude below (the Bogus path, `PcgRandom.Size`) | 200/200 | 86 | 696 |
   | Single node, `Add` of every part (what `GenAuto` does per constructor argument and per item) | 181/200, worst 5 lines | 60 | 644 |

   Answer: **chained wins for structure.** A sum lets a bigger structure with small values beat the minimal structure with large values, so it sometimes stops at 5 or 6 lines but gets
   closer on the numbers; ordering the structure first (chained or packed) reaches the minimal structure essentially every time and leaves the values coarse. Fewer items is usually the
   more useful minimal case. **Fixed in `GenAuto`:** sizes are now packed (`AutoSizes`: every collection item counts one in the high bits, leaf magnitudes are added below, clamped to 32 bits
   so a few large numbers cannot spill into the structure). The spike also found that collection counts were `picked * MaxCollection / 4`, so with `MaxCollection = 12` the only counts were
   0, 3, 6, 9 and 12: a failure at 4 or 5 items was unreachable and always shrank to 6 (0/200 reached 4). Each quarter of the distribution is now a range of counts, so every count from 0 to
   `MaxCollection` can occur in Plausible and Mixed data (identical to before at the default 4), and hostile data has every count from 0 to 5 and a wide one. With both changes the same
   generator reaches 4 lines in 100/100 runs of the spike (about 99% over 400; the rest stop one item short). `AutoCountsTests` keeps both true, and `Probe` now reports how large and deep the generated values were (`ProbeReport.Reach`), so a rule that
   is "never violated" because the generator never got that big can be told from a tautology. — Answered and fixed.
2. **Early exit cost.** Measured in the same spike. A candidate that cannot be smaller than the best failure so far is generated in full and then skipped (about 70% of all candidates in a real
   `GenAuto` tree shrink). Stopping as soon as the running size is no longer below `min`: on a value of up to 400 lines, median shrink time 12.6 ms to 0.22 ms (single-node sum) and
   89 ms to 0.15 ms (chained), with the same number of property calls; on a realistic `GenAuto` tree (`Large()`) the whole shrink is about 1.5 ms, so there is nothing to save there.
   Caveat: a skipped candidate that stops early consumes fewer draws, so the search follows a different path afterwards; on the single-node sum it reached the 4-line minimum a little less
   often (144/200 against 159/200), on the chained size the same. **Done, automatically for big values:** a collection that plans at least `AutoOptions.EarlyExitFrom` (default 32) items stops
   drawing them while shrinking once its size cannot beat the bound; a smaller collection is generated exactly as before (tested). On `GenAuto` with `MaxCollection = 400`, a shrink takes
   about 26 ms without it and 1 ms with it, and finds the same minimum as often (396 of 400 runs without it, 398 of 400 with it; the rest stop one item short, which CsCheck's bounded search does anyway). An earlier threshold of "after 64 items drawn" saved only 2.6x, because every skipped
   candidate still drew 64 items first; the planned count is known before anything is drawn. — Answered and done.
3. **Global lock throughput.** Measured (Release, draws/second): AutoBogus-backed `Order` 71k on 1 thread, 120k on 4, 97k on 8;
   the CsCheck-native `GenAuto.Of<Order>()` 617k, 1.84M, 1.61M. Bogus's `Randomizer.Locker` is an `internal static` taken inside every
   draw and cannot be disabled, so a Bogus-backed generator stops scaling at about 2 threads. Answer: `GenAuto.Of<T>` no longer draws
   from Bogus at all (a one-time corpus, picked by index); only user `Faker<T>` rules still take the lock. Details and the case for dropping
   the AutoBogus dependency: `docs/autobogus-decision.md`. — Answered.
4. **Existing fakers.** `faker.ToGen()` on an existing `Faker<T>` needs `FakerHub`, which is `protected internal`. Decision: support only `Gen.Faker<T>(configure)` (a fresh `Faker<T>`
   per call, not adapting an existing instance), which is what shipped. Not supporting `ToGen()` through reflection is settled. — Answered.
5. **Reproducibility.** A test asserts that `CsCheck_Seed` replays to the identical object. Do
   not ship without this. — Done: `tests/Nullean.Entities.CsCheck.Tests/DeterminismTests.cs`.
6. **`Script<TSut>` implementation.** Driving a SUT from a generated action sequence, replaying a
   shrunk seed, and producing `EntityEvent.SmallerFailure` traces are the next things to build in
   `Nullean.Entities.CsCheck`. — Done, see the non-negotiable above and `ScriptTests.cs`.
