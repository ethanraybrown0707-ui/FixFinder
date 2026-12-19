using FixFinder.Core.Execution;
using FixFinder.Core.Parsing;
using FixFinder.Core.Parsing.Parsers;

namespace FixFinder.Tests;

/// <summary>
/// What a C++ program prints when a check of gcc's C++ library fails: the messages gcc 13.2's library (Strawberry Perl's
/// MinGW-w64) and gcc 15.2's (MinGW-Builds, the build GitHub's Windows runner has) printed here, one program built by each,
/// with _GLIBCXX_ASSERTIONS on. gcc 15.2 was unpacked to a folder of its own; its messages are written with the folder the
/// runner unpacks it to, C:/mingw64.
/// </summary>
public class CppLibraryCheckParsingTests
{
    private static List<CapturedLine> Printed(params string[] lines) =>
        lines.Select((text, index) => new CapturedLine(index, StreamKind.StdErr, text, TimeSpan.Zero)).ToList();

    private const string Gcc13 = "C:/Strawberry/c/include/c++/13.2.0/";
    private const string Gcc15 = "C:/mingw64/lib/gcc/x86_64-w64-mingw32/15.2.0/include/c++/";

    [Theory]
    [InlineData(Gcc13 + "bits/stl_vector.h:1125: std::vector<_Tp, _Alloc>::reference std::vector<_Tp, _Alloc>::operator[](size_type) [with _Tp = int; _Alloc = std::allocator<int>; reference = int&; size_type = long long unsigned int]: Assertion '__n < this->size()' failed.",
        "bits/stl_vector.h", 1125, "std::vector::operator[]", "__n < this->size()")]
    [InlineData(Gcc13 + "bits/stl_vector.h:1208: std::vector<_Tp, _Alloc>::reference std::vector<_Tp, _Alloc>::front() [with _Tp = int; _Alloc = std::allocator<int>; reference = int&]: Assertion '!this->empty()' failed.",
        "bits/stl_vector.h", 1208, "std::vector::front()", "!this->empty()")]
    [InlineData(Gcc13 + "bits/stl_vector.h:1321: void std::vector<_Tp, _Alloc>::pop_back() [with _Tp = int; _Alloc = std::allocator<int>]: Assertion '!this->empty()' failed.",
        "bits/stl_vector.h", 1321, "std::vector::pop_back()", "!this->empty()")]
    [InlineData(Gcc13 + "bits/basic_string.h:1246: std::__cxx11::basic_string<_CharT, _Traits, _Alloc>::reference std::__cxx11::basic_string<_CharT, _Traits, _Alloc>::operator[](size_type) [with _CharT = char; _Traits = std::char_traits<char>; _Alloc = std::allocator<char>; reference = char&; size_type = long long unsigned int]: Assertion '__pos <= size()' failed.",
        "bits/basic_string.h", 1246, "std::basic_string::operator[]", "__pos <= size()")]
    [InlineData(Gcc13 + "bits/unique_ptr.h:453: typename std::add_lvalue_reference<_Tp>::type std::unique_ptr<_Tp, _Dp>::operator*() const [with _Tp = int; _Dp = std::default_delete<int>; typename std::add_lvalue_reference<_Tp>::type = int&]: Assertion 'get() != pointer()' failed.",
        "bits/unique_ptr.h", 453, "std::unique_ptr::operator*", "get() != pointer()")]
    [InlineData(Gcc13 + "optional:477: constexpr _Tp& std::_Optional_base_impl<_Tp, _Dp>::_M_get() [with _Tp = int; _Dp = std::_Optional_base<int, true, true>]: Assertion 'this->_M_is_engaged()' failed.",
        "optional", 477, "std::_Optional_base_impl::_M_get()", "this->_M_is_engaged()")]
    [InlineData(Gcc13 + "array:202: constexpr std::array<_Tp, _Nm>::value_type& std::array<_Tp, _Nm>::operator[](size_type) [with _Tp = int; long long unsigned int _Nm = 3; reference = int&; size_type = long long unsigned int]: Assertion '__n < this->size()' failed.",
        "array", 202, "std::array::operator[]", "__n < this->size()")]
    [InlineData(Gcc15 + "bits/stl_vector.h:1263: std::vector<_Tp, _Alloc>::reference std::vector<_Tp, _Alloc>::operator[](size_type) [with _Tp = int; _Alloc = std::allocator<int>; reference = int&; size_type = long long unsigned int]: Assertion '__n < this->size()' failed.",
        "bits/stl_vector.h", 1263, "std::vector::operator[]", "__n < this->size()")]
    [InlineData(Gcc15 + "bits/stl_vector.h:1370: std::vector<_Tp, _Alloc>::reference std::vector<_Tp, _Alloc>::back() [with _Tp = int; _Alloc = std::allocator<int>; reference = int&]: Assertion '!this->empty()' failed.",
        "bits/stl_vector.h", 1370, "std::vector::back()", "!this->empty()")]
    [InlineData(Gcc15 + "optional:1186: constexpr _Tp& std::optional<_Tp>::operator*() & [with _Tp = int]: Assertion 'this->_M_is_engaged()' failed.",
        "optional", 1186, "std::optional::operator*", "this->_M_is_engaged()")]
    public void ACheckOfTheLibraryIsReadWithTheHeaderItIsInAndTheFunctionAsAProgramCallsIt(
        string printed, string header, int line, string function, string checkedCondition)
    {
        var parser = new CppLibraryCheckParser();
        var error = parser.Parse(Printed("Marks:", printed));

        Assert.Equal(90, parser.Detect([printed]));
        Assert.NotNull(error);
        Assert.Equal(CppLibraryCheckParser.LibraryCheck, error!.ExceptionType);
        Assert.Equal($"'{checkedCondition}' failed in {function}", error.Message);

        var stopped = Assert.Single(error.Frames);
        Assert.EndsWith(header, stopped.File!.Replace('\\', '/'), StringComparison.Ordinal);
        Assert.Equal((line, function), (stopped.Line ?? 0, stopped.Symbol));
    }

    /// <summary>The program's own assert is not the library's: neither the runtime's words nor glibc's name a library header.</summary>
    [Theory]
    [InlineData(@"Assertion failed: total(marks, 3) == 210, file C:\work\marks.c, line 14")]
    [InlineData("marks: marks.c:14: main: Assertion `total(marks, 3) == 210' failed.")]
    [InlineData("marks.cpp:14: int main(): Assertion 'total == 210' failed.")]
    public void AnAssertOfTheProgramsOwnIsNotTheLibrarys(string printed)
    {
        Assert.Equal(0, new CppLibraryCheckParser().Detect([printed]));
        Assert.Null(CppLibraryCheckParser.Read(printed));
    }

    [Fact]
    public void OfAllTheParsersTheLibrarysCheckIsTheOneThatReadsIt()
    {
        var error = new ParserRegistry().Parse(Printed(
            "Average: 75",
            Gcc15 + "bits/stl_vector.h:1346: std::vector<_Tp, _Alloc>::reference std::vector<_Tp, _Alloc>::front() [with _Tp = int; _Alloc = std::allocator<int>; reference = int&]: Assertion '!this->empty()' failed."));

        Assert.Equal(CppLibraryCheckParser.LibraryCheck, error?.ExceptionType);
        Assert.Equal("'!this->empty()' failed in std::vector::front()", error?.Message);
    }

    [Theory]
    [InlineData("std::function<_Res(_ArgTypes ...)>::result_type std::function<_Res(_ArgTypes ...)>::operator()(_ArgTypes ...) const", "std::function::operator()")]
    [InlineData("typename std::add_lvalue_reference<_Tp>::type std::unique_ptr<_Tp, _Dp>::operator->() const", "std::unique_ptr::operator->")]
    [InlineData("bool std::operator<(const pair<_T1, _T2>&, const pair<_T1, _T2>&)", "std::operator<")]
    [InlineData("an unexpected text", "an unexpected text")]
    public void AFunctionIsShownWithoutTheTypesItIsWrittenWith(string written, string shown) =>
        Assert.Equal(shown, CppLibraryCheckParser.ShortName(written));
}
