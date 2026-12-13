// A rule that runs a member type's own set is not asked for a counter-example of its own: that set has its own laws.

using AwesomeAssertions;

namespace Nullean.Entities.CsCheck.Tests;

[Constraints]
internal sealed partial record Sticker(string Text)
{
	public static readonly Constraint<Sticker> Written = Constraints<Sticker>.Always(s => s.Text.Length > 0, "A sticker says something.");
}

[Constraints]
internal sealed partial record Folder(IReadOnlyList<Sticker> Stickers, int Pages)
{
	public static readonly Constraint<Folder> SomePages = Constraints<Folder>.Always(f => f.Pages >= 0, "Pages are not negative.");
}

public class NestedLawsTests
{
#pragma warning disable CS0618 // Laws is the direct way to ask for every rule's counter-example
	[Test]
	public void Laws_passes_a_set_with_nested_rules() =>
		Folder.Constraints.Laws(new Folder([new("a")], 1)).ToString().Should().Contain("stickers").And.Contain("some-pages");
#pragma warning restore CS0618
}
