package org.ecews.medreach;

import android.app.Activity;
import android.app.AlertDialog;
import android.content.Intent;
import android.net.Uri;

import java.io.BufferedReader;
import java.io.InputStreamReader;
import java.net.HttpURLConnection;
import java.net.URL;

/** Says so when there is a newer MedReach. Only asked when the app opens, so it never interrupts a visit. */
final class Updates {
    private static final String FROM = "https://github.com/gwinsedevscloud-rgb/Renaissance.ASP.NET/releases/download/android-latest/";

    private Updates() {
    }

    static void look(Activity activity) {
        new Thread(() -> {
            try {
                HttpURLConnection connection = (HttpURLConnection) new URL(FROM + "version.txt").openConnection();
                connection.setConnectTimeout(8000);
                connection.setReadTimeout(8000);
                try (BufferedReader reader = new BufferedReader(new InputStreamReader(connection.getInputStream()))) {
                    int newest = Integer.parseInt(reader.readLine().trim());
                    if (newest > BuildConfig.VERSION_CODE) {
                        activity.runOnUiThread(() -> offer(activity));
                    }
                }
            } catch (Exception offline) {
                // No internet, or nothing offered. The next opening asks again.
            }
        }).start();
    }

    private static void offer(Activity activity) {
        if (activity.isFinishing() || activity.isDestroyed()) {
            return;
        }

        new AlertDialog.Builder(activity)
                .setTitle("A newer MedReach is ready")
                .setMessage("Download it, then open the file to install it. The records on this tablet stay.")
                .setPositiveButton("Download", (dialog, which) -> MainActivity.openOutside(activity, Uri.parse(FROM + "MedReach.apk")))
                .setNegativeButton("Later", null)
                .show();
    }
}
