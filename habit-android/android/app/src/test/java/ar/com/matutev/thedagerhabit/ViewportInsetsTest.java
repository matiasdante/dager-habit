package ar.com.matutev.thedagerhabit;

import static org.junit.Assert.assertEquals;
import org.junit.Test;

public class ViewportInsetsTest {
    @Test
    public void appliesOnlyThePartOfTheKeyboardStillOverlappingTheViewport() {
        assertEquals(300, ViewportInsets.remainingBottom(800, 800, 300));
        assertEquals(130, ViewportInsets.remainingBottom(800, 630, 300));
        assertEquals(0, ViewportInsets.remainingBottom(800, 500, 300));
    }
}
