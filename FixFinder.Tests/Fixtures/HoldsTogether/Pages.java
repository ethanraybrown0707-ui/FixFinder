public class Pages {
    enum Kind { SMALL, LARGE, WIDE }
    static class Page { String title = ""; }
    static int draw(Kind kind, int rows) {
        Page small = null;
        Page large = null;
        int width = 0;
        switch (kind) {
            case SMALL: small = new Page(); break;
            case LARGE: large = new Page(); break;
            case WIDE: width = 4; break;
        }
        int total = 0;
        for (int row = 0; row < rows; row++) {
            if (kind == Kind.SMALL) total += small.title.length();
            else if (kind == Kind.LARGE) total += large.title.length();
            else if (kind == Kind.WIDE) total += 8 / width;
        }
        return total;
    }
    public static void main(String[] args) { System.out.println(draw(Kind.WIDE, 2)); }
}
