package io.mirra.usb;

import android.app.*;
import android.content.*;
import android.content.pm.PackageManager;
import android.os.*;
import android.provider.Settings;
import java.text.DateFormat;
import java.util.Date;

public class Monitor extends Service {
    static final String USB = "android.hardware.usb.action.USB_STATE";
    static final String CHANNEL = "usb";
    static boolean running;
    boolean usb, power, registered;
    private final Handler handler = new Handler(Looper.getMainLooper());
    private final Runnable activate = this::requestDebugging;

    static SharedPreferences prefs(Context c) { return c.getSharedPreferences("usb", MODE_PRIVATE); }
    static boolean allowed(Context c) {
        return c.checkSelfPermission("android.permission.WRITE_SECURE_SETTINGS") == PackageManager.PERMISSION_GRANTED;
    }

    private final BroadcastReceiver receiver = new BroadcastReceiver() {
        public void onReceive(Context c, Intent i) {
            boolean attached = usb || power;
            if (USB.equals(i.getAction())) usb = i.getBooleanExtra("connected", false);
            if (Intent.ACTION_BATTERY_CHANGED.equals(i.getAction()))
                power = i.getIntExtra(BatteryManager.EXTRA_PLUGGED,0) == BatteryManager.BATTERY_PLUGGED_USB;
            // Ignore transient USB state changes during cable insertion and role negotiation.
            if (!attached && (usb || power)) handler.postDelayed(activate, 3000);
            if (!usb && !power) handler.removeCallbacks(activate);
        }
    };

    private void requestDebugging() {
        if (!prefs(this).getBoolean("enabled",false)) return;
        if (!allowed(this)) { stopMonitoring(); return; }
        String status;
        try {
            boolean sent = Settings.Global.putInt(getContentResolver(), Settings.Global.ADB_ENABLED, 1);
            status = sent ? "Đã gửi yêu cầu bật gỡ lỗi" : "Android từ chối thay đổi";
        } catch (RuntimeException e) { status = "Android chặn yêu cầu"; }
        String time = DateFormat.getDateTimeInstance(DateFormat.SHORT, DateFormat.SHORT).format(new Date());
        prefs(this).edit().putString("last", status+" · "+time).apply();
        notifyUser(status);
    }

    private void notifyUser(String text) {
        NotificationManager nm = getSystemService(NotificationManager.class);
        nm.createNotificationChannel(new NotificationChannel(CHANNEL, "Theo dõi USB", NotificationManager.IMPORTANCE_LOW));
        PendingIntent open = PendingIntent.getActivity(this,0,new Intent(this,Main.class),PendingIntent.FLAG_IMMUTABLE);
        PendingIntent stop = PendingIntent.getService(this,1,new Intent(this,Monitor.class).setAction("stop"),PendingIntent.FLAG_IMMUTABLE);
        startForeground(10,new Notification.Builder(this,CHANNEL).setSmallIcon(R.drawable.notification)
            .setContentTitle("Mirra đang theo dõi USB").setContentText(text).setContentIntent(open)
            .setOngoing(true).setOnlyAlertOnce(true).addAction(new Notification.Action.Builder(null,"Dừng",stop).build()).build());
    }

    private void stopMonitoring() {
        prefs(this).edit().putBoolean("enabled",false).apply();
        stopSelf();
    }
    public int onStartCommand(Intent intent, int flags, int id) {
        if ((intent != null && "stop".equals(intent.getAction())) || !prefs(this).getBoolean("enabled",false)
                || !allowed(this) || !getSystemService(NotificationManager.class).areNotificationsEnabled()) {
            stopMonitoring();
            return START_NOT_STICKY;
        }
        notifyUser("Sẽ thử bật gỡ lỗi khi nhận USB");
        if (!registered) {
            IntentFilter filter = new IntentFilter(USB);
            filter.addAction(Intent.ACTION_BATTERY_CHANGED);
            if (Build.VERSION.SDK_INT >= 33) registerReceiver(receiver,filter,Context.RECEIVER_NOT_EXPORTED);
            else registerReceiver(receiver,filter);
            registered = true;
        }
        running = true;
        return START_STICKY;
    }
    public IBinder onBind(Intent intent) { return null; }
    public void onDestroy() {
        handler.removeCallbacks(activate);
        if (registered) unregisterReceiver(receiver);
        running = false;
        super.onDestroy();
    }
}
