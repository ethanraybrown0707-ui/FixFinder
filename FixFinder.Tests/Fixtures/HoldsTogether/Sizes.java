/** Every value of an enum is one of its cases, so one asked after each of them has been one of them. */
class Sizes {
    enum Size { SMALL, LARGE }

    static int allOfThem(Size size) {
        String label = null;
        switch (size) {
            case SMALL: label = "small"; break;
            case LARGE: label = "large"; break;
        }
        return label.length();
    }

    static int byArrows(Size size) {
        String label = null;
        switch (size) {
            case SMALL -> label = "small";
            case LARGE -> label = "large";
        }
        return label.length();
    }

    static int afterNull(Size size) {
        if (size == null) return 0;
        String label = null;
        if (size == Size.SMALL) label = "small";
        else if (size == Size.LARGE) label = "large";
        return label.length();
    }

    static int oneLeftOut(Size size) {
        String label = null;
        switch (size) {
            case SMALL: label = "small"; break;
        }
        return label.length();  // fails: null-used
    }

    static int orNull(Size size) {
        String label = null;
        if (size == Size.SMALL) label = "small";
        else if (size == Size.LARGE) label = "large";
        return label.length();  // fails: null-used
    }
}
