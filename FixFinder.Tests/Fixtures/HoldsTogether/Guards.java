import helpers.Checks;
import java.util.List;

/** A guard whose call may never come back, beside one that prints and goes on. */
class Guards {
    static int first(List<String> items) {
        String chosen = null;
        for (String item : items) if (item.length() > 3) chosen = item;
        if (chosen == null) Checks.giveUp("none");
        return chosen.length();
    }

    static int byItsKind(List<String> items, int kind) {
        String chosen = null;
        switch (kind) {
            case 1: chosen = items.get(0); break;
            default: Checks.giveUp("no such kind"); break;
        }
        return chosen.length();
    }

    static int said(List<String> items) {
        String chosen = null;
        for (String item : items) if (item.length() > 3) chosen = item;
        if (chosen == null) System.out.println("none");
        return chosen.length();  // fails: null-used
    }

    static int noted(List<String> items, List<String> missing) {
        String chosen = null;
        for (String item : items) if (item.length() > 3) chosen = item;
        if (chosen == null) missing.add("chosen");
        return chosen.length();  // fails: null-used
    }
}
