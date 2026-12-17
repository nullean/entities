using System.CommandLine;
using System.Diagnostics.Metrics;
using System.Reactive.Subjects;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Nullean.Entities;
using Nullean.Entities.AotSmoke;
using Nullean.Entities.ComponentModel;
using Nullean.Entities.Diagnostics;
using Nullean.Entities.Extensions.DependencyInjection;
using Nullean.Entities.Reactive;
using Nullean.Entities.SystemCommandLine;

// Exercises the AOT-relevant surface of the core and Reactive packages. Exit code 0 means every check held.

var failures = new List<string>();
var account0 = new Account("A-0", -1m);

void Expect(bool condition, string what)
{
	if (!condition)
	{
		failures.Add(what);
	}
}

// The DI registry and options validation: no reflection, so both survive NativeAOT
var services = new ServiceCollection().AddConstraints<Account>().BuildServiceProvider();
var registry = services.GetRequiredService<IConstraintRegistry>();
Expect(registry.TryValidate(account0, out var registered) && registered.Count == 1, "registry validates a registered type");
Expect(!registry.TryValidate("unregistered", out _), "registry ignores an unregistered type");
var optionsServices = new ServiceCollection()
	.AddOptions<AccountOptions>()
	.Configure(o => o.Balance = -5m)
	.ValidateConstraints(AccountOptions.Rules)
	.Services
	.BuildServiceProvider();
var rejected = false;
try
{
	_ = optionsServices.GetRequiredService<IOptions<AccountOptions>>().Value;
}
catch (OptionsValidationException)
{
	rejected = true;
}
Expect(rejected, "options validation rejects a bad value");

// INotifyDataErrorInfo for a view model: BCL only, so it survives NativeAOT
var balance = 10m;
var formErrors = new ConstraintErrors<Account>(Account.Constraints, () => new Account("A-2", balance));
var errorsChanged = 0;
formErrors.ErrorsChanged += (_, _) => errorsChanged++;
balance = -1m;
formErrors.Validate();
Expect(formErrors.HasErrors && formErrors.Violations.Count == 1 && errorsChanged == 1, "view-model errors report a violation");
balance = 5m;
formErrors.Validate();
Expect(!formErrors.HasErrors && errorsChanged == 2, "view-model errors clear when fixed");
// System.CommandLine: the constraints guard the command's action, and a violation exits 1 naming the option
var balanceOption = new Option<decimal>("--balance");
var cli = new RootCommand { balanceOption };
var cliRan = false;
cli.SetAction(_ => cliRan = true);
cli.ValidateConstraints(r => new AccountOptions { Balance = r.GetValue(balanceOption) }, AccountOptions.Rules);
var cliError = new StringWriter();
var cliCode = cli.Parse(["--balance", "-5"]).Invoke(new InvocationConfiguration { Output = TextWriter.Null, Error = cliError });
Expect(
	cliCode == 1 && !cliRan && cliError.ToString().StartsWith("--balance: must not be negative", StringComparison.Ordinal),
	"a CLI violation names the option"
);
Expect(
	cli.Parse(["--balance", "5"]).Invoke(new InvocationConfiguration { Output = TextWriter.Null, Error = TextWriter.Null }) == 0 && cliRan,
	"a valid CLI command runs"
);

// Generated constraints, Apply and its Result
var account = new Account("A-1", 100m);
Expect(Account.Constraints.Apply(account, a => a.Withdraw(30m)) is Result<Account>.Ok { Value.Balance: 70m }, "withdraw within balance is Ok");
Expect(Account.Constraints.Apply(account, a => a.Withdraw(500m)) is Result<Account>.Fail, "overdraw fails");
Expect(Account.Constraints.Validate(account with { Balance = -1m }).Count == 1, "negative balance is one violation");

// A declared state machine, with Mermaid out and in
var machine = StateMachine.Define<string, string>("Open").Permit("Close", "Open", "Closed").Build();
Expect(machine.TryFire("Open", "Close", out var next) && next == "Closed", "machine fires");
Expect(StateMachine.FromMermaid(machine.ToMermaid()).Permitted("Open").Contains("Close"), "mermaid round trip");

// Temporal rules over a trace
var rules = TemporalRuleSet<string>.From(("NoDoubleOpen", Temporal<string>.Transitions((a, b) => !(a == "open" && b == "open"))));
var at = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
Expect(Trace.Check([new(at, "open"), new(at.AddSeconds(1), "close")], rules).Passed, "good trace passes");
Expect(!Trace.Check([new(at, "open"), new(at.AddSeconds(1), "open")], rules).Passed, "bad trace fails");

// Online monitor on a manual clock
var time = new ManualTimeProvider(at);
using var monitor = new TemporalMonitor<string>(rules, time);
monitor.Observe("open");
monitor.Observe("open");
Expect(monitor.AnyViolated, "online monitor sees the double open");

// Reactive: a constraint set lifted onto a stream
using var subject = new Subject<Account>();
var attached = Account.Constraints.ToReactive().Attach(subject);
subject.OnNext(account with { Balance = -5m });
Expect(attached.Violations.Count > 0, "reactive constraint reports a violation");

// File rules over System.IO.Abstractions types, on the real file system
var fileSystem = new System.IO.Abstractions.FileSystem();
var files = ConstraintSet.From(
	("Exists", Nullean.Entities.FileSystem.Files<FileHolder>.Exist(h => [h.File])),
	("InsideTemp", Nullean.Entities.FileSystem.Files<FileHolder>.StayInside(h => h.Root, h => [h.File]))
);
var temp = fileSystem.DirectoryInfo.New(Path.GetTempPath());
Expect(
	files.Validate(new FileHolder(temp, fileSystem.FileInfo.New(Path.Combine(temp.FullName, "nullean-aot-missing.md")))).Count == 1,
	"a missing file inside the root is one violation"
);
Expect(
	files.Validate(new FileHolder(temp, fileSystem.FileInfo.New("/definitely/elsewhere/x.md"))).Count == 2,
	"a missing file outside the root breaks both rules"
);

// Diagnostics: a rejected change is counted on the Nullean.Entities meter
long rejections = 0;
using (var meterListener = new MeterListener())
{
	meterListener.InstrumentPublished = (instrument, listener) =>
	{
		if (instrument.Meter.Name == ConstraintDiagnostics.MeterName && instrument.Name == ConstraintDiagnostics.RejectionsCounter)
		{
			listener.EnableMeasurementEvents(instrument);
		}
	};
	meterListener.SetMeasurementEventCallback<long>((_, value, _, _) => rejections += value);
	meterListener.Start();
	_ = Account.Constraints.Apply(account, a => a with { Balance = -5m }).ReportTo(new ConstraintDiagnostics(NullLogger.Instance));
}
Expect(rejections == 1, "diagnostics counts one rejection");

// ASP.NET Core result mapping, with a source-generated JSON context that knows only the app's own type
Expect(await HttpResults.Answers(() => HttpResults.Apply(30, 40), 200, "\"age\":40"), "an applied change answers its value");
Expect(await HttpResults.Answers(() => HttpResults.Apply(30, 200), 200, "\"constraintId\":\"age\""), "an applied change answers its notices");
Expect(await HttpResults.Answers(() => HttpResults.Apply(30, -1), 400, "an age is never negative"), "a rejected change answers a validation problem");

// DataAnnotations as generated rules: messages with their placeholders, a resource message, and the attributes the BCL reads by reflection
var bad = new Signup
{
	Name = "",
	Email = "not-an-email",
	Site = "javascript:alert(1)",
	Code = "x",
	Colour = "purple",
	Plan = "Gold",
	EmailAgain = "different",
	Score = 99,
};
var annotated = Signup.Constraints.Validate(bad).ToDictionary(v => v.Member!, v => v.Message);
Expect(annotated.Count == 8, "every annotation is checked");
Expect(annotated["Name"] == "Full name is required.", "a resource message is read with the display name");
Expect(annotated["Score"] == "Score must be between 0 and 10.", "the placeholders are filled");
Expect(
	Signup
		.Constraints
		.Validate(new Signup { Name = "Ada", Email = "a@b.c", Site = "https://example.com", Code = "abc", Colour = "red", Plan = "Pro", EmailAgain = "a@b.c" })
		.Count == 0,
	"a good value passes"
);

if (failures.Count > 0)
{
	Console.Error.WriteLine("AOT smoke failed: " + string.Join("; ", failures));
	return 1;
}
Console.WriteLine("AOT smoke ok");
return 0;
