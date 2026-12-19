using FixFinder.Core;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Logic;
using FixFinder.Core.Web;

namespace FixFinder.Tests;

/// <summary>
/// Sass stylesheets written in SCSS, read as saved and never compiled. Each mistake here was compiled with Dart Sass 1.109.0
/// first, and each finding that says Sass stops names the line Sass stopped at and the message it gave; each stylesheet said
/// to have no mistake, Sass compiled.
/// </summary>
public class SassTests : IDisposable
{
    private readonly TempFolder _temp = new();

    /// <summary>A project's own folder, so that looking for the stylesheets that load one stops here.</summary>
    public SassTests() => File.WriteAllText(Path.Combine(_temp.Path, "package.json"), "{}");

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private string Save(string relativePath, string content)
    {
        var path = Path.Combine(_temp.Path, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content.ReplaceLineEndings("\n"));
        return path;
    }

    /// <summary>What the Sass checks find in a stylesheet, each as "line id: message".</summary>
    private static IReadOnlyList<string> Found(string file) =>
        LogicPatterns.Scan(SourceFile.Read(file)!).Where(finding => finding.PatternId.StartsWith("scss-", StringComparison.Ordinal))
            .Select(finding => $"{finding.Line} {finding.PatternId}: {finding.Message}").ToList();

    private static void FoundNothing(string file) => Assert.Empty(Found(file));

    /// <summary>
    /// One stylesheet each, with the check that finds its mistake and its line, or none, each compiled by Dart Sass 1.109.0: it
    /// stopped at that line for each but the property, which it wrote into the CSS as it was - colr: red; font-sizee: 2px -
    /// and compiled each with none.
    /// </summary>
    [Theory]
    [InlineData("main.scss", "$primary: #06f;\n.title {\n    color: $primray;\n}\n", "scss-variable-not-defined", 3)]
    [InlineData("main.scss", ".title {\n    color: $later;\n}\n$later: red;\n", "scss-variable-not-defined", 2)]
    [InlineData("main.scss", ".a {\n    $local: red;\n}\n.b {\n    color: $local;\n}\n", "scss-variable-not-defined", 5)]
    [InlineData("main.scss", "$x: 2px;\n$y: 1px;\n.a {\n    width: $x-$y;\n}\n", "scss-variable-not-defined", 4)]
    [InlineData("main.scss", "@mixin card {\n    padding: 8px;\n}\n.box {\n    @include crad;\n}\n", "scss-mixin-not-defined", 5)]
    [InlineData("main.scss", ".box {\n    @include later;\n}\n@mixin later {\n    color: red;\n}\n", "scss-mixin-not-defined", 2)]
    [InlineData("main.scss", ".button {\n    color: red;\n}\n.save {\n    @extend .buton;\n}\n", "scss-extend-not-found", 5)]
    [InlineData("main.scss", ".banner {\n    colr: red;\n    font: {\n        sizee: 2px;\n    }\n}\n", "scss-unknown-property", 2)]
    [InlineData("main.scss", "$brand: #0066ff;\n.card {\n    color: $brand;\n    &-title {\n        font-weight: bold;\n    }\n}\n.x {\n    @extend .card-title;\n}\n", null, 0)]
    [InlineData("main.scss", "@use \"sass:math\";\n@mixin m($size: 1px) {\n    width: math.div($size, 2);\n}\n.a {\n    @include m($size: 4px);\n}\n", null, 0)]
    [InlineData("main.scss", "$i: 3;\n@while $i > 0 {\n    .w-#{$i} {\n        width: $i * 1px;\n    }\n    $i: $i - 1;\n}\n", null, 0)]
    public void EachStylesheetHasTheMistakeSassStoppedAtOrNone(string fileName, string code, string? checkId, int line)
    {
        var found = LogicPatterns.Scan(SourceFile.Read(Save(fileName, code))!).Where(finding => finding.PatternId.StartsWith("scss-", StringComparison.Ordinal)).ToList();

        if (checkId is null)
        {
            Assert.Empty(found);
            return;
        }

        Assert.Equal((checkId, line), (found[0].PatternId, found[0].Line));
    }

    // ---- reading ----

    [Fact]
    public void AVariableDefinedInABlockIsSeenOnlyThereAndOneAtTheTopEverywhere()
    {
        var sheet = SassSheet.Read("$brand: blue;\n.a { $local: 1px; width: $local; color: $brand; }\n.b { color: $local; }\n");

        var brand = Assert.Single(sheet.Variables, variable => variable.Name == "brand");
        var local = Assert.Single(sheet.Variables, variable => variable.Name == "local");
        Assert.True(brand.IsGlobal);
        Assert.False(local.IsGlobal);

        var usedOnLineTwo = sheet.VariablesUsed.Single(used => used.Name == "local" && used.Line == 2);
        var usedOnLineThree = sheet.VariablesUsed.Single(used => used.Name == "local" && used.Line == 3);
        Assert.True(local.IsSeenAt(usedOnLineTwo.Offset));
        Assert.False(local.IsSeenAt(usedOnLineThree.Offset));
    }

    [Fact]
    public void CommentsStringsAndAddressesHoldNoNames()
    {
        var sheet = SassSheet.Read(".a {\n  content: \"$notavar // x\"; /* $no */ // $nope\n  background: url(//cdn.example.com/$x.png);\n  width: #{$real};\n}\n");

        Assert.Equal(["real"], sheet.VariablesUsed.Select(used => used.Name));
    }

    [Fact]
    public void AMixinsParametersAndALoopsVariablesAreDefinedForThem()
    {
        var sheet = SassSheet.Read("@mixin m($size, $rest...) { width: $size; }\n@each $name, $glyph in (a: 1) { .x-#{$name} { content: $glyph; } }\n@for $i from 1 through 3 { .w { width: $i; } }\n");

        Assert.Equal(["size", "rest", "name", "glyph", "i"], sheet.Variables.Select(variable => variable.Name));
        Assert.All(sheet.Variables, variable => Assert.NotNull(variable.GivenAs));
        Assert.Contains(sheet.Variables, variable => variable.GivenAs == "a parameter of the @mixin on line 1");
        Assert.Contains(sheet.Variables, variable => variable.GivenAs == "a variable of the @each loop on line 2");
    }

    [Fact]
    public void AKeywordArgumentIsNoUseOfAVariable()
    {
        var sheet = SassSheet.Read("@function f($size: 1px) { @return $size; }\n.a { width: f($size: 2px); }\n");

        Assert.Equal([1], sheet.VariablesUsed.Select(used => used.Line));
    }

    [Fact]
    public void ANestedPropertysPartsAreReadWithItsNameBeforeThemAndASelectorWithAColonIsARule()
    {
        var sheet = SassSheet.Read(".nav {\n  a:hover { color: red; }\n  font: {\n    family: serif;\n  }\n  margin: auto { bottom: 1px; }\n}\n");

        Assert.Equal(["color", "font-family", "margin-bottom"], sheet.Declarations.Select(declaration => declaration.Property));
    }

    [Fact]
    public void ADescriptorInFontFaceIsNoProperty()
    {
        var sheet = SassSheet.Read("@font-face { font-family: x; font-display: swap; }\n@keyframes spin { from { opacity: 0; } }\n");

        Assert.Equal(["opacity"], sheet.Declarations.Select(declaration => declaration.Property));
    }

    [Fact]
    public void ASelectorBuiltWithTheParentIsReadAsTheNameItMakes()
    {
        var sheet = SassSheet.Read(".card { &-title { color: red; } &.is-open { color: blue; } }\n%base { padding: 0; }\n");

        Assert.Contains(".card-title", sheet.SelectorNames);
        Assert.Contains(".is-open", sheet.SelectorNames);
        Assert.Contains("%base", sheet.SelectorNames);
    }

    [Fact]
    public void ALoadsNamespaceIsTheOneWrittenOrItsAddressesLastPart()
    {
        var sheet = SassSheet.Read("@use \"abstracts/_colors.scss\";\n@use \"sass:math\";\n@use \"theme\" as t;\n@use \"mixins\" as *;\n@forward \"x\" show y;\n@use \"cfg\" with ($a: 1, $b: 2);\n");

        Assert.Equal(["colors", "math", "t", null, null, "cfg"], sheet.Loads.Select(load => load.Namespace));
        Assert.True(sheet.Loads[3].AsStar);
        Assert.True(sheet.Loads[4].PassesOnSome);
        Assert.Equal(["a", "b"], sheet.Loads[5].Configured);
    }

    [Fact]
    public void APlainCssImportIsLeftForTheBrowser()
    {
        var sheet = SassSheet.Read("@import \"reset.css\";\n@import url(\"https://fonts.example.com/x\");\n@import \"variables\";\n");

        Assert.Equal(["variables"], sheet.Loads.Select(load => load.Url));
    }

    [Fact]
    public void ALoadIsFoundUnderEveryNameSassTriesAndTwoAnsweringIsAmbiguous()
    {
        var from = Save("main.scss", "");
        Save("_colors.scss", "");
        Save("parts/_index.scss", "");
        Save("twice.scss", "");
        Save("_twice.scss", "");
        Save("styled.scss", "");
        Save("styled.css", "");

        SassLoaded Loaded(string url) => SassModules.Resolve(new SassLoad(SassLoadRule.Use, url, null, false, false, 1), from);

        Assert.Equal(Path.Combine(_temp.Path, "_colors.scss"), Loaded("colors").File);
        Assert.Equal(Path.Combine(_temp.Path, "parts", "_index.scss"), Loaded("parts").File);
        Assert.Equal(SassLoadFound.Ambiguous, Loaded("twice").Found);
        Assert.Equal(SassLoadFound.File, Loaded("_twice").Found);
        Assert.Equal(Path.Combine(_temp.Path, "styled.scss"), Loaded("styled").File);
        Assert.Equal(SassLoadFound.BuiltIn, Loaded("sass:math").Found);
        Assert.Equal(SassLoadFound.Elsewhere, Loaded("pkg:bootstrap").Found);
        Assert.Equal(SassLoadFound.NotFound, Loaded("nothere").Found);
    }

    // ---- variables ----

    [Fact]
    public void AMisspelledVariableIsFoundWithTheOneMeant()
    {
        var file = Save("main.scss", "$primary: #06f;\n.a { color: $primray; }\n");

        Assert.Equal(["2 scss-variable-not-defined: `$primray` is not a variable defined in this stylesheet - `$primary` is, on line 1 - " +
                      "so Sass stops at it with \"Undefined variable.\" and does not compile the stylesheet."], Found(file));
    }

    [Fact]
    public void AVariableUsedAboveItsDefinitionIsFound()
    {
        var file = Save("main.scss", ".a { color: $later; }\n$later: red;\n");

        Assert.Equal(["1 scss-variable-not-defined: `$later` is used before it is defined, on line 2 - Sass reads a stylesheet from the top, " +
                      "so Sass stops at it with \"Undefined variable.\" and does not compile the stylesheet"], Found(file));
    }

    [Fact]
    public void AVariableDefinedInAnotherBlockIsFound()
    {
        var file = Save("main.scss", ".a { $local: red; }\n.b { color: $local; }\n");

        Assert.Contains("is defined on line 1, inside a block, and only that block sees it", Assert.Single(Found(file)));
    }

    [Fact]
    public void AVariableDefinedInATopLevelIfIsSeenOnlyInsideIt()
    {
        var file = Save("main.scss", "@if true { $top: 1px; }\n.a { width: $top; }\n");

        Assert.StartsWith("2 scss-variable-not-defined: `$top` is defined on line 1, inside a block", Assert.Single(Found(file)));
    }

    [Fact]
    public void AMinusWrittenAgainstANameIsReadAsPartOfIt()
    {
        var file = Save("main.scss", "$x: 2px;\n$y: 1px;\n.a { width: $x-$y; }\n");

        var finding = Assert.Single(Found(file));
        Assert.StartsWith("3 scss-variable-not-defined: `$x-` is not a variable defined in this stylesheet", finding);
        Assert.EndsWith("Sass reads a - written straight after a name as part of it, so `$x-` is taken as one name: put a space before a - that takes away.", finding);
    }

    [Fact]
    public void ANamespaceNoUseGivesIsFound()
    {
        Save("lib/_colors.scss", "$primary: blue;\n");
        var file = Save("main.scss", "@use \"lib/colors\";\n.a { color: theme.$primary; }\n");

        Assert.Equal(["2 scss-variable-not-defined: `theme.$primary` names a module `theme`, and no @use in this stylesheet gives one that name - " +
                      "`colors` is the namespace of @use \"lib/colors\" on line 1 - so Sass stops at it with \"There is no module with namespace \"theme\".\" " +
                      "and does not compile the stylesheet"], Found(file));
    }

    [Fact]
    public void AVariableAModuleDoesNotGiveIsFoundWithTheOneItDoes()
    {
        Save("lib/_colors.scss", "$primary: blue;\n");
        var file = Save("main.scss", "@use \"lib/colors\";\n.a { color: colors.$primray; }\n");

        Assert.Equal(["2 scss-variable-not-defined: `colors.$primray` is not one of the variables `colors` gives - lib/_colors.scss has `$primary` - " +
                      "so Sass stops at it with \"Undefined variable.\" and does not compile the stylesheet"], Found(file));
    }

    [Fact]
    public void VariablesSeenThroughEveryKindOfLoadAreFoundNowhere()
    {
        Save("lib/_colors.scss", "$primary: blue;\n");
        Save("lib/_theme.scss", "@forward \"colors\";\n");

        FoundNothing(Save("star.scss", "@use \"lib/colors\" as *;\n.a { color: $primary; }\n"));
        FoundNothing(Save("forwarded.scss", "@use \"lib/theme\";\n.a { color: theme.$primary; }\n"));
        FoundNothing(Save("imported.scss", "@import \"lib/colors\";\n.a { color: $primary; }\n"));
        FoundNothing(Save("math.scss", "@use \"sass:math\";\n.a { width: math.div(10px, 2); height: math.$pi * 1px; }\n"));
    }

    [Fact]
    public void WhatAMixinOrFunctionSeesWhenItRunsIsFoundNowhere()
    {
        FoundNothing(Save("later.scss", "@mixin m { color: $c; }\n$c: red;\n.a { @include m; }\n"));
        FoundNothing(Save("defaults.scss", "@function f($a, $b: $a) { @return $a + $b; }\n.a { width: f(1px); }\n@mixin m($s: $later) { width: $s; }\n$later: 3px;\n.b { @include m; }\n"));
        FoundNothing(Save("content.scss", "@mixin m { @content(red); }\n.a { @include m using ($c) { color: $c; } }\n"));
        FoundNothing(Save("global.scss", ".a { $g: 1px !global; }\n.b { width: $g; }\n"));
        FoundNothing(Save("while.scss", "$i: 3;\n@while $i > 0 { .w-#{$i} { width: $i * 1px; } $i: $i - 1; }\n"));
    }

    [Fact]
    public void AVariableNoneSeesInAFunctionIsSaidToStopSassWhenTheLineRuns()
    {
        var file = Save("main.scss", "@function f($c) {\n  @if $c { @return 1; }\n  @return $nada;\n}\n");

        Assert.Contains("whenever this line runs - when the mixin it is in is included, or the function it is in is called and reaches it - Sass stops at it",
            Assert.Single(Found(file)));
    }

    [Fact]
    public void APartialAnotherBringsInWithImportIsNotCheckedForNames()
    {
        var partial = Save("_buttons.scss", ".brand { color: $brand; }\n");
        Save("main.scss", "$brand: red;\n@import \"buttons\";\n");

        FoundNothing(partial);
    }

    [Fact]
    public void APartialNothingLoadsIsNotCheckedForNames()
    {
        FoundNothing(Save("_alone.scss", ".brand { color: $brand; }\n"));
    }

    [Fact]
    public void APartialLoadedWithUseSeesNothingOfTheStylesheetLoadingIt()
    {
        var partial = Save("lib/_module.scss", "$gap: 1px;\n.m { width: $gapp; }\n");
        Save("main.scss", "$gapp: 2px;\n@use \"lib/module\";\n");

        Assert.StartsWith("2 scss-variable-not-defined: `$gapp` is not a variable defined in this stylesheet - `$gap` is, on line 1", Assert.Single(Found(partial)));
    }

    [Fact]
    public void AVariableFromAStylesheetThatIsNotHereIsNotSaidToBeMissing()
    {
        FoundNothing(Save("main.scss", "@use \"pkg:bootstrap\" as *;\n.a { color: $primary; }\n"));
        FoundNothing(Save("other.scss", "@use \"pkg:bootstrap\" as bs;\n.a { color: bs.$primary; }\n"));
    }

    // ---- mixins ----

    [Fact]
    public void AMisspelledMixinIsFoundWithTheOneMeant()
    {
        var file = Save("main.scss", "@mixin card { padding: 8px; }\n.box { @include crad; }\n");

        Assert.Equal(["2 scss-mixin-not-defined: `@include crad` is not a mixin defined in this stylesheet - `card` is, on line 1 - " +
                      "so Sass stops at it with \"Undefined mixin.\" and does not compile the stylesheet."], Found(file));
    }

    [Fact]
    public void AMixinIncludedAboveItsDefinitionIsFound()
    {
        var file = Save("main.scss", ".a { @include later; }\n@mixin later { color: red; }\n");

        Assert.Equal(["1 scss-mixin-not-defined: `@include later` comes before `@mixin later`, on line 2 - Sass reads a stylesheet from the top, " +
                      "so Sass stops at it with \"Undefined mixin.\" and does not compile the stylesheet"], Found(file));
    }

    [Fact]
    public void AMixinAModuleDoesNotGiveIsFoundAndOneItGivesIsNot()
    {
        Save("lib/_mixins.scss", "@mixin card { padding: 8px; }\n");

        Assert.Equal(["2 scss-mixin-not-defined: `mixins.cardd` is not one of the mixins `mixins` gives - lib/_mixins.scss has `card` - " +
                      "so Sass stops at it with \"Undefined mixin.\" and does not compile the stylesheet"], Found(Save("bad.scss", "@use \"lib/mixins\";\n.a { @include mixins.cardd; }\n")));
        FoundNothing(Save("good.scss", "@use \"lib/mixins\";\n.a { @include mixins.card; }\n"));
        FoundNothing(Save("inside.scss", "@mixin a { @include b; }\n@mixin b { color: red; }\n.x { @include a; }\n"));
    }

    // ---- @extend ----

    [Fact]
    public void AnExtendOfASelectorThatIsNotThereIsFoundWithTheNearest()
    {
        var file = Save("main.scss", ".button { color: red; }\n.save { @extend .buton; }\n");

        Assert.Equal(["2 scss-extend-not-found: `@extend .buton` finds no `.buton` in this stylesheet - `.button` is there - so Sass stops at it with " +
                      "\"The target selector was not found.\" and does not compile the stylesheet"], Found(file));
    }

    [Fact]
    public void AnExtendOfASelectorBuiltLoadedOrOptionalIsFoundNowhere()
    {
        Save("lib/_buttons.scss", "%button { color: red; }\n");

        FoundNothing(Save("built.scss", ".card { &-title { color: red; } }\n.x { @extend .card-title; }\n"));
        FoundNothing(Save("loaded.scss", "@use \"lib/buttons\";\n.x { @extend %button; }\n"));
        FoundNothing(Save("optional.scss", ".x { @extend .missing !optional; }\n"));
        FoundNothing(Save("interpolated.scss", "@each $n in (a, b) { .icon-#{$n} { color: red; } }\n.x { @extend .icon-a; }\n"));
    }

    // ---- loads ----

    [Fact]
    public void AStylesheetLoadedThatIsNotThereIsFoundWithTheNearestName()
    {
        Save("lib/_colors.scss", "$primary: blue;\n");
        var file = Save("main.scss", "@use \"lib/colours\";\n");

        Assert.Equal(["1 scss-load-not-found: `@use \"lib/colours\"` names no stylesheet beside this one - Sass looks for `lib/colours.scss`, " +
                      "`lib/_colours.scss`, `lib/colours/index.scss` and `lib/colours/_index.scss`, and the same with .sass and .css, and none is there - " +
                      "`lib/colors` is - so unless its compiler is given a load path that holds it, Sass stops at it with \"Can't find stylesheet to import.\""], Found(file));
    }

    [Fact]
    public void AStylesheetFromAPackageIsLeftToTheLoadPathsWhenPackagesAreNear()
    {
        Directory.CreateDirectory(Path.Combine(_temp.Path, "node_modules"));

        FoundNothing(Save("main.scss", "@use \"bootstrap/scss/functions\";\n"));
        Assert.Single(Found(Save("relative.scss", "@use \"./nothere\";\n")));
    }

    [Fact]
    public void AStylesheetFromAPackageTheProjectAsksForIsLeftAloneBeforeItIsInstalled()
    {
        Save("package.json", "{ \"dependencies\": { \"bootstrap\": \"^5.3.0\" } }\n");

        FoundNothing(Save("styles/main.scss", "@use \"bootstrap/scss/functions\";\n@use \"@angular/material\";\n"));
        Assert.Single(Found(Save("styles/other.scss", "@use \"buttons/round\";\n")));
    }

    [Fact]
    public void ALoadTwoStylesheetsAnswerToIsFound()
    {
        Save("lib/_twice.scss", "$t: 1px;\n");
        Save("lib/twice.scss", "$t: 2px;\n");
        var file = Save("main.scss", "@use \"lib/twice\";\n");

        Assert.Equal(["1 scss-load-ambiguous: `@use \"lib/twice\"` could be `lib/twice.scss` and `lib/_twice.scss`, all beside this one - so Sass stops at it with " +
                      "\"It's not clear which file to import.\" and does not compile the stylesheet"], Found(file));
    }

    // ---- with (...) ----

    [Fact]
    public void AVariableSetThatIsNotDefaultOrNotThereIsFound()
    {
        Save("lib/_settings.scss", "$primary: blue !default;\n$fixed: 1px;\n");

        Assert.Equal(["1 scss-configured-not-default: `@use \"lib/settings\" with (...)` sets `$fixed`, and lib/_settings.scss defines `$fixed` on line 2 without " +
                      "!default, so nothing outside it can set it - so Sass stops at it with \"This variable was not declared with !default in the @used module.\" " +
                      "and does not compile the stylesheet"], Found(Save("fixed.scss", "@use \"lib/settings\" with ($fixed: 2px);\n")));
        Assert.Contains("lib/_settings.scss does not define `$primray` - `$primary` is one it lets be set", Assert.Single(Found(Save("typo.scss", "@use \"lib/settings\" with ($primray: red);\n"))));
    }

    [Fact]
    public void AVariableSetThroughAForwardIsFoundNowhere()
    {
        Save("lib/_settings.scss", "$primary: blue !default;\n");
        Save("lib/_forward.scss", "@forward \"settings\";\n");

        FoundNothing(Save("main.scss", "@use \"lib/forward\" with ($primary: red);\n"));
    }

    // ---- properties ----

    [Fact]
    public void APropertyCssDoesNotHaveIsFoundAndANestedOnesPartsWithIt()
    {
        var file = Save("main.scss", ".a {\n  colr: red;\n  font: {\n    family: serif;\n    sizee: 2px;\n  }\n}\n");

        Assert.Equal([
            "2 scss-unknown-property: `colr` is not a CSS property, so Sass writes `colr: red` into the CSS as it is and browsers skip it - the nearest property is `color`",
            "5 scss-unknown-property: `font-sizee` - what `sizee: 2px` inside a nested property makes - is not a CSS property, so Sass writes it into the CSS as it is " +
            "and browsers skip it - the nearest property is `font-size`",
        ], Found(file));
    }

    [Fact]
    public void ComposesInACssModuleIsNoMistake()
    {
        FoundNothing(Save("Button.module.scss", ".a { composes: b from './c.css'; color: red; }\n"));
    }

    // ---- where Sass stylesheets are recognised ----

    [Fact]
    public void ASassStylesheetIsOnlyEverRead()
    {
        var file = Save("main.scss", ".a { color: red; }\n");

        Assert.Equal(CodeLanguage.Scss, CodeLanguage.Of(file));
        Assert.True(CodeLanguage.Scss.IsOnlyRead);
        Assert.Contains("*.scss", TargetFactory.FileDialogFilter, StringComparison.Ordinal);
    }

    [Fact]
    public void PastedSassIsToldFromPastedCss()
    {
        Assert.Equal(CodeLanguage.Scss, PastedCode.LanguageOf("$brand: #06f;\n.card {\n  color: $brand;\n}\n"));
        Assert.Equal(CodeLanguage.Scss, PastedCode.LanguageOf("@mixin rounded { border-radius: 8px; }\n.card {\n  @include rounded;\n}\n"));
        Assert.Equal(CodeLanguage.Css, PastedCode.LanguageOf(".card {\n  color: navy;\n}\n@media (max-width: 600px) {\n  .card { color: red; }\n}\n"));
    }

    [Fact]
    public void OnlyTheSassPropertyCheckIsSentToMdn()
    {
        static Finding About(string ruleId) => new()
        {
            Kind = FindingKind.Logic, Severity = Severity.Error, Confidence = Confidence.Certain, File = @"C:\work\main.scss", Line = 1,
            Title = "t", Explanation = "e", WhyItMatters = "w", SuggestedFix = "f", CorrectedExample = "", RuleId = ruleId,
        };

        Assert.Equal("CSS properties", Documentation.For(About("scss-unknown-property"))?.Term);
        Assert.Null(Documentation.For(About("scss-variable-not-defined")));
        Assert.Null(Documentation.For(About("scss-load-not-found")));
    }

    [Fact]
    public void ALargeProjectsPartialsAreEachCheckedQuickly()
    {
        for (var each = 0; each < 60; each++) Save($"components/_part{each}.scss", $"$size{each}: {each}px !default;\n.part{each} {{ width: $size{each}; }}\n");
        Save("main.scss", string.Concat(Enumerable.Range(0, 60).Select(each => $"@use \"components/part{each}\";\n")));

        foreach (var file in Directory.GetFiles(Path.Combine(_temp.Path, "components"))) FoundNothing(file);
    }
}
