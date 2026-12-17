---
navigation_title: DataAnnotations
description: The attributes already on your model become named constraints, and generated test data attacks the boundary of each one.
---

# DataAnnotations

No extra package. DataAnnotations are read in two places:

- **The source generator** in `Nullean.Entities` turns them into constraints, so an annotated model is already a set you can `Validate`, `Apply` and test.
- **`GenAuto`** in `Nullean.Entities.CsCheck` reads the same attributes, so generated data lands on each rule's boundary: the smallest and largest valid value, and the one just outside.

Together, an annotated type gets its rules and the test data that probes them with no hand-written generator.

## An annotated record is a constraint set

A type with `[Constraints]` (or `[Constraint]` members) gets one generated constraint for each of `[Required]`, `[Range]`, `[StringLength]`, `[MaxLength]`, `[MinLength]`, `[Length]`, `[RegularExpression]`, `[EmailAddress]`, `[Url]`, `[Phone]`, `[Base64String]`, `[CreditCard]`, `[FileExtensions]`, `[AllowedValues]`, `[DeniedValues]`, `[Compare]` and `[EnumDataType]`
on its properties or primary-constructor parameters, with no opt-in and no declared constraint needed:

```csharp
using System.ComponentModel.DataAnnotations;
using Nullean.Entities;

[Constraints]
public sealed partial record SignUp([Required] string Name, [Range(18, 120)] int Age, [RegularExpression("^[A-Z]{3}-[0-9]{3}$")] string Reference);

foreach (var v in SignUp.Constraints.Validate(new SignUp("Ada", 12, "ABC-123")))
	Console.WriteLine($"{v.ConstraintId} [{v.Member}]: {v.Message}");
```

```text
age-range [Age]: The field Age must be between 18 and 120.
```

Rules are named the kebab-case of `<Property><Attribute>`: `name-required`, `age-range`, `reference-pattern`. If that collides with a constraint you declared, yours keeps the name and the
annotation's gets an `Annotation` suffix. The generated code is plain C#, with no `Validator` call and no reflection, so it is trim and AOT safe. Hand-written `Constraint<T>` fields on
the same type join the same set.

A companion class picks the annotations up too, even with no rule of its own: `[Constraints<Order>] public static partial class OrderRules;` generates `OrderRules.All` from the
annotations on `Order`, plus any `Constraint<Order>` field you add.

## What each attribute means

Each attribute means what DataAnnotations says it means:

- `null` passes every attribute except `[Required]`; null is `[Required]`'s business alone.
- An explicit `[Required]` also rejects an empty or blank string.
- An empty string passes `[RegularExpression]`, and a pattern must match the **whole** string.
- `[ConstraintIgnore]` on a property leaves its annotations out.
- Any other validation attribute (a custom `ValidationAttribute`) is reported as the warning `NECG010`, not skipped silently, so it shows in `dotnet build` and in CI. Write it as a `Constraint<T>`, or mark the
  property `[ConstraintIgnore]` to say that it is on purpose. A hand-written `IValidatableObject.Validate` is not read either.

The attributes added to the six originals mean what the BCL attribute means, and a test holds each to the attribute over a corpus of values (`tests/Nullean.Entities.Tests/AnnotationAttributesTests.cs`):

| Attribute | Passes |
|---|---|
| `[EmailAddress]` | One `@`, neither first nor last: `a@b.c`, not `not-an-email`, `a@` or `@b.c`. |
| `[Url]` | Starts with `http://`, `https://` or `ftp://`: not `javascript:alert(1)`. |
| `[Phone]` | Digits with spaces and `-.()`, an optional `+` and an optional extension. |
| `[Base64String]`, `[CreditCard]`, `[FileExtensions]` | A Base64 encoding, a number that passes the Luhn check, a file name with one of the extensions (`png,jpg,jpeg,gif` unless given). |
| `[Length(min, max)]` | A string's length or a collection's `Count`. The BCL attribute reads `Count` by reflection; the generated rule reads it where the type declares it. |
| `[AllowedValues]`, `[DeniedValues]` | Equal to one of the values, as `object.Equals` sees it: an `int` is not a `long`, and `null` passes only when it is listed. |
| `[Compare(nameof(Other))]` | Equal to the other property. Unlike the rest, `null` does not pass it. |
| `[EnumDataType(typeof(E))]` | A string that names a member of `E`, a number it defines, or a value of `E`. |

Declaring `[Length]` or `[Compare]` in a project that is `IsAotCompatible` raises the trim warning `IL2026` at the attribute, because the BCL marks their constructors `RequiresUnreferencedCode`. Nothing
calls them: the generated rule reads the length and the other property as plain C#. Suppress `IL2026` on that type (`examples/Nullean.Entities.AotSmoke/Annotated.cs` does, and is published NativeAOT).

### Messages

The message is the attribute's, so a model that already has `ErrorMessage` text keeps it:

- `{0}` is the **display name**: `[Display(Name = "Full name")]`, else the property name. The default messages use it too (`The Full name field is required.`).
- `{1}` and `{2}` are what the attribute says, as in DataAnnotations: `[Range]` the minimum and maximum; `[StringLength]` the maximum and minimum; `[MinLength]`, `[MaxLength]` the length; `[Length]` the
  minimum and maximum; `[RegularExpression]` the pattern; `[Compare]` the other property's display name; `[FileExtensions]` the extensions. `{{` and `}}` are braces. A placeholder with no value stays as written.
- **A resource message** (`ErrorMessageResourceType` with `ErrorMessageResourceName`, or `[Display(ResourceType = ..., Name = ...)]`) is read from the static string property when the message is built, so it
  follows the culture of the thread that validates, not the one the build ran with. The property has to be public, or internal in the assembly that holds the type (a resource designer's default).
  When the generator cannot read it (no such property, only one of the two set, both `ErrorMessage` and a resource set) the warning `NECG013` says why and the attribute's default text is used.
  Reading a plain static property needs no reflection (the AOT smoke publishes a resource-backed message NativeAOT and runs it). What the property does to find its text, such as a `ResourceManager` looking for a satellite assembly, is the resource class's business and is not covered by that smoke test.

### Members that must be set

A non-nullable reference property that has to be set also gets a null-only rule `<property>-required`, when it is declared `required` or is a get-only auto property (only a constructor can
set it). A value type, a `Nullable<T>` and a `T?` reference get none. An explicit `[Required]` replaces the implicit rule.

These rules are **prerequisites**: when one is violated, the other rules are skipped, because they were written for a value that has the member and would throw reading it. The members that
must be set on a nested object, on the items of a list or on the values of a dictionary get a rule too, named after the path (`owner-address-city-required`), up to three levels deep.

Positional record parameters are init properties, not get-only, so they get no implicit rule: annotate them with `[Required]`. Turn the implicit rules off with
`[Constraints(ImplicitRequired = false)]` (or on `[Constraints<T>]`).

## Generated data respects them, and attacks them

`GenAuto.Of<T>()` reads the same attributes on the members it builds:

| Mode | What an annotated member gets |
|---|---|
| `Plausible` | Values that satisfy the attribute: a value the attribute forbids is coerced into range. |
| `Mixed` (default) | Plausible values, with the boundary of each rule among the edge values. |
| `Adversarial` | The boundary values at a high rate. |

The boundary is the smallest and largest valid value and the one just outside: `[Range(18, 120)]` gives 17, 18, 120 and 121; `[StringLength(10, MinimumLength = 3)]` gives strings of
length 2, 3, 10 and 11. That is where an off-by-one lives, in the rule or in the code beside it.

For the attributes that are not a number or a length, plausible data is a value the rule accepts (`user@example.com`, `https://example.com`, `555-0100`, a Base64 string, a Luhn-valid card number, a
name with an allowed extension, one of the `[AllowedValues]`, a member of the enum), and the values just outside are the near misses: no `@`, a leading `@`, a `javascript:` URL, a one-character `[Length]`
value, a denied value, a name that is not in the enum. A `[Compare]` member takes the other member's value, always in `Plausible` and most of the time otherwise.

On a record, an attribute counts whether it is written on the parameter (`[Range(18, 120)] int Age`) or on the property (`[property: Range(18, 120)] int Age`).

## Together: the annotations are tested with no generator

Because the rules and the data come from the same attributes, the test needs nothing else:

```csharp
SignUp.Constraints.Probe().NeverViolated.Should().BeEmpty();   // generated data breaks every annotation
```

`Probe` reports a rule the generated data never broke; for annotations that list is empty, because the boundary values break each one. [`AutoTest.For<SignUp>()`](../getting-started/index.md)
runs the nine axes over the same rules and data. The examples on this page are tested in `tests/Nullean.Entities.CsCheck.Tests/DataAnnotationsPageTests.cs`.

## Constraints inside DataAnnotations validation

The other direction: make whatever already runs DataAnnotations validation run the constraints too. `[Constraints(ValidatableObject = true)]` makes the type implement
`IValidatableObject`, so `Validator.TryValidateObject(..., validateAllProperties: true)`, minimal API `builder.Services.AddValidation()` (Microsoft.Extensions.Validation, .NET 10),
MVC model binding, Blazor's `DataAnnotationsValidator` and Options `ValidateDataAnnotations()` report the hand-written rules next to the attributes, with no package beyond `Nullean.Entities`:

```csharp
using System.ComponentModel.DataAnnotations;
using Nullean.Entities;

[Constraints(ValidatableObject = true)]
public sealed partial class Booking
{
	[Required] public string? Guest { get; set; }
	[Range(1, 10)] public int Nights { get; set; }
	public DateOnly From { get; set; }
	public DateOnly To { get; set; }

	public static readonly Constraint<Booking> EndsAfterItStarts =
		Constraints<Booking>.Always(b => b, b => b.To > b.From, "To must be after From", member: "To");
}

builder.Services.AddValidation();
app.MapPost("/bookings", (Booking b) => TypedResults.Ok());
```

```text
POST /bookings {"guest":"Ada","nights":2,"from":"2026-01-02","to":"2026-01-01"}
HTTP/1.1 400 Bad Request

{"title":"One or more validation errors occurred.","errors":{"To":["To must be after From"]}}
```

What the generated `Validate` reports:

- Every **error** of `Booking.Constraints.Validate(this)`, as a `ValidationResult` keyed by `Violation.Member` (no member names when the rule has no member). Warnings and hints are
  not validation failures and are left out.
- **Not** the rules generated from the attributes (`guest-required`, `nights-range`): the attributes are validated by the same caller, and reporting them again would show each of
  those errors twice.
- **The implicit `<property>-required` rules are reported.** They come from `required` and get-only members, not from an attribute, so nothing else reports them. Like everywhere else
  they are prerequisites: while one is broken, the other rules wait.
- The clock for time-aware rules is the `TimeProvider` registered with the caller's services (`ValidationContext.GetService`), or the system clock.

**The attributes go first.** `Validator.TryValidateObject`, `AddValidation()`, MVC and Options all call `IValidatableObject.Validate` only once every attribute on the object passes
(checked by running each on .NET 10). A request that breaks `[Range]` and `EndsAfterItStarts` gets the range error; the constraint error comes once the range is fixed. Each error is
reported once, never twice.

**List the interface when the type has no attribute.** `AddValidation()` finds the types to validate with its own source generator, which cannot see code another generator adds. A type
with at least one validation attribute is found anyway; a type with none is skipped silently and its constraints never run. Write the interface on the declaration and the generator
supplies the method:

```csharp
[Constraints(ValidatableObject = true)]
public sealed partial class Transfer : IValidatableObject
{
	public decimal Amount { get; set; }
	public static readonly Constraint<Transfer> Positive = Constraints<Transfer>.Always(t => t.Amount, a => a > 0, "Amount must be positive");
}
```

The option is off by default. It needs a type that constrains itself (a companion class is the error `NECG012`), and a type that already has its own `Validate` (or inherits one) is the
error `NECG011`: call `T.Constraints.Validate(this)` from that method instead. The generated method is plain C#, no reflection. These examples are tested in
`tests/Nullean.Entities.AspNetCore.Tests/ValidatableObjectEndpointTests.cs` (behind `AddValidation()`) and `tests/Nullean.Entities.Tests/ValidatableObjectTests.cs` (`Validator.TryValidateObject`).
For when to use this or the `Nullean.Entities.AspNetCore` filters, see [ASP.NET Core](aspnetcore.md#addvalidation-or-these-filters).

## Where DataAnnotations stop

Annotations cover one property at one moment. A cross-field rule (`End` after `Start`), a rule over a collection (unique ids), a rule about a change (a version never goes back) or about
time (a deadline) is a `Constraint<T>` or a temporal rule, declared next to the annotations in the same set. See [Why not FluentValidation and DataAnnotations](../why-not/index.md).
