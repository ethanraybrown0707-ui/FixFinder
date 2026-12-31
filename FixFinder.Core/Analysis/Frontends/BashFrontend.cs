using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Frontends;

/// <summary>
/// Reads Bash scripts into the IR with a reader of Axiom's own: Bash keeps its tree to itself, and nothing of the script is run to
/// read it.
/// </summary>
public static class BashFrontend
{
    public static async Task<IrProgram> ReadAsync(IReadOnlyList<string> files, CancellationToken cancellationToken = default)
    {
        var problems = new List<string>();
        var functions = new List<IrFunction>();

        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string text;
            try
            {
                text = (await File.ReadAllTextAsync(file, cancellationToken)).Replace("\r\n", "\n");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                problems.Add($"{Path.GetFileName(file)}: {ex.Message}");
                continue;
            }

            if (BashScript.Read(text) is not { } script) problems.Add($"{Path.GetFileName(file)}: it cannot be read as Bash");
            else functions.AddRange(new BashReader(file, script).Read());
        }

        return ProgramStops.Lower(new IrProgram(SourceLanguage.Bash, files, [], functions, problems));
    }
}

/// <summary>The commands a script can be given that no script read in made: Bash's own, and those every Unix has.</summary>
internal static class BashCommands
{
    public static readonly IReadOnlySet<string> Known = new HashSet<string>(StringComparer.Ordinal)
    {
        // Bash's own.
        ":", ".", "[", "alias", "bg", "bind", "break", "builtin", "caller", "cd", "command", "compgen", "complete", "compopt", "continue", "declare", "dirs", "disown", "echo", "enable",
        "eval", "exec", "exit", "export", "false", "fc", "fg", "getopts", "hash", "help", "history", "jobs", "kill", "let", "local", "logout", "mapfile", "popd", "printf", "pushd",
        "pwd", "read", "readarray", "readonly", "return", "set", "shift", "shopt", "source", "suspend", "test", "times", "trap", "true", "type", "typeset", "ulimit", "umask",
        "unalias", "unset", "wait",

        // Programs, which run beside the script and can change none of its variables.
        "apt", "apt-get", "awk", "base64", "basename", "bash", "bc", "brew", "bunzip2", "bzip2", "cat", "chgrp", "chmod", "chown", "cksum", "clear", "cmp", "column", "comm", "cp", "curl", "cut",
        "date", "dd", "df", "diff", "dig", "dirname", "docker", "du", "egrep", "env", "expand", "expr", "fgrep", "file", "find", "fold", "free", "g++", "gawk", "gcc", "git", "grep", "groups",
        "gunzip", "gzip", "head", "hostname", "id", "install", "java", "javac", "join", "jq", "less", "ln", "ls", "make", "man", "md5sum", "mkdir", "mktemp", "more", "mv", "nano", "nc", "netstat",
        "nl", "node", "nohup", "npm", "nproc", "od", "openssl", "paste", "perl", "pgrep", "php", "ping", "pip", "pip3", "pkill", "printenv", "ps", "python", "python3", "readlink", "realpath",
        "rev", "rm", "rmdir", "rsync", "ruby", "scp", "sed", "seq", "sh", "sha1sum", "sha256sum", "shuf", "sleep", "sort", "split", "ssh", "stat", "stty", "su", "sudo", "sync", "systemctl",
        "tac", "tail", "tar", "tee", "time", "timeout", "touch", "tput", "tr", "tree", "tty", "uname", "unexpand", "uniq", "unzip", "uptime", "vi", "vim", "wc", "wget", "which", "who", "whoami",
        "xargs", "xz", "yes", "zip",

        // Programs a script is often written round.
        "ansible", "arp", "at", "aws", "az", "blkid", "busybox", "cal", "cargo", "certbot", "chpasswd", "chroot", "clang", "cmake", "composer", "convert", "cowsay", "crontab", "csplit", "dash",
        "dc", "dmesg", "dnf", "dotnet", "dpkg", "dpkg-query", "espeak", "factor", "fdisk", "ffmpeg", "figlet", "flock", "fortune", "gcloud", "gdb", "getconf", "getent", "getfacl", "go", "gpg",
        "gradle", "groupadd", "helm", "hexdump", "htop", "ifconfig", "inotifywait", "iostat", "ip", "iptables", "journalctl", "killall", "ksh", "kubectl", "last", "ldd", "locale", "locate", "logger",
        "lolcat", "lsb_release", "lsblk", "lscpu", "lsof", "mail", "mariadb", "mount", "mountpoint", "mvn", "mysql", "mysqldump", "nice", "nm", "nmap", "notify-send", "nslookup", "numfmt",
        "objdump", "pandoc", "passwd", "patch", "pg_dump", "pidof", "pmap", "pnpm", "pr", "psql", "rename", "renice", "route", "rpm", "rustc", "say", "screen", "sendmail", "service", "setfacl",
        "setsid", "sftp", "sha512sum", "shellcheck", "shred", "snap", "sqlite3", "ss", "ssh-add", "ssh-copy-id", "ssh-keygen", "stdbuf", "strace", "strings", "sum", "swapon", "sysctl", "terraform",
        "tmux", "top", "toilet", "tracepath", "traceroute", "truncate", "tsort", "ufw", "umount", "useradd", "userdel", "usermod", "users", "valgrind", "visudo", "vmstat", "w", "wall", "watch",
        "whereis", "whois", "write", "xdg-open", "xmllint", "xxd", "yarn", "yq", "yum", "zcat", "zgrep", "zsh", "zstd",
    };
}
