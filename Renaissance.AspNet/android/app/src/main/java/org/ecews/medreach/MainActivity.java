package org.ecews.medreach;

import android.annotation.SuppressLint;
import android.app.Activity;
import android.app.AlertDialog;
import android.content.ActivityNotFoundException;
import android.content.Context;
import android.content.Intent;
import android.content.pm.PackageInfo;
import android.net.Uri;
import android.os.Bundle;
import android.view.ViewGroup;
import android.webkit.JavascriptInterface;
import android.webkit.RenderProcessGoneDetail;
import android.webkit.WebResourceRequest;
import android.webkit.WebResourceResponse;
import android.webkit.WebSettings;
import android.webkit.WebView;
import android.webkit.WebViewClient;
import android.widget.FrameLayout;
import android.widget.Toast;

import org.json.JSONException;
import org.json.JSONObject;

import java.io.IOException;
import java.io.OutputStream;
import java.nio.charset.StandardCharsets;

/** The MedReach tablet screens in a window of their own. They are inside the app, so it opens without any connection. */
public class MainActivity extends Activity {
    /** .NET in the window needs this much. Android updates it in the Play Store under "Android System WebView". */
    private static final int OLDEST_WEBVIEW = 100;
    private static final int SAVE = 1;

    private Pages pages;
    private Wifi wifi;
    private FrameLayout frame;
    private WebView view;
    private String toSave;

    @Override
    protected void onCreate(Bundle state) {
        super.onCreate(state);
        pages = new Pages(getAssets());
        wifi = new Wifi(this);
        frame = new FrameLayout(this);
        setContentView(frame);
        WebView.setWebContentsDebuggingEnabled(BuildConfig.DEBUG);
        if (tooOld()) {
            new AlertDialog.Builder(this)
                    .setTitle("This tablet needs an update first")
                    .setMessage("Connect to the internet, update \"Android System WebView\" and \"Chrome\" in the Play Store, then open MedReach again.")
                    .setPositiveButton("Open Play Store", (dialog, which) -> {
                        openOutside(this, Uri.parse("https://play.google.com/store/apps/details?id=com.google.android.webview"));
                        finish();
                    })
                    .setNegativeButton("Try anyway", (dialog, which) -> openWindow())
                    .setCancelable(false)
                    .show();
            return;
        }

        openWindow();
        Updates.look(this);
    }

    private static boolean tooOld() {
        PackageInfo info = WebView.getCurrentWebViewPackage();
        try {
            return info != null && Integer.parseInt(info.versionName.split("\\.")[0]) < OLDEST_WEBVIEW;
        } catch (RuntimeException unknown) {
            return false;
        }
    }

    @SuppressLint("SetJavaScriptEnabled")
    private void openWindow() {
        view = new WebView(this);
        WebSettings settings = view.getSettings();
        settings.setJavaScriptEnabled(true);
        settings.setDomStorageEnabled(true);
        settings.setAllowFileAccess(false);
        settings.setAllowContentAccess(false);
        settings.setMediaPlaybackRequiresUserGesture(false);
        view.setBackgroundColor(getColor(R.color.paper));
        view.addJavascriptInterface(new Device(), "MedReachAndroid");
        view.setWebViewClient(new WebViewClient() {
            @Override
            public WebResourceResponse shouldInterceptRequest(WebView from, WebResourceRequest request) {
                return Pages.isOurs(request.getUrl()) ? pages.open(request.getUrl()) : null;
            }

            @Override
            public boolean shouldOverrideUrlLoading(WebView from, WebResourceRequest request) {
                if (Pages.isOurs(request.getUrl())) {
                    return false;
                }

                // Nothing but MedReach itself opens in this window.
                openOutside(MainActivity.this, request.getUrl());
                return true;
            }

            @Override
            public boolean onRenderProcessGone(WebView from, RenderProcessGoneDetail detail) {
                // Android took the memory back. The records are saved, so the window simply opens again.
                frame.removeView(from);
                from.destroy();
                openWindow();
                return true;
            }
        });
        frame.removeAllViews();
        frame.addView(view, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT));
        view.loadUrl(Pages.HOME);
    }

    @Override
    public void onBackPressed() {
        if (view != null && view.canGoBack()) {
            view.goBack();
        } else {
            // Stays open behind the other apps, so records are still sent.
            moveTaskToBack(true);
        }
    }

    static void openOutside(Context context, Uri address) {
        try {
            context.startActivity(new Intent(Intent.ACTION_VIEW, address));
        } catch (ActivityNotFoundException none) {
            Toast.makeText(context, "Open this address in a browser: " + address, Toast.LENGTH_LONG).show();
        }
    }

    @Override
    protected void onActivityResult(int request, int result, Intent data) {
        if (request != SAVE) {
            return;
        }

        String text = toSave;
        toSave = null;
        if (result != RESULT_OK || data == null || data.getData() == null || text == null) {
            return;
        }

        try (OutputStream out = getContentResolver().openOutputStream(data.getData())) {
            out.write(text.getBytes(StandardCharsets.UTF_8));
            Toast.makeText(this, "Saved", Toast.LENGTH_SHORT).show();
        } catch (IOException | RuntimeException problem) {
            Toast.makeText(this, "The file could not be saved. Choose another folder.", Toast.LENGTH_LONG).show();
        }
    }

    /** What the screens may ask of the tablet; see wwwroot/js/site.js. */
    private final class Device {
        @JavascriptInterface
        public String version() {
            return BuildConfig.VERSION_NAME;
        }

        @JavascriptInterface
        public void stayOnWifi(boolean value) {
            wifi.stayOnWifi(value);
        }

        @JavascriptInterface
        public void near(int question, String code) {
            new Thread(() -> {
                JSONObject answer;
                try {
                    answer = wifi.near(code == null ? "" : code);
                } catch (JSONException impossible) {
                    answer = new JSONObject();
                }

                String script = "medreachDevice.answer(" + question + "," + answer + ")";
                runOnUiThread(() -> {
                    if (view != null) {
                        view.evaluateJavascript(script, null);
                    }
                });
            }).start();
        }

        @JavascriptInterface
        public void save(String name, String text) {
            runOnUiThread(() -> {
                toSave = text;
                Intent choose = new Intent(Intent.ACTION_CREATE_DOCUMENT)
                        .addCategory(Intent.CATEGORY_OPENABLE).setType("application/json").putExtra(Intent.EXTRA_TITLE, name);
                try {
                    startActivityForResult(choose, SAVE);
                } catch (ActivityNotFoundException none) {
                    Toast.makeText(MainActivity.this, "This tablet has no app for saving files.", Toast.LENGTH_LONG).show();
                }
            });
        }
    }
}
