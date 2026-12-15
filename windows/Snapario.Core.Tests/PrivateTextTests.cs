namespace Snapario.Core.Tests;

public class PrivateTextTests
{
    static readonly string LongToken = string.Concat(Enumerable.Repeat("a1B2", 8));

    /// <summary>The parts that must be found, in order, and what each is.</summary>
    public record PrivateCase(string Text, string[] Hidden, PrivateText.Kinds[]? Kinds = null)
    {
        public override string ToString() => Text;
    }

    static readonly PrivateCase[] PrivateCases =
    [
        // Prevents: an email address, key, card or phone number leaving the PC in a picture.
        new("Signed in as ana.novak@example.com today", ["ana.novak@example.com"], [PrivateText.Kinds.Email]),
        new("export KEY=sk-live-4f9a8b7c6d", ["sk-live-4f9a8b7c6d"], [PrivateText.Kinds.Key]),
        new($"token {LongToken} saved", [LongToken], [PrivateText.Kinds.Key]),
        new("Card 4242 4242 4242 4242 exp 12/29", ["4242 4242 4242 4242"], [PrivateText.Kinds.Card]),
        new("IBAN SI56 1910 0000 0123 438", ["SI56 1910 0000 0123 438"], [PrivateText.Kinds.Account]),
        new("Call +386 41 123 456 after lunch", ["+386 41 123 456"], [PrivateText.Kinds.Phone]),
        new("Card 4242424242424242 on file", ["4242424242424242"], [PrivateText.Kinds.Card]),
        // A misread digit breaks the checksum, but four groups of four is still a card.
        new("Card 4242 4242 4242 4243 exp 12/29", ["4242 4242 4242 4243"], [PrivateText.Kinds.Card]),
        new("Server 203.0.113.42 is down", ["203.0.113.42"], [PrivateText.Kinds.Ip]),
        new("password: hunter2!", ["hunter2!"], [PrivateText.Kinds.Key]),
        new("API_KEY=\"q9w8e7r6\"", ["q9w8e7r6"], [PrivateText.Kinds.Key]),
        new("Bearer eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0In0.dBjftJeZ4CVP", ["eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0In0.dBjftJeZ4CVP"], [PrivateText.Kinds.Key]),
        // Prevents: the user's own name leaving the PC, in any of the forms it takes on screen.
        new("Ana Novak @AnaNovak · 20m", ["Ana Novak", "@AnaNovak"], [PrivateText.Kinds.Name, PrivateText.Kinds.Name]),
        new("NOVAK, Ana wrote to Aná Novak", ["NOVAK, Ana", "Aná Novak"], [PrivateText.Kinds.Name, PrivateText.Kinds.Name]),
        new("/Users/ananovak/Dev/app % git push", ["ananovak"], [PrivateText.Kinds.Name]),
        new("Thanks, Novak. Hi Ana!", ["Novak", "Ana"], [PrivateText.Kinds.Name, PrivateText.Kinds.Name]),
        // Prevents: ordinary text being replaced, which would make the picture wrong.
        new("banana novakia analysis by Anabel and Novakova", []),
        new("Tracking 7300 1284 5591 0027 6 arrived", []),
        new("Listening on 127.0.0.1:3000 and 192.168.1.20, bound to 0.0.0.0", []),
        new("Chrome 131.0.6778.86 on build 10.15.7.300", []),
        new("Password must be 8 characters. Token: expired", []),
        new("The gap under this header is too big", []),
        new("commit 72604cb on macOS 27.2.1, 1200 × 800 px", []),
        new("9 Dec 2026 at 10:59", []),
    ];

    public static TheoryData<int> Indices
    {
        get
        {
            var data = new TheoryData<int>();
            for (var i = 0; i < PrivateCases.Length; i++) data.Add(i);
            return data;
        }
    }

    [Theory(DisplayName = "Private details are found, ordinary text is left alone")]
    [MemberData(nameof(Indices))]
    public void PrivateTextIsFound(int index)
    {
        var example = PrivateCases[index];
        var matches = PrivateText.Matches(example.Text, PrivateText.OwnNamesOf("Ana Novak", "ananovak"));
        Assert.Equal(example.Hidden, matches.Select(m => example.Text[m.Range]));
        Assert.Equal(example.Kinds ?? [], matches.Select(m => m.Kind));
        // Prevents: the stand-in shown in place of a detail leaking part of that detail.
        foreach (var match in matches)
        {
            var original = example.Text[match.Range];
            var standIn = PrivateText.StandInFor(original, match.Kind);
            Assert.NotEqual(original, standIn);
            Assert.DoesNotContain(standIn, c => char.IsNumber(c) && c != '0');
        }
    }

    /// Prevents a name the model returned from being hidden inside a longer word, one person
    /// getting two numbers, and a short name splitting a longer one that contains it.
    [Fact]
    public void PeopleAreNumberedAndFoundAsWholeNames()
    {
        // A person is everything they go by. The third list shares a name with the first.
        string[][] people = [["Eelco Wiersma", "@eelcodotdev"], ["@chetaslua"], ["eelco wiersma", "Eelco"], ["Al"], ["Dana"]];
        const string text = "Chetaslua @chetaslua replied to Eelco Wiersma (@eelcodotdev). Eelco agreed; Eelcoland did not. Also Al and Dana.";
        var found = PrivateText.Mentions(people, text);
        Assert.Equal(["Chetaslua", "@chetaslua", "Eelco Wiersma", "@eelcodotdev", "Eelco", "Dana"], found.Select(f => text[f.Range]));
        Assert.Equal([2, 2, 1, 1, 1, 3], found.Select(f => f.Person));
        Assert.Equal(["Person 2", "@person2", "Person 1", "@person1", "Person 1", "Person 3"],
            found.Select(f => PrivateText.StandInForPerson(f.Person, text[f.Range])));
    }

    public static TheoryData<string, string[]> NameLineCases => new()
    {
        { "Geoffrey", ["Geoffrey"] },
        { "Eelco Wiersma", ["Eelco Wiersma"] },
        { "Chetaslua @chetaslua · 20m", ["Chetaslua", "@chetaslua"] },
        { "@dhaniyaluu", ["@dhaniyaluu"] },
        // A verified badge is often read as a stray letter.
        { "Dhaniyalu O", ["Dhaniyalu"] },
        { "Emilio A. Acosta 3h", ["Emilio A. Acosta"] },
        // The line beside a photo is often what the person did or said, not who they are.
        { "Created transaction #42317", [] },
        { "Sure, sounds good", [] },
        { "Recent activity", [] },
        { "4 hours ago", [] },
        { "Kokoro Lab, LLC", [] },
    };

    /// Prevents a line of ordinary text beside a photo from being taken for a person's name
    /// and replaced all over the picture, and a real name line from being passed over.
    [Theory(DisplayName = "Only a line that reads as a name gives a name")]
    [MemberData(nameof(NameLineCases))]
    public void NameLines(string line, string[] names)
    {
        Assert.Equal(names, PrivateText.LeadingNames(line));
    }
}
