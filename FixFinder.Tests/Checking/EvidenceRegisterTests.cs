using System.Text.Json;
using FixFinder.Core.Analysis.Dynamic;
using FixFinder.Core.Analysis.Recognition;
using FixFinder.Core.Checking;
using FixFinder.Core.Parsing;
using FixFinder.Core.Reporting;

namespace FixFinder.Tests;

/// <summary>
/// Everything a check saw that a finding can rest on, numbered once: the compiler's and a run's own words, each call with
/// the values worked out - one that broke as predicted, and one that went to its end, against its finding - the values
/// worked out from the code, a trial, and an input tried. Each finding cites what it rests on by id, two findings resting
/// on the same thing cite one id, and a finding of the way its code is written alone cites nothing and says so.
/// </summary>
public class EvidenceRegisterTests
{
    private static Finding Found(string rule, int line, FindingKind kind = FindingKind.Runtime, Confidence confidence = Confidence.Possible) => new()
    {
        Kind = kind,
        Severity = Severity.Error,
        Confidence = confidence,
        File = @"C:\work\share.py",
        Line = line,
        Title = "Title",
        Explanation = "what is wrong",
        WhyItMatters = "why",
        SuggestedFix = "fix",
        CorrectedExample = "",
        RuleId = rule,
    };

    private static readonly Finding Refused = Found("SyntaxError", 3, FindingKind.Syntax, Confidence.Certain) with
    {
        Error = new ParsedError
        {
            LanguageId = "python",
            Confidence = 90,
            FirstLineSequence = 0,
            RawText = "",
            ExceptionType = "SyntaxError",
            Message = "expected ':'",
            Frames = [],
        },
    };

    private static readonly Finding Confirmed = Found("analysis-division-by-zero", 8, confidence: Confidence.Certain) with
    {
        Witness = "`values` is empty",
        Confirmation = "Running `average(values=[])` stopped with ZeroDivisionError: division by zero on line 8, where `count` was 0. Lines it ran: 1-5, 8.",
    };

    private static readonly Finding WentToItsEnd = Found("analysis-null-used", 12) with
    {
        Witness = "`person` is null",
        Contested = "Running `greet(null)`, with every value it was worked out to fail with, went to its end without stopping.",
    };

    private static readonly Finding WrittenAlone = Found("python-bare-except", 20, FindingKind.Logic, Confidence.Likely);

    [Fact]
    public void EachFindingCitesWhatItRestsOnInTheOrderTheFindingsCome()
    {
        var register = EvidenceRegister.Of([Refused, Confirmed, WentToItsEnd, WrittenAlone], [], []);

        Assert.Equal(["EV-1", "EV-2", "EV-3", "EV-4", "EV-5"], register.Observations.Select(seen => seen.Id));

        var refusal = Assert.Single(register.CitedBy(Refused));
        Assert.Equal(EvidenceRegister.FromTheCompiler, refusal.Source);
        Assert.Equal("The compiler refused the code on line 3: SyntaxError: expected ':'.", refusal.Said);

        Assert.Equal("EV-2, EV-3", register.IdsOf(Confirmed));
        Assert.Equal([EvidenceRegister.FromTheCode, EvidenceRegister.FromACall], register.CitedBy(Confirmed).Select(seen => seen.Source));
        Assert.Equal("Fails when `values` is empty.", register.CitedBy(Confirmed)[0].Said);
        Assert.Equal(Confirmed.Confirmation, register.CitedBy(Confirmed)[1].Said);
        Assert.All(register.CitedBy(Confirmed), seen => Assert.False(seen.Against));
    }

    [Fact]
    public void ACallThatWentToItsEndIsCitedAgainstItsFinding()
    {
        var register = EvidenceRegister.Of([WentToItsEnd], [], []);

        var cited = register.CitedBy(WentToItsEnd);
        Assert.Equal("Worked out to fail when `person` is null.", cited[0].Said);
        Assert.False(cited[0].Against);
        Assert.Equal(WentToItsEnd.Contested, cited[1].Said);
        Assert.True(cited[1].Against);
        Assert.Equal("EV-2, a run with the values worked out, against its finding: " + WentToItsEnd.Contested, FindingText.Observed(cited[1]));
    }

    [Fact]
    public void AFindingOfTheWayItsCodeIsWrittenAloneCitesNothingAndSaysSo()
    {
        var register = EvidenceRegister.Of([WrittenAlone], [], []);

        Assert.Empty(register.Observations);
        Assert.Empty(register.CitedBy(WrittenAlone));
        Assert.Null(register.IdsOf(WrittenAlone));
        Assert.Equal(FindingText.RestsOnNothingThatRan, FindingText.RestsOn(register, WrittenAlone));
        Assert.Equal("Rests on EV-2, EV-3.", FindingText.RestsOn(EvidenceRegister.Of([Refused, Confirmed], [], []), Confirmed));
    }

    [Fact]
    public void TwoFindingsRestingOnTheSameThingCiteOneId()
    {
        var again = Confirmed with { Line = 9, Witness = null };
        var register = EvidenceRegister.Of([Confirmed, again], [], []);

        Assert.Equal(2, register.Observations.Count);
        Assert.Equal("EV-2", register.IdsOf(again));
    }

    [Fact]
    public void ATrialItsFindingRestsOnIsOneIdAndTrialsAndInputsNoFindingRestsOnComeAfter()
    {
        const string wrong = "Called with -1, `isOdd` gave false - but -1 is odd, and in JavaScript -1 % 2 is -1, not 1.";
        var trialFinding = Found("algorithm-parity-wrong", 1, FindingKind.Logic, Confidence.Certain) with { Found = wrong };
        var tried = new AlgorithmSeen(@"C:\work\share.py", 1, "isOdd", AlgorithmRecognition.OddTest, "", "") { Tried = wrong };
        var right = new AlgorithmSeen(@"C:\work\share.py", 5, "isEven", AlgorithmRecognition.EvenTest, "", "")
        {
            Tried = "Called with every number from 0 to 10 and from -1 to -5, it said which were even and which were not, every one right.",
        };
        var input = new InputTried(["70"], ["Pass"], null);

        var register = EvidenceRegister.Of([trialFinding], [tried, right], [input]);

        Assert.Equal(3, register.Observations.Count);
        Assert.Equal("EV-1", register.IdsOf(trialFinding));
        Assert.Equal(EvidenceRegister.FromATrial, register.Observations[0].Source);
        Assert.Equal(right.Tried, register.Observations[1].Said);
        Assert.Equal(EvidenceRegister.FromAnInputTried, register.Observations[2].Source);
        Assert.Equal("Typing 70 printed \"Pass\".", register.Observations[2].Said);
    }

    [Fact]
    public void TheJsonGivesEachFindingTheEvidenceItRestsOn()
    {
        var register = EvidenceRegister.Of([Confirmed, WrittenAlone], [], []);
        using var read = JsonDocument.Parse(DiagnosticLines.Json([Confirmed, WrittenAlone], register));

        var cited = read.RootElement[0].GetProperty("evidence");
        Assert.Equal(2, cited.GetArrayLength());
        Assert.Equal("EV-2", cited[1].GetProperty("id").GetString());
        Assert.Equal(EvidenceRegister.FromACall, cited[1].GetProperty("source").GetString());
        Assert.False(cited[1].GetProperty("against").GetBoolean());
        Assert.Equal("Rests on EV-1, EV-2.", read.RootElement[0].GetProperty("restsOn").GetString());
        Assert.Equal(FindingText.RestsOnNothingThatRan, read.RootElement[1].GetProperty("restsOn").GetString());
        Assert.Equal(0, read.RootElement[1].GetProperty("evidence").GetArrayLength());
    }

    [Fact]
    public void TheSavedPageListsTheEvidenceAndLinksEachFindingToWhatItRestsOn()
    {
        var html = new ReportPage
        {
            Program = "share.py",
            Language = "Python",
            CheckedAt = new DateTimeOffset(2026, 11, 29, 18, 0, 0, TimeSpan.Zero),
            SyntaxSummary = "",
            LogicSummary = "",
            Findings = [WentToItsEnd, WrittenAlone],
        }.ToHtml();

        Assert.Contains("<h2>Evidence <span class=\"count\">2</span></h2>", html, StringComparison.Ordinal);
        Assert.Contains("<li id=\"ev-2\" class=\"failed\"><strong>EV-2</strong> a run with the values worked out, against its finding: ", html, StringComparison.Ordinal);
        Assert.Contains("Rests on <a href=\"#ev-1\">EV-1</a>, <a href=\"#ev-2\">EV-2</a>.", html, StringComparison.Ordinal);
        Assert.Contains("Rests on the code as it is written, read: nothing ran it, and no values were worked out to run it with.", html, StringComparison.Ordinal);
    }
}
