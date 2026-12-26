import java.util.ArrayList;
import java.util.List;

public class Library {
    private final List<String> titles = new ArrayList<>();

    void add(String title) {
        if (title != null && !title.isBlank()) {
            titles.add(title.trim());
        }
    }

    boolean has(String title) {
        for (String held : titles) {
            if (held.equals(title)) {
                return true;
            }
        }
        return false;
    }

    double averageLength() {
        if (titles.isEmpty()) {
            return 0.0;
        }
        int total = 0;
        for (String held : titles) {
            total += held.length();
        }
        return (double) total / titles.size();
    }

    public static void main(String[] args) {
        Library library = new Library();
        library.add("  Dune ");
        library.add("Emma");
        library.add("");
        System.out.println(library.has("Dune"));
        System.out.println(library.has("Ulysses"));
        System.out.println(library.averageLength());
    }
}
