using System.Text.Json;
using Deadwax.Core;

namespace Deadwax.Tests;

public class UnboxTests
{
    [Theory]
    [InlineData("2013 - The Studio Albums 1972–1979 (Disc 2 of 6): Desperado", "Desperado")]
    [InlineData("2011 - Original Album Classics (Disc 3 of 5): Soul to Soul", "Soul to Soul")]
    [InlineData("2008 - Led Zeppelin (Disc 2 of 2) Live", "Live")]                       // no colon
    [InlineData("2003 - Music to Crash Your Car To, Vol. 2 (Disc 1 of 4): Dr. Feelgood (1989)", "Dr. Feelgood")]
    [InlineData("2017 - Neil Diamond 50: 50th Anniversary Collection (Disc 2 of 3)", null)]   // no title
    [InlineData("1977 - Rumours", null)]                                                   // not a set disc
    public void SubtitleFromTheFolder(string folder, string? expected) =>
        Assert.Equal(expected, Unbox.Subtitle(folder));

    [Fact]
    public void NormIgnoresCaseAccentsAndPunctuation()
    {
        Assert.Equal(Unbox.Norm("Shout at the Devil"), Unbox.Norm("SHOUT AT THE DEVIL!"));
        Assert.Equal(Unbox.Norm("Mötley Crüe"), Unbox.Norm("Motley Crue"));
        Assert.Equal(Unbox.Norm("Hardwired… to Self‐Destruct"), Unbox.Norm("Hardwired to Self-Destruct"));
    }

    [Theory]
    [InlineData("東京", "東京", true)]
    [InlineData(" 東京", "東京 ", true)]
    [InlineData("東京", "大阪", false)]
    [InlineData("東京", "Tokyo", false)]
    [InlineData("Кино", "КИНО", true)]
    [InlineData("Mötley Crüe", "MOTLEY CRUE!", true)]
    public void TitlesWithNoLatinLettersAreComparedAsWritten(string a, string b, bool same) =>
        Assert.Equal(same, Unbox.SameTitle(a, b));

    [Fact]
    public void AJapaneseTitleDoesNotTakeAnotherAlbumsYear()
    {
        var search = Search("""
            {"id": "osaka", "title": "大阪", "score": 100, "first-release-date": "1972"},
            {"id": "tokyo", "title": "東京", "score": 95, "first-release-date": "1989"}
            """);
        Assert.Equal(("tokyo", "1989"), Unbox.Pick(search, "東京"));
        Assert.Null(Unbox.Pick(search, "京都"));
    }

    // Two bands called Kingdom Come, each with an album of that name (2026-12-26).
    [Fact]
    public void TheBandIsAskedForByItsIdWhenTheTagsHaveIt()
    {
        const string id = "11111111-2222-4333-8444-555555555555";
        Assert.StartsWith($"arid:{id} AND releasegroup:\"Kingdom Come\" AND ", Unbox.Query("Kingdom Come", id, "Kingdom Come"));
        Assert.StartsWith("artist:\"Kingdom Come\" AND ", Unbox.Query("Kingdom Come", null, "Kingdom Come"));
        Assert.StartsWith("artist:\"Kingdom Come\" AND ", Unbox.Query("Kingdom Come", "x OR artist:y", "Kingdom Come"));
        Assert.Contains("releasegroup:\"The Hits\"", Unbox.Query("A", null, "The \"Hits\""));
    }

    [Fact]
    public async Task ABusyMusicBrainzIsAskedAgainAndAnAnswerIsNot()
    {
        TimeSpan[] pauses = [TimeSpan.Zero, TimeSpan.Zero];
        var busy = new Unbox.Decision(null, "MusicBrainz could not be asked (503)", Unasked: true);
        var plan = new Unbox.Decision(new Unbox.Plan("A", "T", "1988", "id", "/x"), null);
        var asked = 0;
        var said = new List<string>();
        Assert.Same(plan, await Unbox.AskUntilAnsweredAsync(() => Task.FromResult(++asked < 3 ? busy : plan), pauses, said.Add));
        Assert.Equal((3, 2), (asked, said.Count));

        asked = 0;
        Assert.Same(busy, await Unbox.AskUntilAnsweredAsync(() => { asked++; return Task.FromResult(busy); }, pauses, said.Add));
        Assert.Equal(3, asked);

        asked = 0;
        var no = new Unbox.Decision(null, "does not resolve");
        Assert.Same(no, await Unbox.AskUntilAnsweredAsync(() => { asked++; return Task.FromResult(no); }, pauses, said.Add));
        Assert.Equal(1, asked);
    }

    private static JsonElement Search(string groups) => JsonDocument.Parse($$"""{"release-groups": [{{groups}}]}""").RootElement;

    // 2026-09-21: taking the first hit filed Eagles under a 1996 live album.
    [Fact]
    public void AStudioAlbumBeatsALiveOneAndTheEarliestWins()
    {
        var search = Search("""
            {"id": "live-1996", "title": "Eagles", "score": 100, "first-release-date": "1996", "secondary-types": ["Live"]},
            {"id": "studio-1972", "title": "Eagles", "score": 95, "first-release-date": "1972-06-01"},
            {"id": "studio-2003", "title": "Eagles", "score": 95, "first-release-date": "2003"}
            """);
        Assert.Equal(("studio-1972", "1972"), Unbox.Pick(search, "Eagles"));
    }

    [Fact]
    public void ALiveAlbumWinsWhenItIsTheOnlyMatch()
    {
        var search = Search("""{"id": "reo", "title": "Live: You Get What You Play For", "score": 100, "first-release-date": "1977", "secondary-types": ["Live"]}""");
        Assert.Equal(("reo", "1977"), Unbox.Pick(search, "Live: You Get What You Play For"));
    }

    /// A Windows folder says "Live_ You Get What You Play For" (FileNames.Safe):
    /// it still resolves, and the title to tag with is MusicBrainz's.
    [Fact]
    public void AWindowsFolderTitleResolvesAndTakesMusicBrainzSpelling()
    {
        var search = Search("""{"id": "reo", "title": "Live: You Get What You Play For", "score": 100, "first-release-date": "1977", "secondary-types": ["Live"]}""");
        Assert.Equal(("reo", "1977"), Unbox.Pick(search, "Live_ You Get What You Play For"));
        Assert.Equal("Live: You Get What You Play For", Unbox.TitleOf(search, "reo"));
    }

    [Fact]
    public void CompilationsOtherTitlesLowScoresAndNoDateAreRefused()
    {
        var search = Search("""
            {"id": "comp", "title": "Dawn to Dusk", "score": 100, "first-release-date": "1995", "secondary-types": ["Compilation"]},
            {"id": "other", "title": "Dawn to Dusk (Remastered)", "score": 98, "first-release-date": "1995"},
            {"id": "low", "title": "Dawn to Dusk", "score": 60, "first-release-date": "1995"},
            {"id": "nodate", "title": "Dawn to Dusk", "score": 100}
            """);
        Assert.Null(Unbox.Pick(search, "Dawn to Dusk"));
    }
}
