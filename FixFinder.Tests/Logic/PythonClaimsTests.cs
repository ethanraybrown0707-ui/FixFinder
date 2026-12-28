using FixFinder.Core.LocalFixes;
using FixFinder.Core.Logic;
using Xunit;

namespace FixFinder.Tests.Logic;

/// <summary>
/// What a check says of Python has to be shown by the code. Each program left alone here has a shape once taken for a mistake
/// in Python's own library, where it is right; each one found beside them is the mistake the check is for.
/// </summary>
public sealed class PythonClaimsTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    private IReadOnlyList<LogicFinding> Found(string check, string code)
    {
        var path = Path.Combine(_temp.Path, check.Contains("test", StringComparison.Ordinal) || check.Contains("assert", StringComparison.Ordinal) ? "test_app.py" : "app.py");
        File.WriteAllText(path, code);
        return [.. LogicPatterns.Scan(SourceFile.Read(path)!).Where(finding => finding.PatternId == "logic-python-" + check)];
    }

    [Theory]
    [InlineData("attribute-not-set", "class Label:\n    def __init__(self, title):\n        self.title = title\n\n    def drawn(self):\n        return draw(\n            title=self.title,\n            wide=True)\n")]
    [InlineData("missing-f-prefix", "def trace(line, **k):\n    print(line.format(**k))\n\n\ndef show(k):\n    trace(\"keymap {k!r}\", k=k)\n")]
    [InlineData("missing-f-prefix", "class Greeting:\n    text = \"Hello {name}\"\n\n    def to(self, name):\n        return self.text.format(name=name)\n")]
    [InlineData("missing-f-prefix", "PLACES = {\n    'data': '{base}',\n}\n\n\ndef place(base):\n    return PLACES['data'].format(base=base)\n")]
    [InlineData("missing-f-prefix", "def said(level, place):\n    return (\n        \"level {level}, \"\n        \"place {place}\".format(level=level, place=place))\n")]
    [InlineData("missing-f-prefix", "def warn(name):\n    print(\"careful\")\n\n\nMESSAGE = \"{name} is old\"\nwarn(MESSAGE)\n")]
    [InlineData("test-checks-nothing", "import unittest\n\n\nclass KeyTests(unittest.TestCase):\n    def test_keys(self):\n        eq = self.assertEqual\n        eq(keys(), ['a'])\n")]
    [InlineData("method-not-called", "for group in groups:\n    if group.title in titles:\n        print(group.title)\n")]
    [InlineData("method-not-called", "def visit(node):\n    if node.upper:\n        visit(node.upper)\n")]
    [InlineData("built-never-read", "def usage(parts, wide):\n    lines = parts\n    if wide:\n        lines = []\n        lines.extend(parts)\n    return '\\n'.join(lines)\n")]
    [InlineData("built-never-read", "class Printer:\n    def printed(self, value):\n        return self._ways.get(type(value))\n\n    _ways = {}\n    _ways[dict] = 'a dictionary'\n")]
    [InlineData("misspelt-name", "import ctypes\nFLOAT = ctypes.c_float\nPFLOAT = ctypes.POINTER(FLOAT)\nprint(FLOAT)\n")]
    [InlineData("endless-while-true", "def counted():\n    n = 0\n    while True:\n        yield n\n        n += 1\n")]
    [InlineData("endless-while-true", "def emptied(items):\n    try:\n        while True:\n            items.pop()\n    except IndexError:\n        pass\n")]
    [InlineData("assertion-swallowed", "def version():\n    try:\n        text = ask()\n        assert text is not None\n    except AssertionError:\n        return None\n    return text\n")]
    [InlineData("taken-from-empty", "def drained(queue):\n    while True:\n        try:\n            item = queue.pop()\n        except IndexError:\n            break\n        print(item)\n")]
    [InlineData("best-overwritten", "def read(self, amt, max_length):\n    while len(self.data) < amt:\n        if max_length > 3:\n            self.decode(\n                max_length=amt - len(self.data),\n            )\n")]
    [InlineData("result-discarded", "def kept(line):\n    line = str(line)\n    results.append(\n        line.rstrip()\n    )\n")]
    [InlineData("or-before-in", "def allowed(qop):\n    if qop == \"auth\" or \"auth\" in qop.split(\",\"):\n        return True\n    return False\n")]
    [InlineData("or-before-in", "assert kind != 'genexpr' or '.0' not in names\n")]
    [InlineData("modified-while-looping", "class Jar:\n    def expire(self):\n        for cookie in self:\n            if cookie.old:\n                self.clear(cookie.name)\n")]
    [InlineData("modified-while-looping", "def expanded(names):\n    for name in names:\n        if name.startswith('@'):\n            names = []\n            for line in open(name):\n                names.append(line)\n")]
    [InlineData("list-shared", "def other():\n    args = []\n    args.append(1)\n    return args\n\n\ndef key(args, more):\n    key = args\n    key[0] = more\n    return args, key\n")]
    [InlineData("range-len-loop", "def first_mark(line):\n    for at in range(len(line)):\n        if line[at] not in ' \\t':\n            break\n    return at\n")]
    [InlineData("iterator-used-twice", "def shown(markers, first):\n    inner = (str(marker) for marker in markers)\n    if first:\n        return ' '.join(inner)\n    else:\n        return '(' + ' '.join(inner) + ')'\n")]
    [InlineData("iterator-used-twice", "def shown(markers, first):\n    inner = (str(marker) for marker in markers)\n    if first:\n        return ' '.join(inner)\n    return ','.join(inner)\n")]
    [InlineData("iterator-used-twice", "def one(items):\n    found = (item for item in items)\n    return list(found)\n\n\ndef two(found):\n    return list(found)\n")]
    [InlineData("is-literal", "SUPPRESS = '==SUPPRESS=='\nusage = ''\nif usage is not SUPPRESS:\n    print(usage)\n")]
    [InlineData("file-not-closed", "def resolved(source, name):\n    f = open(name, 'rb')\n    source.setByteStream(f)\n")]
    [InlineData("assert-with-expected", "def told(outcome):\n    assert False, (\"unknown outcome\", outcome)\n")]
    [InlineData("unreachable-code", "def page(title):\n    return \"\"\"\n    <h1>%s</h1>\n    \"\"\" % (title,)\n")]
    [InlineData("test-class-not-testcase", "import unittest\n\n\nclass Shared:\n    def test_size(self):\n        self.assertEqual(self.made().size, 1)\n\n\nclass ListTests(Shared, unittest.TestCase):\n    def made(self):\n        return List()\n")]
    [InlineData("pytest-class-not-collected", "import pytest\n\n\nclass Shared:\n    def test_size(self):\n        assert self.made().size == 1\n\n\nclass TestList(Shared):\n    def made(self):\n        return List()\n")]
    [InlineData("reset-in-loop", "def drawn(rows):\n    for row in rows:\n        x = 0\n        for cell in row:\n            x += cell\n        put(row, wide=x)\n    x = 5\n    return x\n")]
    [InlineData("print-instead-of-return", "class Archive:\n    def list(self):\n        print('names')\n\n    def names(self):\n        return self.sorted_from(list(self.held))\n")]
    [InlineData("or-constant", "def told(run):\n    return \"Ran %d test%s\" % (run, run != 1 and \"s\" or \"\")\n")]
    [InlineData("not-found-as-position", "def after(text):\n    if text:\n        return 1\n    return -1\n\n\ndef read(rawdata, c):\n    if c == '[':\n        j = after(rawdata)\n    else:\n        raise ValueError(rawdata[j])\n    if j < 0:\n        return None\n    return rawdata[j]\n")]
    [InlineData("map-never-run", "def named(extras):\n    return frozenset(\n        map(cleaned, extras)\n    )\n")]
    [InlineData("returns-nothing-sometimes", "def told(place, spec):\n    if spec == 'auto':\n        spec = 'seconds'\n    try:\n        shape = SHAPES[spec]\n    except KeyError:\n        raise ValueError('unknown')\n    else:\n        return shape.format(place)\n")]
    [InlineData("returns-nothing-sometimes", "def found(name, known):\n    if name not in known:\n        return look(name)\n    else:\n        try:\n            spec = known[name].spec\n        except AttributeError:\n            raise ValueError(name)\n        else:\n            return spec\n")]
    [InlineData("shadowed-builtin", "add_option(\n    '--type',\n    type=int,\n)\nprint(type(3))\n")]
    [InlineData("shadowed-builtin", "def kept(filter, items):\n    return [item for item in items if filter(item)]\n")]
    [InlineData("shadowed-builtin", "class Row:\n    id = 0\n    type = 'row'\n")]
    [InlineData("attribute-not-set", "class Memo:\n    def __init__(self):\n        self.memo = {}\n\n    def clear(self):\n        memo = self.memo\n        kept = self.memo = {}\n")]
    [InlineData("missing-f-prefix", "def bound(name):\n    raise TypeError('missing: {name!r}'. \\\n                    format(name=name))\n")]
    [InlineData("misspelt-name", "class Handler:\n    def http_request(self):\n        return 1\n\n    http_request = checked(http_request)\n    https_request = http_request\n")]
    [InlineData("list-shared", "def said(source):\n    message = ['no section']\n    if source is None:\n        msg = message\n    else:\n        msg = ['in ', source]\n        msg.insert(0, 'Section ')\n    return msg, message\n")]
    [InlineData("best-overwritten", "def nearest(words, wanted):\n    best_distance = 99\n    suggestion = None\n    for word in words:\n        distance = apart(word, wanted)\n        if not suggestion or distance < best_distance:\n            suggestion = word\n            best_distance = distance\n    return suggestion\n")]
    [InlineData("best-overwritten", "def split(pieces, limits):\n    maxlen = next(limits)\n    length = 0\n    for piece in pieces:\n        length += len(piece)\n        if length > maxlen:\n            maxlen = next(limits) - 1\n            length = 0\n")]
    [InlineData("test-checks-nothing", "import unittest\n\n\nclass FetchTests(unittest.TestCase):\n    def fetched(self, line):\n        self.assertEqual(fetch(), line)\n\n    def test_fetch(self):\n        check = self.fetched\n        check('one')\n")]
    [InlineData("file-not-closed", "def dumped(path, text):\n    f = open(path, 'w')\n    f.write(text)\n    _sync_close(f)\n")]
    [InlineData("file-not-closed", "def opened(path):\n    f = open(path)\n    return addinfo(f, path)\n")]
    [InlineData("returns-nothing-sometimes", "def split(path):\n    if '/' in path and (\n        path.find('/') < 9\n    ):\n        return path.split('/')\n    else:\n        return [path]\n")]
    [InlineData("returns-nothing-sometimes", "def rounded(digits, place):\n    if halfway(digits, place) and \\\n            (place == 0 or digits[place - 1] in '02468'):\n        return -1\n    else:\n        return up(digits, place)\n")]
    [InlineData("returns-nothing-sometimes", "def run(path):\n    if path is None:\n        return 0\n    try:\n        with made(path) as first, \\\n             made(path):\n            return first\n    finally:\n        put_back(path)\n")]
    [InlineData("is-literal", "def counted(self, value):\n    return sum(1 for v in self if v is value or v == value)\n\n\ndef first():\n    v = 1\n    value = 'a'\n    return v, value\n")]
    [InlineData("is-literal", "def shown(value, missing):\n    if value is missing:\n        return 0\n    return 1\n\n\nmissing = ''\nvalue = 3\nprint(shown(value, missing))\n")]
    [InlineData("print-instead-of-return", "class Shop:\n    def report(self):\n        print('shop')\n\n\nclass Till:\n    def report(self):\n        return 3\n\n    def shown(self):\n        return self.report() + 1\n")]
    [InlineData("print-instead-of-return", "def report():\n    print('shop')\n\n\ndef shown(report):\n    return report() + 1\n")]
    [InlineData("result-discarded", "def named():\n    b = 'A'\n    return b\n\n\ndef drawn(page):\n    b = page.button('Close')\n    b.lower()\n")]
    [InlineData("wrong-list", "def shown(tests):\n    for test in tests:\n        print(test)\n    for string in tests:\n        print(string)\n\n\ndef other():\n    strings = []\n    return strings\n")]
    [InlineData("print-instead-of-return", "class Shop:\n    def chosen(self):\n        print(\"\"\"\n1. Add\n2. Quit\n\"\"\")\n        choice = input()\n        return choice\n\n    def run(self):\n        wanted = self.chosen()\n        return wanted\n")]
    [InlineData("print-instead-of-return", "def chosen():\n    print(\"\"\"\n1. Add\n2. Quit\n\"\"\")\n    choice = input()\n    return choice\n\n\nwanted = chosen()\n")]
    [InlineData("returns-nothing-sometimes", "def page(name):\n    if not name:\n        return ''\n    text = \"\"\"\nHello\n\"\"\"\n    return text + name\n")]
    [InlineData("returns-nothing-sometimes", "def total(marks):\n    if not marks:\n        return 0\n    added = sum(marks)\n#    print(added)\n    return added\n")]
    [InlineData("built-never-read", "def listed(names):\n    lines = []\n    for name in names:\n        lines.append(name)\n    print(\"\"\"\nNames\n\"\"\")\n    return lines\n")]
    public void WhatTheCodeShowsToBeRightIsLeftAlone(string check, string code) => Assert.Empty(Found(check, code));

    [Theory]
    [InlineData("attribute-not-set", "class Counter:\n    def __init__(self):\n        self.count = 0\n\n    def add(self):\n        count = self.count + 1\n", 6, "`self.count` is never changed")]
    [InlineData("missing-f-prefix", "def greet(name):\n    return \"Hello {name}\"\n\n\nprint(greet('Ann'))\n", 2, "prints the braces")]
    [InlineData("missing-f-prefix", "def fail(name):\n    raise ValueError(\"no {name} here\")\n", 2, "prints the braces")]
    [InlineData("test-checks-nothing", "import unittest\n\n\nclass KeyTests(unittest.TestCase):\n    def test_keys(self):\n        keys()\n", 5, "asserts nothing")]
    [InlineData("method-not-called", "title = input()\nif title.upper == 'YES':\n    print(1)\n", 2, "`title.upper` without brackets")]
    [InlineData("method-not-called", "def shouted(word: str):\n    return word.upper\n", 2, "the method itself")]
    [InlineData("built-never-read", "def usage(parts):\n    lines = []\n    lines.extend(parts)\n    print('done')\n", 2, "filled but never read")]
    [InlineData("misspelt-name", "total = 0\nfor mark in [5, 10]:\n    totl = total + mark\nprint(total)\n", 3, "totl is given a value")]
    [InlineData("endless-while-true", "def ask():\n    while True:\n        print('again')\n", 2, "can end it")]
    [InlineData("assertion-swallowed", "import unittest\n\n\nclass AddTests(unittest.TestCase):\n    def test_add(self):\n        try:\n            self.assertEqual(1 + 1, 3)\n        except Exception:\n            print('no')\n", 8, "this except catches it")]
    [InlineData("taken-from-empty", "def found(queue, wanted):\n    while True:\n        item = queue.pop()\n        if item == wanted:\n            return item\n", 3, "nothing asks whether `queue` is empty")]
    [InlineData("result-discarded", "name = input()\nname.strip()\n", 2, "nothing keeps it")]
    [InlineData("or-before-in", "word = input()\nif \"a\" or \"e\" in word:\n    print('vowel')\n", 2, "or is worked out last")]
    [InlineData("modified-while-looping", "names = ['a', 'b']\nfor name in names:\n    names.remove(name)\n", 3, "removes from `names`")]
    [InlineData("list-shared", "def kept():\n    marks = [70, 80]\n    backup = marks\n    marks.append(90)\n    return marks, backup\n", 3, "does not copy the list")]
    [InlineData("range-len-loop", "def shown(names):\n    for i in range(len(names)):\n        print(names[i])\n", 2, "loop over the items")]
    [InlineData("iterator-used-twice", "def shown(items):\n    kept = (item for item in items)\n    if len(items) > 3:\n        print(sum(kept))\n    return list(kept)\n", 2, "line 4 reads all of it, and line 5 gets nothing")]
    [InlineData("file-not-closed", "def saved(text):\n    f = open('a.txt', 'w')\n    f.write(text)\n", 2, "never closed")]
    [InlineData("assert-with-expected", "def test_pair():\n    assert pair(), (3, 4)\n", 2, "never compared")]
    [InlineData("unreachable-code", "def page(title):\n    return title\n    print('drawn')\n", 3, "can never run")]
    [InlineData("test-class-not-testcase", "import unittest\n\n\nclass ListTests:\n    def test_size(self):\n        self.assertEqual(1, 1)\n", 4, "not a TestCase")]
    [InlineData("reset-in-loop", "for mark in [1, 2]:\n    total = 0\n    total += mark\nprint(total)\n", 2, "set back to 0")]
    [InlineData("or-constant", "n = 3\nif n == 1 or 2:\n    print('small')\n", 2, "does not compare `n` with 2")]
    [InlineData("map-never-run", "names = ['a']\nmap(print, names)\n", 2, "never run")]
    [InlineData("file-not-closed", "def saved(text):\n    f = open('a.txt', 'w')\n    f.write(text)\n\n\ndef read():\n    f = open('a.txt')\n    f.close()\n", 2, "never closed")]
    [InlineData("range-len-loop", "def shown(names):\n    for i in range(len(names)):\n        print(names[i])\n\n\ndef other(kept):\n    for name in kept:\n        item = name\n    return item\n", 2, "loop over the items")]
    [InlineData("range-len-loop", "page = \"\"\"a \\\"\"\" b\n\"\"\"\n\n\ndef shown(names):\n    for i in range(len(names)):\n        print(names[i])\n", 6, "loop over the items")]
    [InlineData("returns-nothing-sometimes", "def read(name):\n    if name:\n        try:\n            return open(name).read()\n        except OSError:\n            print('no file')\n    else:\n        return ''\n", 1, "one of its branches finishes without a return")]
    [InlineData("shadowed-builtin", "def counted(items):\n    sum = 0\n    for item in items:\n        sum += item\n    return sum(items)\n", 2, "on line 5 fails")]
    [InlineData("shadowed-builtin", "def longest(list):\n    list.append(3)\n    return list(range(3))\n", 1, "on line 3 fails")]
    [InlineData("shadowed-builtin", "def tokens(path):\n    next = iter(path).__next__\n    return next()\n", 2, "hides it for the rest of the function")]
    [InlineData("best-overwritten", "def longest_run(marks):\n    longest = 0\n    length = 0\n    for mark in marks:\n        if longest > 9:\n            print(longest)\n        length = length + 1 if mark else 0\n        if length > 2:\n            longest = length\n    return longest\n", 9, "the answer can come out wrong")]
    [InlineData("print-instead-of-return", "class Shop:\n    def total(self):\n        print(3)\n\n    def twice(self):\n        return self.total() * 2\n", 2, "never returns it")]
    [InlineData("is-literal", "def same():\n    typed = input()\n    wanted = 'yes'\n    return typed is wanted\n", 4, "the same object")]
    [InlineData("print-instead-of-return", "def total(marks):\n    print(sum(marks))\n\n\ndef half(marks):\n    return total(marks) / 2\n", 1, "never returns it")]
    [InlineData("result-discarded", "def cleaned():\n    name = input()\n    name.strip()\n    return name\n", 3, "nothing keeps it")]
    [InlineData("wrong-list", "def shown(tests, strings):\n    for test in tests:\n        print(test)\n    for string in tests:\n        print(string)\n", 4, "the file has `strings`")]
    [InlineData("shadowed-builtin", "def named():\n    id = 3\n    return id\n", 2, "for the rest of the function")]
    public void TheMistakeItIsForIsStillFound(string check, string code, int line, string said)
    {
        var finding = Assert.Single(Found(check, code));
        Assert.Equal(line, finding.Line);
        Assert.Contains(said, finding.Message, StringComparison.Ordinal);
    }

    /// <summary>Renaming a variable changes its own function's lines, and no name a call has for what it is handed.</summary>
    [Fact]
    public void AVariableRenamedLeavesOtherFunctionsAndTheNamesOfACallAlone()
    {
        const string code = "def made(kind):\n    list = [3, 1]\n    show(list, list=list)\n    return list\n\n\ndef other(list):\n    return list\n";

        var finding = Assert.Single(Found("shadowed-builtin", code));

        Assert.Equal("def made(kind):\n    items = [3, 1]\n    show(items, list=items)\n    return items\n\n\ndef other(list):\n    return list",
            string.Join('\n', finding.Fix!.ApplyTo(SourceFile.Read(finding.Fix.File)!)!).TrimEnd());
    }
}
