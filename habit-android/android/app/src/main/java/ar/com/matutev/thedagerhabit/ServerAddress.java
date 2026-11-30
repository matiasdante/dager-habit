package ar.com.matutev.thedagerhabit;

import java.net.URI;
import java.util.Locale;

final class ServerAddress {
    static String normalize(String input) {
        URI uri = URI.create(input.trim());
        String origin = origin(uri);
        String path = uri.getRawPath();
        if (origin == null || (!path.isEmpty() && !path.equals("/")) || uri.getRawQuery() != null || uri.getRawFragment() != null) {
            throw new IllegalArgumentException("Ingresá la URL HTTPS de tu instancia, sin rutas ni parámetros.");
        }
        return origin;
    }

    static boolean isSameOrigin(String url, String expectedOrigin) {
        if (expectedOrigin == null) return false;
        try {
            return expectedOrigin.equals(origin(URI.create(url)));
        } catch (IllegalArgumentException malformed) {
            return false;
        }
    }

    private static String origin(URI uri) {
        int port = uri.getPort();
        String host = uri.getHost();
        if (!"https".equalsIgnoreCase(uri.getScheme()) || host == null || uri.getRawUserInfo() != null || port == 0 || port > 65535) {
            return null;
        }
        return "https://" + host.toLowerCase(Locale.ROOT) + (port == -1 || port == 443 ? "" : ":" + port);
    }

    private ServerAddress() {}
}
