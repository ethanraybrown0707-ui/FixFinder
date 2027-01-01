import java.util.List;
class Counted {
    static long size(List<String> parts, Sink sink, boolean counts) {
        long total = 0;
        StringBuilder held = null;
        if (counts) {
            held = new StringBuilder();
        }
        for (String part : parts) {
            if (part.isEmpty() && counts) {
                held.setLength(0);
                return -1;
            }
            if (counts) {
                total += part.length();
            } else {
                sink.accept(part);
            }
        }
        if (counts) {
            total += held.length();
        }
        return total;
    }
    static long late(Sink sink, boolean counts) {
        StringBuilder held = null;
        if (counts) {
            held = new StringBuilder();
        } else {
            sink.accept("none");
        }
        return held.length();
    }
    static int plain(Sink sink, boolean loud) {
        StringBuilder held = null;
        if (loud) {
            sink.accept("loud");
        }
        return held.length(); // fails: null-used
    }
    static int both(Sink sink, boolean loud) {
        StringBuilder held = null;
        if (loud) {
            sink.accept("loud");
        } else {
            sink.refuse("quiet");
        }
        return held.length(); // fails: null-used
    }
}
