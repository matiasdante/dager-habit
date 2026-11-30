package ar.com.matutev.thedagerhabit;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertFalse;
import static org.junit.Assert.assertThrows;
import static org.junit.Assert.assertTrue;

import org.junit.Test;

public class ServerAddressTest {
    @Test
    public void normalizesRootHttpsUrl() {
        assertEquals("https://habit.example", ServerAddress.normalize(" HTTPS://Habit.Example:443/ "));
        assertEquals("https://habit.lan:8443", ServerAddress.normalize("https://habit.lan:8443"));
        assertEquals("https://[fd00::1]:8443", ServerAddress.normalize("https://[fd00::1]:8443/"));
    }

    @Test
    public void rejectsCredentialsAndUnexpectedUrlParts() {
        for (String input : new String[] {
            "", "habit.example", "http://habit.example", "file:///habit", "https://",
            "https://user:pass@habit.example", "https://habit.example/ajustes",
            "https://habit.example/?test", "https://habit.example/#test", "https://habit.example:65536",
            "https://habit.example:0", "https://habit.example\\@other.example/"
        }) {
            assertThrows(input, IllegalArgumentException.class, () -> ServerAddress.normalize(input));
        }
    }

    @Test
    public void restrictsNavigationToTheConfiguredOrigin() {
        String origin = "https://habit.example";
        assertTrue(ServerAddress.isSameOrigin("https://HABIT.example:443/ajustes?tab=access", origin));
        assertFalse(ServerAddress.isSameOrigin("http://habit.example/", origin));
        assertFalse(ServerAddress.isSameOrigin("https://habit.example:8443/", origin));
        assertFalse(ServerAddress.isSameOrigin("https://habit.example.other.example/", origin));
        assertFalse(ServerAddress.isSameOrigin("https://habit.example@other.example/", origin));
        assertFalse(ServerAddress.isSameOrigin("about:blank", origin));
    }
}
