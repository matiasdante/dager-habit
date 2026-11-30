package ar.com.matutev.thedagerhabit;

import android.Manifest;
import android.content.ActivityNotFoundException;
import android.content.Intent;
import android.content.SharedPreferences;
import android.content.pm.PackageManager;
import android.graphics.Color;
import android.net.Uri;
import android.os.Bundle;
import android.view.View;
import android.view.ViewGroup;
import android.webkit.CookieManager;
import android.webkit.PermissionRequest;
import android.webkit.ValueCallback;
import android.webkit.WebChromeClient;
import android.webkit.WebResourceError;
import android.webkit.WebResourceRequest;
import android.webkit.WebResourceResponse;
import android.webkit.WebSettings;
import android.webkit.WebView;
import android.webkit.WebViewClient;
import android.widget.LinearLayout;
import androidx.activity.OnBackPressedCallback;
import androidx.activity.result.ActivityResultLauncher;
import androidx.activity.result.contract.ActivityResultContracts;
import androidx.core.content.ContextCompat;
import androidx.core.graphics.Insets;
import androidx.core.splashscreen.SplashScreen;
import androidx.core.view.ViewCompat;
import androidx.core.view.WindowCompat;
import androidx.core.view.WindowInsetsCompat;
import com.getcapacitor.BridgeActivity;
import java.util.Arrays;
import java.util.List;

public class MainActivity extends BridgeActivity {
    private static final int SHELL = Color.rgb(24, 61, 52);
    private static final List<String> SIGNED_IN_SCREENS = Arrays.asList(
        "Hoy | The Dager Habit", "Biblioteca | The Dager Habit", "Ajustes | The Dager Habit",
        "Leer | The Dager Habit", "Repaso | The Dager Habit"
    );

    private LinearLayout layout;
    private WebView selector;
    private WebView remote;
    private String origin;
    private int selectorHeight = 48;
    private boolean failed;
    private PermissionRequest pendingCamera;
    private ValueCallback<Uri[]> pendingFile;
    private final ActivityResultLauncher<String> cameraPermission = registerForActivityResult(
        new ActivityResultContracts.RequestPermission(), granted -> {
            PermissionRequest request = pendingCamera;
            if (request == null) return;
            pendingCamera = null;
            if (granted) request.grant(new String[] { PermissionRequest.RESOURCE_VIDEO_CAPTURE });
            else request.deny();
        }
    );
    private final ActivityResultLauncher<Intent> filePicker = registerForActivityResult(
        new ActivityResultContracts.StartActivityForResult(),
        result -> finishFilePicker(WebChromeClient.FileChooserParams.parseResult(result.getResultCode(), result.getData()))
    );

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        SplashScreen.installSplashScreen(this);
        registerPlugin(ServerPlugin.class);
        super.onCreate(savedInstanceState);
        if (getBridge() == null) return;

        selector = getBridge().getWebView();
        ((ViewGroup) selector.getParent()).removeView(selector);
        selector.setBackgroundColor(SHELL);

        layout = new LinearLayout(this);
        layout.setOrientation(LinearLayout.VERTICAL);
        layout.setBackgroundColor(SHELL);
        layout.addView(selector, new LinearLayout.LayoutParams(-1, 0, 1));
        setContentView(layout);
        WindowCompat.setDecorFitsSystemWindows(getWindow(), false);
        ViewCompat.setOnApplyWindowInsetsListener(layout, (view, windowInsets) -> {
            Insets insets = windowInsets.getInsets(
                WindowInsetsCompat.Type.systemBars() | WindowInsetsCompat.Type.displayCutout() | WindowInsetsCompat.Type.ime()
            );
            view.setPadding(insets.left, insets.top, insets.right, insets.bottom);
            return WindowInsetsCompat.CONSUMED;
        });
        ViewCompat.requestApplyInsets(layout);

        getOnBackPressedDispatcher().addCallback(this, new OnBackPressedCallback(true) {
            @Override
            public void handleOnBackPressed() {
                if (remote != null && !failed && remote.canGoBack()) remote.goBack();
                else finish();
            }
        });
    }

    String savedAddress() {
        return preferences().getString("origin", null);
    }

    private SharedPreferences preferences() {
        return getSharedPreferences("server", MODE_PRIVATE);
    }

    void openServer(String url, Runnable ready) {
        String previous = savedAddress();
        origin = url;
        failed = false;
        disposeRemote();
        WebView view = new WebView(this);
        remote = view;
        view.setId(View.generateViewId());
        view.setBackgroundColor(SHELL);
        view.getSettings().setJavaScriptEnabled(true);
        view.getSettings().setDomStorageEnabled(true);
        view.getSettings().setAllowFileAccess(false);
        view.getSettings().setAllowContentAccess(false);
        view.getSettings().setMixedContentMode(WebSettings.MIXED_CONTENT_NEVER_ALLOW);
        CookieManager cookies = CookieManager.getInstance();
        cookies.setAcceptThirdPartyCookies(view, false);
        view.setWebViewClient(new ServerClient());
        view.setWebChromeClient(new ServerChrome());
        layout.addView(view, new LinearLayout.LayoutParams(-1, 0, 1));
        selector.setVisibility(View.VISIBLE);
        resizeSelector(selectorHeight);

        Runnable load = () -> {
            if (remote != view) return;
            preferences().edit().putString("origin", url).apply();
            ready.run();
            view.loadUrl(url);
        };
        // Cookies are scoped by host, so a different port also starts without the old session.
        if (previous != null && !previous.equals(url)) {
            cookies.removeAllCookies(removed -> {
                cookies.flush();
                load.run();
            });
        } else {
            load.run();
        }
    }

    void resizeSelector(int height) {
        selectorHeight = Math.max(48, height);
        if (remote == null || failed) {
            selector.setLayoutParams(new LinearLayout.LayoutParams(-1, 0, 1));
        } else {
            int pixels = Math.round(selectorHeight * getResources().getDisplayMetrics().density);
            selector.setLayoutParams(new LinearLayout.LayoutParams(-1, pixels));
        }
    }

    private void connectionError(WebView view, String message) {
        if (view != remote || failed) return;
        failed = true;
        view.stopLoading();
        view.setVisibility(View.GONE);
        selector.setVisibility(View.VISIBLE);
        resizeSelector(selectorHeight);
        ((ServerPlugin) getBridge().getPlugin("Server").getInstance()).showError(message);
    }

    private void disposeRemote() {
        finishFilePicker(null);
        if (pendingCamera != null) {
            pendingCamera.deny();
            pendingCamera = null;
        }
        if (remote == null) return;
        WebView previous = remote;
        remote = null;
        previous.stopLoading();
        layout.removeView(previous);
        previous.destroy();
    }

    private void finishFilePicker(Uri[] files) {
        if (pendingFile == null) return;
        ValueCallback<Uri[]> callback = pendingFile;
        pendingFile = null;
        callback.onReceiveValue(files);
    }

    @Override
    public void onDestroy() {
        disposeRemote();
        super.onDestroy();
    }

    // Only the packaged selector has a Capacitor bridge. The instance runs in this plain WebView.
    private class ServerClient extends WebViewClient {
        @Override
        public boolean shouldOverrideUrlLoading(WebView view, WebResourceRequest request) {
            if (!request.isForMainFrame()) return false;
            if (ServerAddress.isSameOrigin(request.getUrl().toString(), origin)) return false;
            if (request.isRedirect()) connectionError(view, "El servidor intentó abrir otra dirección. Ingresá la URL HTTPS final.");
            return true;
        }

        @Override
        public void onPageStarted(WebView view, String url, android.graphics.Bitmap favicon) {
            if (!ServerAddress.isSameOrigin(url, origin)) {
                connectionError(view, "El servidor intentó abrir otra dirección. Ingresá la URL HTTPS final.");
            }
        }

        @Override
        public void onReceivedError(WebView view, WebResourceRequest request, WebResourceError error) {
            if (request.isForMainFrame()) {
                connectionError(view, "No pudimos conectar. Revisá la URL, tu conexión y el certificado del servidor.");
            }
        }

        @Override
        public void onReceivedHttpError(WebView view, WebResourceRequest request, WebResourceResponse response) {
            if (request.isForMainFrame()) {
                connectionError(view, "El servidor respondió con un error. Revisá la URL o volvé a intentar.");
            }
        }
    }

    private class ServerChrome extends WebChromeClient {
        @Override
        public void onReceivedTitle(WebView view, String title) {
            if (view == remote && !failed) {
                selector.setVisibility(SIGNED_IN_SCREENS.contains(title) ? View.GONE : View.VISIBLE);
            }
        }

        @Override
        public void onPermissionRequest(PermissionRequest request) {
            String[] resources = request.getResources();
            if (pendingCamera != null || !ServerAddress.isSameOrigin(request.getOrigin().toString(), origin)
                || resources.length != 1 || !PermissionRequest.RESOURCE_VIDEO_CAPTURE.equals(resources[0])) {
                request.deny();
            } else if (ContextCompat.checkSelfPermission(MainActivity.this, Manifest.permission.CAMERA) == PackageManager.PERMISSION_GRANTED) {
                request.grant(resources);
            } else {
                pendingCamera = request;
                cameraPermission.launch(Manifest.permission.CAMERA);
            }
        }

        @Override
        public void onPermissionRequestCanceled(PermissionRequest request) {
            if (pendingCamera == request) pendingCamera = null;
        }

        @Override
        public boolean onShowFileChooser(WebView view, ValueCallback<Uri[]> callback, FileChooserParams parameters) {
            if (view != remote || pendingFile != null) return false;
            pendingFile = callback;
            try {
                filePicker.launch(parameters.createIntent());
            } catch (ActivityNotFoundException unavailable) {
                finishFilePicker(null);
            }
            return true;
        }
    }
}
