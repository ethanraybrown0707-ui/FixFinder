public class Lookalikes {
    static int search(int[] ordered, int wanted) {
        int low = 0;
        int high = ordered.length - 1;
        while (low <= high) {
            int middle = (low + high) >>> 1;
            if (ordered[middle] < wanted) {
                low = middle + 1;
            } else if (ordered[middle] > wanted) {
                high = middle - 1;
            } else {
                return middle;
            }
        }
        return -1;
    }

    static int halves(int count) {
        int half = count / 2;
        return half;
    }

    static boolean digit(int n) {
        return n >= 0 && n < 10;
    }

    static int smallest(int[] values) {
        int min = values[0];
        for (int value : values) {
            if (value < min) {
                min = value;
            }
        }
        return min;
    }

    static String tidy(String text) {
        text = text.trim();
        return text.toUpperCase();
    }

    static boolean same(String first, String second) {
        return first.equals(second);
    }

    static int diagonal(int[][] grid) {
        int total = 0;
        for (int r = 0; r < grid.length; r++) {
            total += grid[r][r];
        }
        return total;
    }

    public static void main(String[] args) {
        System.out.println(search(new int[] {2, 4, 6, 8}, 8));
        System.out.println(search(new int[] {2, 4, 6, 8}, 5));
        System.out.println(halves(9));
        System.out.println(digit(7) + " " + digit(12));
        System.out.println(smallest(new int[] {8, 3, 5}));
        System.out.println(tidy("  ok "));
        System.out.println(same(new String("ok"), "ok"));
        System.out.println(diagonal(new int[][] {{1, 2}, {3, 4}}));
    }
}
