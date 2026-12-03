using FixFinder.Core.Fingerprinting;
using FixFinder.Core.Parsing;
using FixFinder.Core.Ranking;
using FixFinder.Core.Sources;

namespace FixFinder.Tests;

/// <summary>
/// The official documentation as a place to look for a fix - the Python documentation, Microsoft Learn and Oracle's Java
/// documentation - against pages written for these tests in the shape of the real ones, never the network.
/// </summary>
public class OfficialDocumentationTests
{
    private static ErrorFingerprint ErrorOf(string language, string? thrown, string? code = null, string? message = null) =>
        FingerprintBuilder.Build(new ParsedError
        {
            LanguageId = language,
            Confidence = 90,
            RawText = $"{thrown ?? code}: {message}",
            FirstLineSequence = 1,
            ExceptionType = thrown,
            ErrorCode = code,
            Message = message,
            Frames = [],
        });

    private static async Task<(FixSearchResult Result, PlaybackHttpMessageHandler Handler)> LookUpAsync(
        Func<Core.Http.FixFinderHttpClient, IFixSource> sourceFor, ErrorFingerprint error)
    {
        using var folder = new TempFolder();
        var handler = new PlaybackHttpMessageHandler("documentation");
        using var http = handler.CreateClient(folder.Path);

        return (await sourceFor(http).SearchAsync(error, SearchBudget.Default, default), handler);
    }

    [Fact]
    public async Task APythonBuiltInExceptionIsTheEntryOnThePageOfBuiltInExceptions()
    {
        var (result, handler) = await LookUpAsync(http => new PythonDocumentationSource(http), ErrorOf("python", "ZeroDivisionError", message: "division by zero"));

        var documented = Assert.Single(result.Candidates);
        Assert.Equal("ZeroDivisionError - Built-in Exceptions — Python 3.15.2 documentation", documented.Title);
        Assert.Equal("https://docs.python.org/3/library/exceptions.html#ZeroDivisionError", documented.Url);
        Assert.Equal("exception ZeroDivisionError\nWritten for this test: raised when a number is divided by zero.", documented.BodyText);
        Assert.True(documented.IsOfficialDocumentation);
        Assert.Equal("official documentation", documented.StateLabel);
        Assert.Equal(1, handler.RequestCount);
    }

    /// <summary>OSError's entry holds an entry of its own, errno: the whole of OSError's is taken, and none of the next exception's.</summary>
    [Fact]
    public async Task AnEntryEndsWhereThePageEndsIt()
    {
        var (result, _) = await LookUpAsync(http => new PythonDocumentationSource(http), ErrorOf("python", "OSError"));

        var text = Assert.Single(result.Candidates).BodyText;
        Assert.Contains("the number of the failure", text);
        Assert.DoesNotContain("divided by zero", text);
        Assert.DoesNotContain("¶", text);
    }

    [Fact]
    public async Task AModulesExceptionIsLookedUpOnThatModulesPageByTheNameTheModuleGivesIt()
    {
        var (page, ids) = PythonDocumentationSource.WhereDocumented("json.decoder.JSONDecodeError");
        Assert.Equal("https://docs.python.org/3/library/json.html", page);
        Assert.Equal(["json.decoder.JSONDecodeError", "json.JSONDecodeError"], ids);

        var (result, _) = await LookUpAsync(http => new PythonDocumentationSource(http), ErrorOf("python", "json.decoder.JSONDecodeError"));

        var documented = Assert.Single(result.Candidates);
        Assert.Equal("https://docs.python.org/3/library/json.html#json.JSONDecodeError", documented.Url);
        Assert.Contains("raised when text is not valid JSON", documented.BodyText);
    }

    [Fact]
    public async Task AnExceptionFromOutsideTheStandardLibraryFindsNothingAndIsNoFailure()
    {
        var (result, _) = await LookUpAsync(http => new PythonDocumentationSource(http), ErrorOf("python", "requests.exceptions.ConnectionError"));

        Assert.True(result.Ok);
        Assert.Empty(result.Candidates);
    }

    [Fact]
    public async Task EachSourceLooksUpOnlyItsOwnLanguageAndAsksNothingOfAnyOther()
    {
        var java = ErrorOf("java", "java.lang.NullPointerException");

        var (python, pythonRequests) = await LookUpAsync(http => new PythonDocumentationSource(http), java);
        var (learn, learnRequests) = await LookUpAsync(http => new MicrosoftLearnSource(http), java);
        var (oracle, oracleRequests) = await LookUpAsync(http => new OracleJavaDocumentationSource(http), ErrorOf("python", "KeyError"));

        Assert.All([python, learn, oracle], result => Assert.Empty(result.Candidates));
        Assert.All([pythonRequests, learnRequests, oracleRequests], handler => Assert.Equal(0, handler.RequestCount));
    }

    [Fact]
    public async Task ACSharpCodeIsLearnsDocumentationOfItAndNeverAQuestionOnLearn()
    {
        var (result, handler) = await LookUpAsync(http => new MicrosoftLearnSource(http), ErrorOf("csharp", "compile error", "CS0103"));

        var documented = Assert.Single(result.Candidates);
        Assert.Equal("CS0103 - Compiler Error CS0103 - C# reference", documented.Title);
        Assert.Equal("https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/compiler-messages/cs0103", documented.Url);
        Assert.StartsWith("The name 'identifier' does not exist in the current context", documented.BodyText);
        Assert.Contains("var total = 0;", documented.BodyText);
        Assert.DoesNotContain("the site's menu", documented.BodyText);
        Assert.DoesNotContain("footer", documented.BodyText);
        Assert.Equal(new DateTimeOffset(2024, 6, 8, 10, 58, 0, TimeSpan.Zero), documented.LastActivityAt);
        Assert.Equal(2, handler.RequestCount);
    }

    /// <summary>CS8618 has no page of its own: its section of the page of nullable warnings is taken, up to the next section.</summary>
    [Fact]
    public async Task ACodeOnAPageAboutManyIsItsOwnSection()
    {
        var (result, _) = await LookUpAsync(http => new MicrosoftLearnSource(http), ErrorOf("csharp", "compile error", "CS8618"));

        var documented = Assert.Single(result.Candidates);
        Assert.Equal("https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/compiler-messages/nullable-warnings#nonnullable-reference-not-initialized",
            documented.Url);
        Assert.StartsWith("Nonnullable reference not initialized", documented.BodyText);
        Assert.Contains("give the field a value in every constructor", documented.BodyText);
        Assert.Contains("an example within the section", documented.BodyText);
        Assert.DoesNotContain("the section about CS8602", documented.BodyText);
        Assert.DoesNotContain("the next section", documented.BodyText);
    }

    [Fact]
    public async Task ADotNetExceptionIsItsOwnPageInTheApiReferenceItsSummaryAndRemarks()
    {
        var (result, handler) = await LookUpAsync(http => new MicrosoftLearnSource(http), ErrorOf("csharp", "System.NullReferenceException"));

        var documented = Assert.Single(result.Candidates);
        Assert.Equal("System.NullReferenceException - NullReferenceException Class (System)", documented.Title);
        Assert.Equal("https://learn.microsoft.com/en-us/dotnet/api/system.nullreferenceexception", documented.Url);
        Assert.Contains("thrown when a null reference is used", documented.BodyText);
        Assert.Contains("a NullReferenceException is thrown when a member of null is used", documented.BodyText);
        Assert.DoesNotContain("constructors", documented.BodyText);
        Assert.Equal(1, handler.RequestCount);
    }

    [Fact]
    public async Task APageThatIsNotTheTypesOwnOrNoPageAtAllSaysNothing()
    {
        var (anotherTypes, _) = await LookUpAsync(http => new MicrosoftLearnSource(http), ErrorOf("csharp", "System.ArgumentException"));
        var (none, _) = await LookUpAsync(http => new MicrosoftLearnSource(http), ErrorOf("csharp", "System.MadeUpException"));

        Assert.Empty(anotherTypes.Candidates);
        Assert.True(none.Ok);
        Assert.Empty(none.Candidates);
    }

    [Fact]
    public async Task AJavaExceptionIsTheDescriptionOnItsClassPageInItsModule()
    {
        Assert.Equal("java.base", OracleJavaDocumentationSource.ModuleOf("java.util",
            """packageSearchIndex = [{"l":"All Packages","u":"allpackages-index.html"},{"m":"java.base","l":"java.util"}];updateSearchResults();"""));

        var (result, handler) = await LookUpAsync(http => new OracleJavaDocumentationSource(http), ErrorOf("java", "java.lang.NullPointerException"));

        var documented = Assert.Single(result.Candidates);
        Assert.Equal("java.lang.NullPointerException - NullPointerException (Java SE 25 & JDK 25)", documented.Title);
        Assert.Equal("https://docs.oracle.com/en/java/javase/25/docs/api/java.base/java/lang/NullPointerException.html#class-description", documented.Url);
        Assert.StartsWith("Written for this test: thrown when null is used where an object is required.", documented.BodyText);
        Assert.Contains("calling a method of null", documented.BodyText);
        Assert.DoesNotContain("not the description", documented.BodyText);
        Assert.Equal(2, handler.RequestCount);
    }

    [Fact]
    public async Task ALibrarysExceptionIsNotJavaSesAndOnlyTheIndexIsAsked()
    {
        var (result, handler) = await LookUpAsync(http => new OracleJavaDocumentationSource(http), ErrorOf("java", "org.junit.ComparisonFailure"));

        Assert.True(result.Ok);
        Assert.Empty(result.Candidates);
        Assert.Equal(1, handler.RequestCount);
    }

    /// <summary>
    /// KeyError: 'user_id' - the documentation says nothing of user_id, and is still about this error, as it names it; it
    /// has no votes or answers, and is not marked down as an unanswered question.
    /// </summary>
    [Fact]
    public async Task DocumentationOfTheErrorIsShownThoughItSharesNoneOfTheMessagesWords()
    {
        var error = FingerprintBuilder.Build(new ParserRegistry().Parse(Fixtures.LoadStackTrace("python/keyerror.txt"), [])!);
        var (result, _) = await LookUpAsync(http => new PythonDocumentationSource(http), error);

        var documented = Assert.Single(CandidateRanker.Rank(result.Candidates, error));
        var relevance = RelevanceCheck.Of(documented, error);

        Assert.True(relevance.IsAboutThisProblem);
        Assert.Equal("the official documentation of KeyError: the title names KeyError", relevance.Said);
        Assert.DoesNotContain(documented.ScoreComponents, component => component.Name == "Penalty: unanswered");
        Assert.Equal("written by the makers of the language, not voted on", documented.ScoreComponents.Single(component => component.Name == "Authority").Explanation);
    }

    [Fact]
    public void DocumentationOfAnotherErrorIsNotShown()
    {
        var error = ErrorOf("python", "KeyError", message: "'user_id'");
        var another = OfficialDocumentation.Candidate("Python documentation", "docs.python.org",
            new DocumentedError("IndexError", "Built-in Exceptions", "https://docs.python.org/3/library/exceptions.html#IndexError",
                "<p>Written for this test: raised when a position is past the end.</p>"), OfficialDocumentation.PythonTags);

        CandidateRanker.Score(another, error);

        Assert.False(RelevanceCheck.Of(another, error).IsAboutThisProblem);
    }

    [Fact]
    public void AnElementEndsAtItsOwnClosingTagHoweverManyOfItsNameAreInside()
    {
        const string Html = "<p>before</p><div class=\"a\"><div>inner</div><div><div>deeper</div></div>last</div><div>after</div>";

        Assert.Equal("<div class=\"a\"><div>inner</div><div><div>deeper</div></div>last</div>", MarkupElement.WholeWith(Html, "class=\"a\""));
        Assert.Equal("<div>inner</div><div><div>deeper</div></div>last", MarkupElement.Inside(MarkupElement.WholeWith(Html, "class=\"a\"")!));
        Assert.Null(MarkupElement.WholeAt("<div><div>never closed</div>", 0));
    }

    [Fact]
    public void ASectionRunsToTheNextHeadingOfItsLevelOrHigher()
    {
        const string Html = "<h2 id=\"one\">One</h2><p>a</p><h3>Inner</h3><p>b</p><h2 id=\"two\">Two</h2><p>c</p>";

        Assert.Equal("<h2 id=\"one\">One</h2><p>a</p><h3>Inner</h3><p>b</p>", MarkupElement.SectionFrom(Html, MarkupElement.TagWith(Html, "id=\"one\"")));
        Assert.Equal("<h2 id=\"two\">Two</h2><p>c</p>", MarkupElement.SectionFrom(Html, MarkupElement.TagWith(Html, "id=\"two\"")));
        Assert.Equal("", MarkupElement.SectionFrom(Html, -1));
    }
}
