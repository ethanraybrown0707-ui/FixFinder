import java.io.BufferedReader;
import java.io.FileReader;
import java.io.IOException;
import java.io.PrintWriter;
import java.util.ArrayList;
import java.util.HashMap;
import java.util.HashSet;
import java.util.List;
import java.util.Map;
import java.util.Set;

class Kept {
    static class Node {
        Node prev;
        Node next;
    }

    static class Diary implements AutoCloseable {
        private final PrintWriter closed;
        private final PrintWriter forgotten;
        private final PrintWriter handedOn;
        private final PrintWriter closedLater;
        private BufferedReader lines;

        Diary(String path) throws IOException {
            closed = new PrintWriter(path + ".1");
            forgotten = new PrintWriter(path + ".2"); // fails: resource-not-closed
            handedOn = new PrintWriter(path + ".3");
            closedLater = new PrintWriter(path + ".4");
            Runnable last = closedLater::close;
            last.run();
            finish(handedOn);
        }

        void reread(String path) throws IOException {
            lines = new BufferedReader(new FileReader(path));
        }

        String say(String line) throws IOException {
            if (forgotten != null) forgotten.println(line);
            closed.println(line);
            return lines.readLine();
        }

        static void finish(PrintWriter writer) {
            writer.close();
        }

        public void close() throws IOException {
            closed.close();
            if (lines != null) lines.close();
        }
    }

    private final int[] table = new int[16];

    int roomInItsOwn(int wanted) {
        int room = table.length;
        while (room < wanted) room <<= 1;
        return room;
    }

    static int roomInWhatIsGiven(int[] given, int wanted) {
        int room = given.length;
        while (room < wanted) room *= 2; // fails: loop-can-get-stuck
        return room;
    }

    static int setting(Map<String, Object> settings) {
        Integer size = (Integer) settings.get("size");
        if (size != null) return size;
        return 8;
    }

    static Node linked(Node[] all) {
        Node head = null, tail = null;
        for (Node each : all) {
            if ((each.prev = tail) == null)
                head = each;
            else
                tail.next = each;
            tail = each;
        }
        return head;
    }

    static void fail(String what) {
        throw new IllegalStateException(what);
    }

    static void fail(String what, int line) {
        fail(what + " on line " + line);
    }

    static int lengthOf(String name) {
        if (name == null) fail("no name", 3);
        return name.length();
    }

    static int zoneOf(String digits) {
        int zone = 0;
        for (int at = 0; at < digits.length(); at++) {
            int digit = Character.digit(digits.charAt(at), 10);
            if (digit < 0 || zone > Integer.MAX_VALUE / 10) return -1;
            zone = zone * 10 + digit;
            if (zone < 0) return -1;
        }
        return zone;
    }

    static int lettersIn(Map<String, String> names) {
        int letters = 0;
        for (String key : names.keySet()) {
            String name = names.get(key);
            letters += name.length();
        }
        return letters;
    }

    static int eitherLength(Map<String, String> names) {
        String first = names.get("first"), last = names.get("last");
        if (first == null && last == null) return 0;
        return first != null ? first.length() : last.length();
    }

    static int shareOfThoseKept(List<String> names) {
        List<String> kept = new ArrayList<>();
        names.forEach(kept::add);
        if (kept.size() == 0) return 1;
        return 10 / kept.size();
    }

    static int seenBefore(List<Integer> marks) {
        Set<Integer> seen = new HashSet<>();
        long fresh = marks.stream().filter(seen::add).count();
        return seen.isEmpty() ? 0 : (int) fresh / seen.size();
    }

    public static void main(String[] args) throws IOException {
        String path = java.nio.file.Files.createTempFile("diary", "").toString();
        try (Diary diary = new Diary(path)) {
            diary.reread(path);
            System.out.println(diary.say("hello"));
        }

        Map<String, Object> settings = new HashMap<>(Map.of("size", 3));
        System.out.println(new Kept().roomInItsOwn(40) + " " + roomInWhatIsGiven(new int[3], 20) + " " + setting(settings) + " " + setting(new HashMap<>()));
        Node[] all = { new Node(), new Node(), new Node() };
        System.out.println((linked(all) == all[0]) + " " + (all[1].next == all[2]) + " " + lengthOf("Ada") + " " + zoneOf("4712") + " " + zoneOf("99999999999"));
        System.out.println(lettersIn(Map.of("a", "Ada", "b", "Grace")) + " " + eitherLength(Map.of("last", "Hopper")) + " " + shareOfThoseKept(List.of("Ada", "Grace")) + " " + seenBefore(List.of(1, 1, 2)));
    }
}
