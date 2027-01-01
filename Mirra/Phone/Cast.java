package io.mirra.usb;

import android.app.*;
import android.content.*;
import android.content.pm.ServiceInfo;
import android.graphics.*;
import android.hardware.display.*;
import android.media.*;
import android.media.projection.*;
import android.os.*;
import android.util.DisplayMetrics;
import java.io.*;
import java.net.*;
import java.nio.charset.StandardCharsets;
import java.security.*;
import java.util.*;
import javax.net.ssl.*;

// One explicit MediaProjection grant, one paired viewer, no background restart.
public final class Cast extends Service {
    static final String HELP = "Dùng cùng Wi-Fi riêng hoặc bật chia sẻ mạng USB. Khi bạn chia sẻ, Mirra trên Windows có thể tự tìm điện thoại. Chỉ truyền hình ảnh.";
    static volatile String status = HELP;
    static volatile boolean running;
    // Keystore authorizations are immutable. Scope the viewer pairing to the new identity.
    private static final String ALIAS = "mirra.viewer.tls.v2";
    private static final int PORT = 38572;
    private final Handler main = new Handler(Looper.getMainLooper());
    private volatile boolean ended;
    private boolean remember;
    static final String VIEWER = "viewerVerifier.v2";
    private volatile ServerSocket listener;
    private volatile SSLSocket peer;
    private MediaProjection projection;
    private VirtualDisplay display;
    private ImageReader reader;
    private HandlerThread frames;
    private String result = "Đã dừng chia sẻ. " + HELP;

    public IBinder onBind(Intent i) { return null; }

    public int onStartCommand(Intent intent, int flags, int id) {
        if (intent == null || "stop".equals(intent.getAction())) {
            stopSelf();
            return START_NOT_STICKY;
        }
        if (running) return START_NOT_STICKY;
        running = true;
        remember = intent.getBooleanExtra("remember",false);
        status = "Đang chuẩn bị kết nối riêng…";
        try {
            getSystemService(NotificationManager.class).createNotificationChannel(
                new NotificationChannel("cast","Chia sẻ màn hình",NotificationManager.IMPORTANCE_LOW));
            PendingIntent stop = PendingIntent.getService(this,42,new Intent(this,Cast.class).setAction("stop"),
                PendingIntent.FLAG_IMMUTABLE | PendingIntent.FLAG_UPDATE_CURRENT);
            Notification n = new Notification.Builder(this,"cast").setSmallIcon(R.drawable.notification)
                .setContentTitle("Mirra · Chia sẻ màn hình").setContentText("Chỉ chia sẻ với máy tính bạn tin cậy.")
                .setContentIntent(PendingIntent.getActivity(this,42,new Intent(this,Main.class),PendingIntent.FLAG_IMMUTABLE))
                .setOngoing(true).addAction(new Notification.Action.Builder(null,"Dừng",stop).build()).build();
            startForeground(42,n,ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PROJECTION);
            Intent data = intent.getParcelableExtra("consent");
            projection = getSystemService(MediaProjectionManager.class).getMediaProjection(Activity.RESULT_OK,data);
            projection.registerCallback(new MediaProjection.Callback() {
                public void onStop() { if (!ended) stopSelf(); }
                public void onCapturedContentResize(int width,int height) {
                    if (!ended && display != null) resize(width,height);
                }
            },main);
            new Thread(this::serve,"Mirra viewer").start();
        } catch (Exception e) { finish("Không thể bắt đầu chia sẻ. Hãy xác nhận lại trên điện thoại."); }
        return START_NOT_STICKY;
    }

    private static String addresses() throws Exception {
        StringBuilder list = new StringBuilder();
        for (NetworkInterface network : Collections.list(NetworkInterface.getNetworkInterfaces())) {
            if (!network.isUp() || network.isLoopback() || network.isPointToPoint()) continue;
            for (InetAddress address : Collections.list(network.getInetAddresses())) {
                if (address instanceof Inet4Address && address.isSiteLocalAddress())
                    list.append(address.getHostAddress()).append("  ");
            }
        }
        return list.toString().trim();
    }

    private void serve() {
        try {
            String ips = addresses();
            if (ips.isEmpty()) { finish("Chưa có mạng riêng. Kết nối Wi-Fi hoặc bật chia sẻ mạng USB rồi thử lại."); return; }
            ViewerTls tls = new ViewerTls(ALIAS);
            String pin = String.format(Locale.US,"%08d", new SecureRandom().nextInt(100000000));
            String saved = Monitor.prefs(this).getString(VIEWER,null);
            byte[] verifier = saved == null ? null : Base64.getDecoder().decode(saved);
            try (ServerSocket server = tls.context.getServerSocketFactory().createServerSocket(PORT,1)) {
                listener = server;
                if (ended) return;
                server.setSoTimeout(120000);
                new Thread(() -> Discovery.respond(server,PORT,verifier),"Mirra discovery").start();
                main.post(() -> {
                    if (!ended) status = (verifier == null ? "Nhập mã trên máy tính trong 2 phút." :
                        "Mở Xem không cần ADB trên máy đã ghép để kết nối tự động. Mã dưới đây dùng khi kết nối thủ công.")+
                        "\nĐịa chỉ  ·  "+ips+"\nMã máy  ·  "+tls.code+"\nPIN  ·  "+pin;
                });
                peer = (SSLSocket)server.accept();
            }
            try (SSLSocket socket = peer) {
                if (ended) return;
                if (!socket.getInetAddress().isSiteLocalAddress()) throw new IOException();
                socket.setSoTimeout(10000);
                socket.setTcpNoDelay(true);
                try { socket.startHandshake(); }
                catch (IOException e) {
                    finish("Kênh bảo mật chưa mở được. Tạo phiên mới và nhập đúng mã máy đang hiển thị trên điện thoại.");
                    return;
                }
                DataInputStream input = new DataInputStream(socket.getInputStream());
                if (!Pairing.authenticate(input,pin,verifier)) {
                    finish("Không xác minh được máy tính. Đã đóng phiên. Hãy tạo mã mới."); return;
                }
                if (ended) return;
                if (remember && verifier == null) {
                    byte[] credential = new byte[32];
                    new SecureRandom().nextBytes(credential);
                    socket.getOutputStream().write(2);
                    socket.getOutputStream().write(credential);
                    socket.getOutputStream().flush();
                    if (input.read() != 2 || ended) return;
                    String value = Base64.getEncoder().encodeToString(Pairing.verifier(credential));
                    if (!Monitor.prefs(this).edit().putString(VIEWER,value).commit()) throw new IOException();
                } else socket.getOutputStream().write(1);
                socket.getOutputStream().flush();
                main.post(() -> {
                    if (ended) return;
                    status = "Đang chia sẻ với "+socket.getInetAddress().getHostAddress()+". Chạm Dừng để kết thúc.";
                    frames = new HandlerThread("Mirra frames");
                    frames.start();
                    DisplayMetrics m = getResources().getDisplayMetrics();
                    resize(m.widthPixels,m.heightPixels);
                });
                // A heartbeat detects a lost viewer even on a static screen.
                while (!ended && input.read() == 1) {
                    synchronized (this) {
                        DataOutputStream out = new DataOutputStream(socket.getOutputStream());
                        out.writeInt(0);
                        out.flush();
                    }
                }
                finish("Đã ngắt kết nối. " + HELP);
            }
        } catch (SocketTimeoutException e) { finish("Hết thời gian chờ. Hãy kết nối lại."); }
        catch (Exception e) { finish("Không thể duy trì kết nối. Kiểm tra mạng và mã máy rồi thử lại."); }
    }

    private long last;
    private Handler encoder;
    private void resize(int w,int h) {
        if (w <= 0 || h <= 0) return;
        float ratio = Math.min(1f,1280f/Math.max(w,h));
        int width = Math.max(2,Math.round(w*ratio)), height = Math.max(2,Math.round(h*ratio));
        if (reader != null && reader.getWidth()==width && reader.getHeight()==height) return;
        try {
            ImageReader previous = reader;
            reader = ImageReader.newInstance(width,height,PixelFormat.RGBA_8888,3);
            if (encoder == null) encoder = new Handler(frames.getLooper());
            reader.setOnImageAvailableListener(this::sendFrame,encoder);
            int dpi = getResources().getDisplayMetrics().densityDpi;
            if (display == null) {
                display = projection.createVirtualDisplay("Mirra",width,height,dpi,
                    DisplayManager.VIRTUAL_DISPLAY_FLAG_AUTO_MIRROR,reader.getSurface(),null,null);
                if (display == null) throw new IllegalStateException();
            } else {
                display.resize(width,height,dpi);
                display.setSurface(reader.getSurface());
            }
            if (previous != null) closeReader(previous);
        } catch (RuntimeException e) { finish("Android đã dừng chia sẻ. Hãy thử lại."); }
    }
    private void closeReader(ImageReader source) {
        source.setOnImageAvailableListener(null,null);
        encoder.post(source::close);
    }

    private void sendFrame(ImageReader source) {
        // Wait before acquiring to include the final frame of a short animation.
        if (ended) return;
        long delay = 80 - (SystemClock.elapsedRealtime()-last);
        if (delay > 0) SystemClock.sleep(delay);
        try (Image image = source.acquireLatestImage()) {
            if (image == null || ended) return;
            last = SystemClock.elapsedRealtime();
            Image.Plane plane = image.getPlanes()[0];
            int w = image.getWidth(), h = image.getHeight(), stride = plane.getRowStride();
            Bitmap picture = Bitmap.createBitmap(w,h,Bitmap.Config.ARGB_8888);
            try {
                java.nio.ByteBuffer sourceBytes = plane.getBuffer();
                if (stride == w*4) picture.copyPixelsFromBuffer(sourceBytes);
                else {
                    java.nio.ByteBuffer packed = java.nio.ByteBuffer.allocate(w*h*4);
                    for (int y=0;y<h;y++) {
                        sourceBytes.limit(y*stride+w*4).position(y*stride);
                        packed.put(sourceBytes);
                    }
                    packed.flip();
                    picture.copyPixelsFromBuffer(packed);
                }
                ByteArrayOutputStream jpeg = new ByteArrayOutputStream();
                if (!picture.compress(Bitmap.CompressFormat.JPEG,78,jpeg)) throw new IOException();
                synchronized (this) {
                    if (ended) return;
                    DataOutputStream out = new DataOutputStream(peer.getOutputStream());
                    out.writeInt(jpeg.size());
                    jpeg.writeTo(out);
                    out.flush();
                }
            } finally {
                picture.recycle();
            }
        } catch (Exception e) { finish("Phiên chia sẻ đã kết thúc."); }
    }

    private void finish(String message) {
        main.post(() -> {
            if (!ended) { result = message; stopSelf(); }
        });
    }
    public void onDestroy() {
        ended = true;
        running = false;
        status = result;
        ServerSocket server = listener;
        SSLSocket socket = peer;
        new Thread(() -> {
            try { if (server != null) server.close(); } catch (IOException ignored) {}
            try { if (socket != null) socket.close(); } catch (IOException ignored) {}
        }).start();
        if (display != null) display.release();
        if (reader != null) closeReader(reader);
        if (frames != null) frames.quitSafely();
        if (projection != null) projection.stop();
        stopForeground(STOP_FOREGROUND_REMOVE);
        super.onDestroy();
    }
}
