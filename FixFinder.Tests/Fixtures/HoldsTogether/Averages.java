import java.util.ArrayList;
import java.util.Arrays;
import java.util.Collections;
import java.util.List;
import java.util.Map;
import java.util.Objects;

class Averages {
    static int ofNothing(List<Integer> marks) {
        return marks.stream().mapToInt(mark -> mark).sum() / marks.size(); // fails: division-by-zero
    }

    static int ofNoPlaces(int[] marks) {
        return Arrays.stream(marks).sum() / marks.length; // fails: division-by-zero
    }

    static int keptFirst(List<Integer> marks) {
        int total = marks.stream().mapToInt(mark -> mark).sum();
        return total / marks.size(); // fails: division-by-zero
    }

    static int leftAfterTaking(List<Integer> marks) {
        marks.removeIf(mark -> mark < 3);
        return 12 / marks.size(); // fails: division-by-zero
    }

    static int askedFirst(List<Integer> marks) {
        if (marks == null || marks.isEmpty()) return 0;
        int total = marks.stream().mapToInt(mark -> mark).sum();
        return total / marks.size();
    }

    static int askedInPassing(List<Integer> marks) {
        return marks.isEmpty() ? 0 : marks.stream().mapToInt(mark -> mark).sum() / marks.size();
    }

    static int sortedFirst(List<Integer> marks) {
        if (marks.isEmpty()) throw new IllegalArgumentException("nothing to divide by");
        Collections.sort(marks);
        Collections.shuffle(marks);
        return 12 / marks.size();
    }

    static int placesSorted(int[] marks) {
        if (marks.length == 0) return 0;
        Arrays.sort(marks);
        return Arrays.stream(marks).sum() / marks.length;
    }

    static int bestFirst(List<Integer> marks) {
        int best = Collections.max(marks);
        return best / marks.size();
    }

    static int bestOfAStream(List<Integer> marks) {
        int best = marks.stream().mapToInt(mark -> mark).max().getAsInt();
        return best / marks.size();
    }

    static int nextFirst(List<Integer> marks) {
        int first = marks.iterator().next();
        return first / marks.size();
    }

    static int oneHasPassed(List<Integer> marks) {
        if (!marks.stream().anyMatch(mark -> mark > 50)) return 0;
        return marks.stream().mapToInt(mark -> mark).sum() / marks.size();
    }

    static int ofAMap(Map<String, Integer> marks) {
        if (marks.isEmpty()) return 0;
        int total = 0;
        for (int mark : marks.values()) total += mark;
        return total / marks.size();
    }

    static int checkedToBeThere(List<Integer> marks) {
        Objects.requireNonNull(marks);
        if (!marks.isEmpty()) {
            int total = 0;
            for (Integer mark : marks) total += mark;
            return total / marks.size();
        }
        return 0;
    }

    public static void main(String[] args) {
        List<Integer> marks = new ArrayList<>(List.of(70, 80));
        System.out.println(ofNothing(marks) + ofNoPlaces(new int[] { 1 }) + keptFirst(marks) + askedFirst(marks) + askedInPassing(marks) + sortedFirst(marks));
        System.out.println(placesSorted(new int[] { 2, 1 }) + bestFirst(marks) + bestOfAStream(marks) + nextFirst(marks) + oneHasPassed(marks) + ofAMap(Map.of("Ada", 90)));
        System.out.println(checkedToBeThere(marks) + leftAfterTaking(marks));
    }
}
