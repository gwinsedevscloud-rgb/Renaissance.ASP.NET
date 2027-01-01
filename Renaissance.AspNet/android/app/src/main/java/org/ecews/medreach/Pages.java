package org.ecews.medreach;

import android.content.res.AssetManager;
import android.net.Uri;
import android.webkit.WebResourceResponse;

import java.io.ByteArrayInputStream;
import java.io.IOException;
import java.io.InputStream;
import java.util.HashMap;
import java.util.Map;

/**
 * Hands the tablet screens, which are inside the app, to the window. They appear at http://localhost/, which Android
 * treats as a safe page and which every MedReach server accepts.
 */
final class Pages {
    static final String HOME = "http://localhost/";

    private static final Map<String, String> TYPES = new HashMap<>();

    static {
        String[] types = {
                "html", "text/html", "js", "text/javascript", "mjs", "text/javascript", "css", "text/css", "json", "application/json",
                "webmanifest", "application/manifest+json", "wasm", "application/wasm", "png", "image/png", "jpg", "image/jpeg",
                "jpeg", "image/jpeg", "webp", "image/webp", "svg", "image/svg+xml", "ico", "image/x-icon", "woff", "font/woff",
                "woff2", "font/woff2", "txt", "text/plain", "map", "application/json", "mp3", "audio/mpeg", "wav", "audio/wav"
        };
        for (int i = 0; i < types.length; i += 2) {
            TYPES.put(types[i], types[i + 1]);
        }
    }

    private final AssetManager assets;

    Pages(AssetManager assets) {
        this.assets = assets;
    }

    /** Only the app's own address. localhost with a port is something else. */
    static boolean isOurs(Uri uri) {
        return "http".equals(uri.getScheme()) && "localhost".equals(uri.getHost()) && uri.getPort() == -1;
    }

    WebResourceResponse open(Uri uri) {
        String path = uri.getPath() == null ? "" : uri.getPath().substring(1);
        String name = path.substring(path.lastIndexOf('/') + 1);
        if (path.isEmpty() || !name.contains(".")) {
            // Anything that is not a file is a page of the app, which finds its own way.
            path = "index.html";
            name = path;
        }

        String type = TYPES.get(name.substring(name.lastIndexOf('.') + 1).toLowerCase());
        if (type == null) {
            type = "application/octet-stream";
        }

        try {
            InputStream file = assets.open("site/" + path, AssetManager.ACCESS_STREAMING);
            return answer(200, "OK", type, file);
        } catch (IOException missing) {
            return answer(404, "Not Found", "text/plain", new ByteArrayInputStream(new byte[0]));
        }
    }

    private static WebResourceResponse answer(int status, String reason, String type, InputStream body) {
        Map<String, String> headers = new HashMap<>();
        // The files change with an update of the app, so nothing older may be kept.
        headers.put("Cache-Control", "no-store");
        headers.put("X-Content-Type-Options", "nosniff");
        boolean text = type.startsWith("text/") || type.endsWith("json");
        return new WebResourceResponse(type, text ? "utf-8" : null, status, reason, headers, body);
    }
}
