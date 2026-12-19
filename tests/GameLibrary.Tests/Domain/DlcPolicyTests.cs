using GameLibrary.Domain;

namespace GameLibrary.Tests.Domain;

public sealed class DlcPolicyTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 0, 0, 0, TimeSpan.Zero);

    private static DlcItem Item(string name, string blurb = "", int? price = 1999, bool soundtrack = false, bool free = false, DateTimeOffset? released = null, bool installed = false, string id = "1")
        => new(id, name, blurb, soundtrack, price, released ?? Now.AddYears(-1), free, installed);

    [Theory]
    [InlineData("Harbour: Original Soundtrack", "", DlcKind.Cosmetic)]
    [InlineData("Harbour - Plague Supporter Pack", "A weapon skin and a pet.", DlcKind.Cosmetic)]
    [InlineData("Harbour: Rick The Cube Species Portrait", "", DlcKind.Cosmetic)]
    [InlineData("Harbour: Distant Stars Story Pack", "", DlcKind.Gameplay)]
    [InlineData("Harbour: Rise and Fall", "The Rise and Fall expansion brings new choices.", DlcKind.Gameplay)]
    [InlineData("Harbour: Babylon Pack", "Adds things.", DlcKind.Unsure)]
    public void Only_plain_words_decide_what_a_piece_of_DLC_is(string name, string blurb, DlcKind kind)
        => Assert.Equal(kind, DlcPolicy.Classify(Item(name, blurb)).Kind);

    [Fact]
    public void Music_is_cosmetic_whatever_it_is_called()
        => Assert.Equal(DlcKind.Cosmetic, DlcPolicy.Classify(Item("Harbour: Expansion Themes", soundtrack: true)).Kind);

    [Fact]
    public void Only_released_gameplay_sold_at_a_price_and_refused_is_counted()
    {
        var listing = new DlcListing("10", Now,
        [
            Item("A Story Pack", price: 1000, id: "counted"),
            Item("B Story Pack", price: 500, id: "owned"),
            Item("C Story Pack", price: 500, id: "unanswered"),
            Item("D Story Pack", price: 500, id: "unreleased", released: Now.AddDays(30)),
            Item("E Story Pack", price: null, id: "gone"),
            Item("F Story Pack", price: 500, id: "free", free: true),
            Item("Expansion Pass", price: 4000, id: "pass"),
            Item("G Babylon Pack", price: 500, id: "unsure"),
            Item("H Soundtrack", price: 500, id: "music"),
        ]);
        var choices = listing.Items.Where(item => item.Id != "unanswered")
            .ToDictionary(item => item.Id, item => new DlcChoice(item.Id, item.Id == "owned", item.Id == "pass" ? DlcKind.Gameplay : null));

        var report = DlcPolicy.Report(listing, choices, Now);

        Assert.Equal((1, 1000), (report.MissingGameplay, report.MissingCents));
        Assert.Equal(1, report.Unanswered);
    }

    [Fact]
    public void Installed_files_prove_ownership_until_the_person_says_otherwise()
    {
        var listing = new DlcListing("10", Now, [Item("A Story Pack", installed: true)]);

        Assert.True(DlcPolicy.Report(listing, new Dictionary<string, DlcChoice>(), Now).Lines[0].Owned);
        Assert.False(DlcPolicy.Report(listing, new Dictionary<string, DlcChoice> { ["1"] = new("1", false, null) }, Now).Lines[0].Owned);
    }
}
