package ar.com.matutev.thedagerhabit;

final class ViewportInsets {
    private ViewportInsets() {}

    static int remainingBottom(int windowHeight, int viewportBottom, int inset) {
        int alreadyResized = Math.max(0, windowHeight - viewportBottom);
        return Math.max(0, inset - alreadyResized);
    }
}
