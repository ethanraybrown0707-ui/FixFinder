import java.util.*;
class Asked {
    static class Box { int code; boolean ready; Box left; int size() { return 1; } boolean isReady() { return ready; } }
    static int byText(String mode) {
        Box box = null;
        if (mode.equals("fast")) box = new Box();
        System.out.println("one");
        if (mode.equals("fast")) return box.size();
        return 0;
    }
    static int byOtherWay(String mode) {
        Box box = null;
        if ("fast".equals(mode)) box = new Box();
        System.out.println("one");
        if ("fast".equals(mode)) return box.size();
        return 0;
    }
    static int byFieldNumber(Box event) {
        Box box = null;
        if (event.code == 3) box = new Box();
        System.out.println("one");
        if (event.code == 3) return box.size();
        return 0;
    }
    static int byFieldTruth(Box event) {
        Box box = null;
        if (event.ready) box = new Box();
        System.out.println("one");
        if (event.ready) return box.size();
        return 0;
    }
    static int byFieldNothing(Box event) {
        Box box = null;
        if (event.left != null) box = new Box();
        System.out.println("one");
        if (event.left != null) return box.size();
        return 0;
    }
    static int byGetter(Box event) {
        Box box = null;
        if (event.isReady()) box = new Box();
        System.out.println("one");
        if (event.isReady()) return box.size();
        return 0;
    }
    static int byEmpty(String mode) {
        Box box = null;
        if (mode.isEmpty()) box = new Box();
        System.out.println("one");
        if (mode.isEmpty()) return box.size();
        return 0;
    }
    static int byList(List<String> names) {
        Box box = null;
        if (names.isEmpty()) box = new Box();
        System.out.println("one");
        if (names.isEmpty()) return box.size();
        return 0;
    }
    static int byTwo(Box one, Box two) {
        Box box = null;
        if (one == two) box = new Box();
        System.out.println("one");
        if (one == two) return box.size();
        return 0;
    }
    static int bySwitch(String mode) {
        Box box = null;
        switch (mode) { case "fast": box = new Box(); break; case "slow": break; }
        System.out.println("one");
        switch (mode) { case "fast": return box.size(); default: return 0; }
    }
    static int stillWrong(String mode) {
        Box box = null;
        if (mode.equals("fast")) box = new Box();
        if (mode.equals("slow")) return box.size();  // fails: null-used
        return 0;
    }
}
