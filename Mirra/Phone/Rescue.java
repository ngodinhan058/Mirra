package io.mirra.usb;

import android.accessibilityservice.*;
import android.app.*;
import android.content.*;
import android.graphics.*;
import android.hardware.HardwareBuffer;
import android.hardware.usb.*;
import android.os.*;
import android.system.*;
import android.view.Display;
import android.view.accessibility.AccessibilityEvent;
import java.io.*;
import java.nio.*;
import java.security.SecureRandom;
import java.util.Arrays;
import java.util.concurrent.*;

public final class Rescue extends AccessibilityService {
    static final String TRUST = "rescuePC", CHANNEL = "rescue";
    static volatile Rescue instance;
    static volatile String status = "Cắm cáp dữ liệu và chọn Cứu hộ USB trên Windows.";
    private volatile Session current;
    private final Handler main = new Handler(Looper.getMainLooper());
    private final BroadcastReceiver disconnect = new BroadcastReceiver() {
        public void onReceive(Context c, Intent i) { stop("Đã dừng vì khóa máy hoặc ngắt cáp."); }
    };

    static UsbAccessory attached(Context context) {
        UsbAccessory[] list = context.getSystemService(UsbManager.class).getAccessoryList();
        if (list != null) for (UsbAccessory a : list)
            if ("Mirra".equals(a.getManufacturer()) && "Mirra Rescue".equals(a.getModel())
                    && "1".equals(a.getVersion())) return a;
        return null;
    }

    protected void onServiceConnected() {
        if (instance == this) return;
        IntentFilter f = new IntentFilter(Intent.ACTION_SCREEN_OFF);
        f.addAction(UsbManager.ACTION_USB_ACCESSORY_DETACHED);
        if (Build.VERSION.SDK_INT >= 33) registerReceiver(disconnect,f,Context.RECEIVER_NOT_EXPORTED);
        else registerReceiver(disconnect,f);
        instance = this;
    }
    public void onAccessibilityEvent(AccessibilityEvent event) { }
    public void onInterrupt() { stop("Trợ năng bị gián đoạn."); }
    public void onDestroy() {
        stop("Đã tắt Trợ năng.");
        if (instance == this) { unregisterReceiver(disconnect); instance=null; }
        super.onDestroy();
    }
    boolean unlocked() {
        return getSystemService(PowerManager.class).isInteractive()
            && !getSystemService(KeyguardManager.class).isKeyguardLocked();
    }
    boolean live() { return current != null; }
    boolean waiting() { return current != null && current.pc != null && !current.approved; }
    Object request() { return waiting() ? current : null; }
    boolean known() { return waiting() && current.pc.equals(Monitor.prefs(this).getString(TRUST,"")); }

    boolean notifications() {
        NotificationManager nm = getSystemService(NotificationManager.class);
        NotificationChannel channel = nm.getNotificationChannel(CHANNEL);
        return nm.areNotificationsEnabled() && (channel == null || channel.getImportance() != 0);
    }
    void notice(String message) {
        NotificationManager nm = getSystemService(NotificationManager.class);
        nm.createNotificationChannel(new NotificationChannel(CHANNEL,"Cứu hộ USB",NotificationManager.IMPORTANCE_DEFAULT));
        PendingIntent cancel = PendingIntent.getBroadcast(this,73,new Intent(this,RescueStop.class),PendingIntent.FLAG_IMMUTABLE);
        nm.notify(73,new Notification.Builder(this,CHANNEL).setSmallIcon(R.drawable.notification)
            .setContentTitle("Mirra · Cứu hộ USB").setContentText(message).setOnlyAlertOnce(true)
            .setContentIntent(PendingIntent.getActivity(this,73,new Intent(this,Main.class),PendingIntent.FLAG_IMMUTABLE))
            .setOngoing(true).addAction(new Notification.Action.Builder(null,"Dừng",cancel).build()).build());
    }
    void prepare(UsbAccessory a) {
        if (current != null || !unlocked() || !notifications() || Cast.running) return;
        UsbManager manager = getSystemService(UsbManager.class);
        if (a == null || !manager.hasPermission(a)) return;
        try {
            ParcelFileDescriptor fd = manager.openAccessory(a);
            if (fd == null) throw new IOException();
            Session s = new Session(fd);
            current = s;
            status = "Đang xác minh máy tính qua cáp…";
            notice("Chờ bạn xác nhận. Chưa truyền hình ảnh.");
            new Thread(s,"Mirra USB rescue").start();
        } catch (Exception error) { stop("Không mở được cáp. Rút cáp và thử lại."); }
    }
    // Invoked only from an explicit action in the foreground Android activity.
    void approve(Object displayedRequest,boolean enroll) {
        Session s = current;
        if (s!=displayedRequest || !waiting() || !unlocked() || !notifications() || Cast.running) return;
        if (!known()) {
            if (!enroll || Monitor.prefs(this).contains(TRUST)) return;
            Monitor.prefs(this).edit().putString(TRUST,s.pc).apply();
        }
        status = "Đang cứu hộ. Chọn Trang chủ trên Windows để thao tác ngoài Mirra USB. Khóa điện thoại hoặc rút cáp để dừng.";
        notice("Đang chia sẻ hình và nhận thao tác qua cáp.");
        s.approved = true;
    }
    void stop(String reason) {
        Session s = current;
        current = null;
        status = reason;
        if (s != null) {
            s.approved = false;
            getSystemService(NotificationManager.class).cancel(73);
            new Thread(() -> { try { s.fd.close(); } catch (IOException ignored) {} }).start();
        }
    }

    private final class Session implements Runnable {
        final ParcelFileDescriptor fd;
        volatile String pc;
        volatile boolean approved;
        int width, height;
        long lastImage;
        Session(ParcelFileDescriptor fd) { this.fd = fd; }
        boolean active() { return this == current && approved && unlocked() && notifications(); }

        byte[] receive() throws Exception {
            StructPollfd p = new StructPollfd();
            p.fd=fd.getFileDescriptor();
            p.events=(short)OsConstants.POLLIN;
            long until = SystemClock.elapsedRealtime()+8000;
            while (this==current && unlocked() && SystemClock.elapsedRealtime()<until) {
                if (Os.poll(new StructPollfd[]{p},400) == 0) continue;
                if ((p.revents & OsConstants.POLLIN)==0) throw new EOFException();
                byte[] msg = new byte[16384];
                int count = Os.read(p.fd,msg,0,msg.length);
                if (count<1 || count>180) throw new IOException();
                return Arrays.copyOf(msg,count);
            }
            throw new IOException();
        }

        public void run() {
            String reason = "Phiên USB đã kết thúc.";
            try {
                FileOutputStream out = new FileOutputStream(fd.getFileDescriptor());
                byte[] nonce = new byte[32];
                new SecureRandom().nextBytes(nonce);
                RescueProtocol.send(out,1,nonce);
                String identity = RescueProtocol.verify(nonce,receive());
                String known = Monitor.prefs(Rescue.this).getString(TRUST,null);
                if (known != null && !known.equals(identity)) {
                    reason = "Máy tính khác máy đã ghép. Kiểm tra lại cáp.";
                    RescueProtocol.send(out,5,new byte[0]);
                    return;
                }
                main.post(() -> {
                    if (current != this) return;
                    pc = identity;
                    status = known == null ? "Đối chiếu mã trên Windows  ·  "+pc.substring(0,12)+
                        "\nChỉ ghép máy tính của bạn. Máy sẽ xem màn hình và điều khiển bằng chạm, vuốt." :
                        "Đúng máy đã ghép. Nhấn Bắt đầu hoặc nhấn tăng âm lượng khi Mirra đang mở.";
                });
                long until = SystemClock.elapsedRealtime()+120000;
                RescueProtocol.send(out,2,new byte[0]);
                while (current==this && unlocked()) {
                    byte[] cmd = receive();
                    if (cmd[0]==0) return;
                    if (!approved) {
                        if (SystemClock.elapsedRealtime()>until) return;
                        RescueProtocol.send(out,2,new byte[0]);
                        continue;
                    }
                    if (!active()) return;
                    if (cmd[0]!=3) {
                        if (width>0 && height>0) main.post(() -> gesture(cmd));
                        RescueProtocol.send(out,4,new byte[0]);
                        continue;
                    }
                    if (SystemClock.elapsedRealtime()-lastImage < 550) {
                        RescueProtocol.send(out,4,new byte[0]);
                        continue;
                    }
                    lastImage=SystemClock.elapsedRealtime();
                    byte[] frame = capture();
                    if (!active()) return;
                    RescueProtocol.send(out,frame==null ? 4 : 3,frame==null ? new byte[0] : frame);
                }
            } catch (Exception error) { reason = "Đã ngắt USB hoặc không thể lấy hình. Kiểm tra cáp, quyền và mở khóa máy."; }
            finally {
                final String info = reason;
                main.post(() -> { if (current==this) stop(info); });
            }
        }
        byte[] capture() throws Exception {
            CompletableFuture<ScreenshotResult> next = new CompletableFuture<>();
            takeScreenshot(Display.DEFAULT_DISPLAY,getMainExecutor(),new TakeScreenshotCallback() {
                public void onSuccess(ScreenshotResult shot) {
                    if (!next.complete(shot)) shot.getHardwareBuffer().close();
                }
                public void onFailure(int error) {
                    if (error == ERROR_TAKE_SCREENSHOT_INTERVAL_TIME_SHORT) next.complete(null);
                    else next.completeExceptionally(new IOException());
                }
            });
            ScreenshotResult shot;
            try { shot=next.get(3,TimeUnit.SECONDS); }
            catch (TimeoutException e) { next.cancel(false); throw e; }
            if (shot==null) return null;
            try (HardwareBuffer buffer=shot.getHardwareBuffer()) {
                if (!active()) return null;
                Bitmap hardware = Bitmap.wrapHardwareBuffer(buffer,shot.getColorSpace());
                if (hardware==null) throw new IOException();
                width=hardware.getWidth(); height=hardware.getHeight();
                Bitmap pixels = hardware.copy(Bitmap.Config.ARGB_8888,false);
                hardware.recycle();
                float ratio=Math.min(1f,1280f/Math.max(width,height));
                Bitmap image=Bitmap.createScaledBitmap(pixels,Math.round(width*ratio),Math.round(height*ratio),true);
                ByteArrayOutputStream out = new ByteArrayOutputStream();
                try {
                    if (!image.compress(Bitmap.CompressFormat.JPEG,75,out)) throw new IOException();
                    return out.toByteArray();
                } finally {
                    image.recycle();
                    if (pixels!=image) pixels.recycle();
                }
            }
        }
        void gesture(byte[] cmd) {
            if (!active()) return;
            if (cmd[0]==6) { performGlobalAction(GLOBAL_ACTION_BACK); return; }
            if (cmd[0]==7) { performGlobalAction(GLOBAL_ACTION_HOME); return; }
            // Only local touches may change pairing, monitoring or sharing in Mirra.
            if (Main.foreground || cmd[0]!=5 || cmd.length!=11) return;
            ByteBuffer b=ByteBuffer.wrap(cmd);
            b.get();
            float x=(b.getShort()&65535)*(width-1)/65535f, y=(b.getShort()&65535)*(height-1)/65535f;
            float endX=(b.getShort()&65535)*(width-1)/65535f, endY=(b.getShort()&65535)*(height-1)/65535f;
            int ms=Math.max(60,Math.min(1200,b.getShort()&65535));
            Path path=new Path();
            path.moveTo(x,y);
            if (Math.abs(x-endX)+Math.abs(y-endY)>6) path.lineTo(endX,endY);
            dispatchGesture(new GestureDescription.Builder().addStroke(
                new GestureDescription.StrokeDescription(path,0,ms)).build(),null,null);
        }
    }
}
