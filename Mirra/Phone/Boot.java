package io.mirra.usb;

import android.content.*;

public class Boot extends BroadcastReceiver {
    public void onReceive(Context c, Intent i) {
        SharedPreferences prefs = Monitor.prefs(c);
        if (Intent.ACTION_BOOT_COMPLETED.equals(i.getAction()) && prefs.getBoolean("boot", false)
                && prefs.getBoolean("enabled", false) && Monitor.allowed(c)) {
            try { c.startForegroundService(new Intent(c, Monitor.class)); }
            catch (RuntimeException e) { prefs.edit().putString("last","Android đã chặn khởi động nền.").apply(); }
        }
    }
}
