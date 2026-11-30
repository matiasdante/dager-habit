package ar.com.matutev.thedagerhabit;

import com.getcapacitor.JSObject;
import com.getcapacitor.Plugin;
import com.getcapacitor.PluginCall;
import com.getcapacitor.PluginMethod;
import com.getcapacitor.annotation.CapacitorPlugin;

@CapacitorPlugin(name = "Server")
public class ServerPlugin extends Plugin {
    @PluginMethod
    public void initialize(PluginCall call) {
        MainActivity activity = (MainActivity) getActivity();
        activity.runOnUiThread(() -> {
            String url = activity.savedAddress();
            call.resolve(new JSObject().put("url", url));
            if (url != null) activity.openServer(url, () -> {});
        });
    }

    @PluginMethod
    public void connect(PluginCall call) {
        String url;
        try {
            url = ServerAddress.normalize(call.getString("url", ""));
        } catch (IllegalArgumentException invalid) {
            call.reject("Ingresá la URL HTTPS de tu instancia, sin rutas ni parámetros.");
            return;
        }

        MainActivity activity = (MainActivity) getActivity();
        activity.runOnUiThread(() -> activity.openServer(url, () -> call.resolve(new JSObject().put("url", url))));
    }

    @PluginMethod
    public void resize(PluginCall call) {
        MainActivity activity = (MainActivity) getActivity();
        int height = call.getInt("height", 48);
        boolean expanded = call.getBoolean("expanded", false);
        activity.runOnUiThread(() -> {
            activity.resizeSelector(height, expanded);
            call.resolve();
        });
    }

    void showError(String message) {
        notifyListeners("connectionError", new JSObject().put("message", message));
    }
}
