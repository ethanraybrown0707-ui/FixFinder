public class Inventory {
    static int average(int[] counts) {
        int total = 0;
        for (int count : counts) {
            total += count;
        }
        return total / counts.length;
    }

    static String label(String name) {
        if (name == "box") {
            return "B";
        }
        return name.trim();
    }

    static double ratio(int part, int whole) {
        double share = part / whole;
        return share;
    }

    static boolean inRange(int n) {
        return n > 0 || n < 10;
    }

    public static void main(String[] args) {
        int[] counts = {3, 4, 5};
        System.out.println(average(counts));
        System.out.println(average(new int[0]));
        String name = new String("box");
        System.out.println(label(name));
        System.out.println(ratio(1, 4));
        System.out.println(inRange(42));
        String padded = "  crate ";
        padded.trim();
        System.out.println(padded.length());
    }
}
