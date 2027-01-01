import java.util.ArrayList;
import java.util.List;

class Shop {
    final List<Integer> items = new ArrayList<>(List.of(1, 2));

    void take() {
        items.remove(0);
    }
}

class Emptied {
    static int served(List<Integer> waiting) {
        int served = 0;
        while (!waiting.isEmpty()) {
            served += waiting.get(0);
            waiting.subList(0, 1).clear();
        }
        return served;
    }

    static String cutAway(StringBuilder text) {
        while (text.length() > 0) {
            text.setLength(text.length() - 1);
        }
        return "[" + text + "]";
    }

    static int takenByTheShop(Shop shop) {
        List<Integer> items = shop.items;
        while (items.size() > 0) {
            shop.take();
        }
        return items.size();
    }

    static void dropTheFirst(List<Integer> prices) {
        prices.remove(0);
    }

    static int average(List<Integer> prices) {
        if (prices.isEmpty()) {
            return 0;
        }
        dropTheFirst(prices);
        int total = 0;
        for (int price : prices) {
            total += price;
        }
        return total / prices.size(); // fails: division-by-zero
    }

    public static void main(String[] args) {
        System.out.println(served(new ArrayList<>(List.of(1, 2))) + cutAway(new StringBuilder("ab")) + takenByTheShop(new Shop()));
        System.out.println(average(new ArrayList<>(List.of(1, 2))));
        System.out.println(average(new ArrayList<>(List.of(1))));
    }
}
