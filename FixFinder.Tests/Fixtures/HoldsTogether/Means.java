import java.util.List;

class Means {
    static int ofPrices(List<Integer> prices) {
        var total = 0;
        for (var price : prices) {
            total += price;
        }
        return total / prices.size(); // fails: division-by-zero
    }

    static int guarded(int[] prices) {
        if (prices.length == 0) {
            return 0;
        }
        var total = 0;
        for (var price : prices) {
            total += price;
        }
        return total / prices.length;
    }

    static double inFull(List<Integer> prices) {
        var total = 0.0;
        for (var price : prices) {
            total += price;
        }
        return total / prices.size();
    }

    public static void main(String[] args) {
        System.out.println(guarded(new int[0]) + " " + inFull(List.of()));
        System.out.println(ofPrices(List.of()));
    }
}
