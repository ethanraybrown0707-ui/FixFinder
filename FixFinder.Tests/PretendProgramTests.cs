namespace FixFinder.Tests;

/// <summary>A pretend program's batch file, written as the shell script that does the same.</summary>
public class PretendProgramTests
{
    [Fact]
    public void ABatchFilesLinesAreWrittenAsTheShellsOwn() =>
        Assert.Equal("""
            #!/bin/sh
            :
            if [ "$1" = '-p' ]; then
            printf '%s\n' 'strip'
            exit 0
            fi
            if [ "$1" = '--no-warnings' ]; then printf '%s\n' 'started' >> "$(dirname "$0")/started.txt"; fi
            printf '%s\n' 'This Node.js'\''s asked: '"$*"'' >&2
            while true; do
            :
            IFS= read -r asked || asked=
            if [ -z "$asked" ]; then exit 0; fi
            printf '%s\n' '{"line":2}'
            done
            "/usr/bin/node" "$@"

            """.ReplaceLineEndings("\n"), PretendProgram.AsAShellScript("""
            @echo off
            if "%~1"=="-p" (
              echo strip
              exit /b 0
            )
            if "%~1"=="--no-warnings" echo started>> "%~dp0started.txt"
            echo This Node.js's asked: %* 1>&2
            :next
            set "asked="
            set /p asked=
            if not defined asked exit /b 0
            echo {"line":2}
            goto next
            "/usr/bin/node" %*
            """));
}
