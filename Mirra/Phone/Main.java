package io.mirra.usb;

import android.app.*;
import android.content.*;
import android.graphics.*;
import android.graphics.drawable.GradientDrawable;
import android.media.projection.MediaProjectionManager;
import android.hardware.usb.*;
import android.os.*;
import android.provider.Settings;
import android.view.*;
import android.widget.*;

public class Main extends Activity {
    final int blue = 0xff4141e8, ink = 0xff141f3c, muted = 0xff50617e;
    TextView state, info, last;
    Button toggle, notifications;
    TextView castInfo;
    Button cast;
    Switch remember;
    Button forget;
    TextView pairingHelp;
    AlertDialog guide;
    static final String POST = "android.permission.POST_NOTIFICATIONS";
    Switch boot;
    Button rescue, unpair;
    TextView rescueInfo;
    boolean prepared;
    static boolean foreground;
    Object displayedRequest;
    final Handler handler = new Handler(Looper.getMainLooper());
    final Runnable update = new Runnable() {
        public void run() { refresh(); handler.postDelayed(this,1000); }
    };
    int dp(int n) { return Math.round(n * getResources().getDisplayMetrics().density); }
    GradientDrawable shape(int color,int radius) {
        GradientDrawable d = new GradientDrawable();
        d.setColor(color); d.setCornerRadius(dp(radius)); return d;
    }
    <T extends View> T add(LinearLayout parent,T v,int margin) {
        LinearLayout.LayoutParams p = new LinearLayout.LayoutParams(-1,-2);
        p.topMargin = dp(margin); parent.addView(v,p); return v;
    }
    LinearLayout card(LinearLayout parent,int color) {
        LinearLayout c = add(parent,new LinearLayout(this),16);
        c.setOrientation(LinearLayout.VERTICAL);
        c.setPadding(dp(20),dp(20),dp(20),dp(20)); c.setBackground(shape(color,24)); return c;
    }
    TextView text(LinearLayout parent,String label,int size,int color,int margin) {
        TextView t = add(parent,new TextView(this),margin);
        t.setText(label); t.setTextSize(size); t.setTextColor(color); t.setLineSpacing(dp(3),1);
        if(size>=18) t.setTypeface(Typeface.create("sans-serif-medium",Typeface.NORMAL)); return t;
    }
    Button button(LinearLayout parent,String label,int bg,int fg) {
        Button b = add(parent,new Button(this),16);
        b.setAllCaps(false); b.setText(label); b.setTextColor(fg); b.setTextSize(16); b.setBackground(shape(bg,16));
        b.setMinHeight(dp(54)); b.setStateListAnimator(null); return b;
    }
    public void onCreate(Bundle bundle) {
        super.onCreate(bundle);
        ScrollView scroll = new ScrollView(this);
        scroll.setBackgroundColor(0xfff4f6fd);
        if(Build.VERSION.SDK_INT >= 30) {
            getWindow().setDecorFitsSystemWindows(false);
            getWindow().getDecorView().getWindowInsetsController().setSystemBarsAppearance(24,24);
            scroll.setOnApplyWindowInsetsListener((v,w) -> {
                Insets in = w.getInsets(WindowInsets.Type.systemBars() | WindowInsets.Type.displayCutout());
                v.setPadding(in.left,in.top,in.right,in.bottom); return w;
            });
        }
        LinearLayout page = new LinearLayout(this);
        page.setOrientation(LinearLayout.VERTICAL);
        page.setPadding(dp(20),dp(20),dp(20),dp(28));
        scroll.addView(page); setContentView(scroll);
        TextView title = text(page,"Mirra USB",26,ink,0);
        title.setCompoundDrawablesWithIntrinsicBounds(R.drawable.mark,0,0,0);
        title.setCompoundDrawablePadding(dp(12));
        title.setGravity(Gravity.CENTER_VERTICAL);
        LinearLayout cable = card(page,0xffe3eeff);
        text(cable,"Cứu hộ USB",20,ink,0);
        rescueInfo=text(cable,"",15,muted,6);
        rescue=button(cable,"Thiết lập cứu hộ",blue,Color.WHITE);
        rescue.setFilterTouchesWhenObscured(true);
        rescue.setOnClickListener(v -> rescueAction());
        unpair=button(cable,"Quên máy tính cứu hộ",Color.WHITE,blue);
        unpair.setOnClickListener(v -> {
            if (Rescue.instance!=null && Rescue.instance.live()) return;
            Monitor.prefs(this).edit().remove(Rescue.TRUST).apply();
            Rescue.status="Đã quên máy cứu hộ.";
            refresh();
        });
        LinearLayout share = card(page,Color.WHITE);
        text(share,"Xem không cần ADB",20,ink,0);
        castInfo = text(share,"",15,muted,7);
        remember = add(share,new Switch(this),10);
        remember.setText("Ghi nhớ máy tính này");
        remember.setTextColor(ink); remember.setTextSize(16); remember.setMinHeight(dp(44));
        pairingHelp = text(share,"",14,muted,4);
        forget = button(share,"Quên máy tính",0xffe2e8fa,blue);
        forget.setOnClickListener(v -> {
            if (Cast.running) return;
            Monitor.prefs(this).edit().remove(Cast.VIEWER).apply();
            remember.setChecked(false);
            refresh();
        });
        cast = button(share,"Chia sẻ màn hình",blue,Color.WHITE);
        cast.setOnClickListener(v -> {
            if (Cast.running) {
                stopService(new Intent(this,Cast.class));
                return;
            }
            try {
                startActivityForResult(getSystemService(MediaProjectionManager.class).createScreenCaptureIntent(),42);
            } catch (RuntimeException e) {
                Toast.makeText(this,"Không thể mở chia sẻ màn hình.",Toast.LENGTH_LONG).show();
            }
        });
        LinearLayout hero = card(page,0xffe1e8ff);
        text(hero,"DỰ PHÒNG ANDROID",12,blue,0).setLetterSpacing(.1f);
        state = text(hero,"",25,ink,6);
        info = text(hero,"",15,muted,8);
        toggle = button(hero,"Bật theo dõi USB",blue,Color.WHITE);
        toggle.setOnClickListener(v -> change());
        notifications = button(hero,"Cho phép thông báo",Color.WHITE,blue);
        notifications.setOnClickListener(v -> askNotifications());
        LinearLayout options = card(page,Color.WHITE);
        boot = add(options,new Switch(this),0);
        boot.setText("Chạy lại sau khi mở khóa"); boot.setTextColor(ink); boot.setTextSize(16);
        boot.setMinHeight(dp(48)); boot.setSwitchPadding(dp(10));
        boot.setChecked(Monitor.prefs(this).getBoolean("boot",false));
        boot.setOnCheckedChangeListener((v,on)-> Monitor.prefs(this).edit().putBoolean("boot",on).apply());
        text(options,"Tiếp tục theo dõi sau khi khởi động lại và mở khóa lần đầu, nếu Android cho phép.",14,muted,2);
        last = text(options,"",14,blue,14);
        text(page,"Bảo mật USB",18,ink,21);
        text(page,"Áp dụng với mọi cổng USB được nhận diện, kể cả một số bộ sạc. Chỉ dùng với thiết bị tin cậy. Dừng theo dõi không tự tắt gỡ lỗi hay thu hồi quyền đã cấp.",15,muted,6);
        button(page,"Mở tùy chọn nhà phát triển",0xffe2e8fa,blue).setOnClickListener(v -> {
            try { startActivity(new Intent(Settings.ACTION_APPLICATION_DEVELOPMENT_SETTINGS)); }
            catch (RuntimeException e) { startActivity(new Intent(Settings.ACTION_SETTINGS)); }
        });
    }
    protected void onResume() { super.onResume(); foreground=true; handler.post(update); }
    protected void onNewIntent(Intent intent) {
        super.onNewIntent(intent);
        setIntent(intent);
        prepared=false;
    }
    public boolean onKeyDown(int key, KeyEvent e) {
        Rescue service=Rescue.instance;
        if (key==KeyEvent.KEYCODE_VOLUME_UP && service!=null && service.known()
                && e.getRepeatCount()==0 && hasWindowFocus()) {
            service.approve(displayedRequest,false);
            refresh();
            return true;
        }
        return super.onKeyDown(key,e);
    }
    void rescueAction() {
        Rescue service=Rescue.instance;
        if (service==null) {
            try { startActivity(new Intent(Settings.ACTION_ACCESSIBILITY_SETTINGS)); }
            catch (ActivityNotFoundException missing) { startActivity(new Intent(Settings.ACTION_SETTINGS)); }
        } else if (service.waiting()) {
            Object request=displayedRequest;
            if (request!=service.request()) { refresh(); return; }
            if (service.known()) service.approve(request,false);
            else {
                AlertDialog dialog=new AlertDialog.Builder(this)
                    .setTitle("Ghép máy tính này?")
                    .setMessage(Rescue.status+"\n\nLần sau vẫn cần bạn xác nhận bằng nút tăng âm lượng hoặc Bắt đầu cứu hộ.")
                    .setNegativeButton("Hủy",(d,id)->{
                        if (service.request()==request) service.stop("Đã hủy ghép máy.");
                    })
                    .setPositiveButton("Mã trùng · Ghép và bắt đầu",(d,id)->{
                        service.approve(request,true);
                        refresh();
                    }).show();
                dialog.getButton(AlertDialog.BUTTON_POSITIVE).setFilterTouchesWhenObscured(true);
            }
        } else if (service.live()) {
            service.stop("Đã dừng cứu hộ.");
        } else if (!service.notifications()) {
            if (!getSystemService(NotificationManager.class).areNotificationsEnabled()) askNotifications();
            else startActivity(new Intent(Settings.ACTION_CHANNEL_NOTIFICATION_SETTINGS)
                .putExtra(Settings.EXTRA_APP_PACKAGE,getPackageName()).putExtra(Settings.EXTRA_CHANNEL_ID,Rescue.CHANNEL));
        } else {
            UsbAccessory a=Rescue.attached(this);
            if (a==null) Rescue.status="Mở Mirra trên Windows và chọn Cứu hộ USB. Khi Android hỏi, chọn Mirra USB.";
            else if (!getSystemService(UsbManager.class).hasPermission(a)) {
                PendingIntent answer=PendingIntent.getActivity(this,74,new Intent(this,Main.class),PendingIntent.FLAG_IMMUTABLE);
                getSystemService(UsbManager.class).requestPermission(a,answer);
            } else { prepared=true; service.prepare(a); }
        }
        refresh();
    }
    void refreshRescue() {
        displayedRequest=null;
        Rescue service=Rescue.instance;
        boolean live=service!=null && service.live();
        boolean known=Monitor.prefs(this).contains(Rescue.TRUST);
        unpair.setVisibility(known && !live ? View.VISIBLE : View.GONE);
        cast.setEnabled(!live);
        rescue.setEnabled(Build.VERSION.SDK_INT>=30 && !Cast.running);
        if (Build.VERSION.SDK_INT<30) {
            rescueInfo.setText("Cần Android 11 trở lên.");
        } else if (Cast.running) {
            rescueInfo.setText("Dừng chia sẻ qua mạng trước khi cứu hộ qua cáp.");
        } else if (service==null) {
            rescueInfo.setText("Chỉ qua cáp, không cần mạng. Trợ năng cho phép gửi ảnh màn hình và nhận chạm, vuốt từ máy bạn ghép. Chọn Mirra · Cứu hộ USB trong Trợ năng.");
            rescue.setText("Mở cài đặt Trợ năng");
        } else if (!service.notifications() && !live) {
            rescueInfo.setText("Cho phép thông báo để luôn có nút Dừng trong phiên cứu hộ.");
            rescue.setText("Cho phép thông báo");
        } else {
            if (!live && !prepared && hasWindowFocus()) {
                UsbAccessory a=Rescue.attached(this);
                if (a!=null && getSystemService(UsbManager.class).hasPermission(a)) {
                    prepared=true;
                    service.prepare(a);
                }
            }
            rescueInfo.setText(Rescue.status);
            displayedRequest=service.request();
            rescue.setText(service.waiting() ? (service.known() ? "Bắt đầu cứu hộ" : "Đối chiếu mã ghép máy")
                : service.live() ? "Dừng cứu hộ" : "Kiểm tra cáp USB");
        }
    }
    protected void onActivityResult(int request,int result,Intent data) {
        super.onActivityResult(request,result,data);
        if (request == 42 && result == RESULT_OK && data != null && !Cast.running) {
            try {
                startForegroundService(new Intent(this,Cast.class).putExtra("consent",data)
                        .putExtra("remember",remember.isChecked()));
                remember.setChecked(false);
            }
            catch (RuntimeException e) { Toast.makeText(this,"Android không cho phép bắt đầu phiên.",Toast.LENGTH_LONG).show(); }
        }
    }
    protected void onPause() { foreground=false; handler.removeCallbacks(update); super.onPause(); }
    boolean notificationsReady() {
        NotificationManager manager = getSystemService(NotificationManager.class);
        NotificationChannel channel = manager.getNotificationChannel(Monitor.CHANNEL);
        return manager.areNotificationsEnabled() && (channel == null || channel.getImportance() != NotificationManager.IMPORTANCE_NONE);
    }
    void notificationSettings() {
        Intent intent = new Intent(Settings.ACTION_APP_NOTIFICATION_SETTINGS)
                .putExtra(Settings.EXTRA_APP_PACKAGE, getPackageName());
        if (getSystemService(NotificationManager.class).areNotificationsEnabled()) {
            intent.setAction(Settings.ACTION_CHANNEL_NOTIFICATION_SETTINGS);
            intent.putExtra(Settings.EXTRA_CHANNEL_ID, Monitor.CHANNEL);
        }
        try { startActivity(intent); }
        catch (ActivityNotFoundException e) {
            startActivity(new Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS,
                    android.net.Uri.parse("package:" + getPackageName())));
        }
    }
    void askNotifications() {
        if (notificationsReady()) { refresh(); return; }
        if (Build.VERSION.SDK_INT >= 33 && checkSelfPermission(POST) != android.content.pm.PackageManager.PERMISSION_GRANTED
                && (!Monitor.prefs(this).getBoolean("askedNotifications",false) || shouldShowRequestPermissionRationale(POST))) {
            Monitor.prefs(this).edit().putBoolean("askedNotifications", true).apply();
            requestPermissions(new String[]{POST},1);
        } else notificationSettings();
    }
    public void onRequestPermissionsResult(int code,String[] permissions,int[] results) {
        super.onRequestPermissionsResult(code,permissions,results);
        if (code == 1) {
            refresh();
            if (!notificationsReady()) Toast.makeText(this,"Cần thông báo để bạn thấy và dừng dịch vụ USB. Bạn có thể bật lại trong Cài đặt.", Toast.LENGTH_LONG).show();
        }
    }
    void showGuide() {
        guide = new AlertDialog.Builder(this).setTitle("Cấp quyền trên Windows")
            .setMessage("Android không hiện hộp thoại cho quyền WRITE_SECURE_SETTINGS. Quyền này cho phép thay đổi nhiều cài đặt hệ thống.\n\n1. Cắm cáp USB và cho phép máy tính cá nhân gỡ lỗi.\n\n2. Mở Mirra trên Windows → Cứu hộ & dự phòng → Dự phòng Android.\n\n3. Kiểm tra đúng điện thoại, chọn 2. Cấp quyền rồi xác nhận trên máy tính.\n\nMàn hình này sẽ tự cập nhật khi nhận quyền.")
            .setPositiveButton("Đã hiểu",null).show();
    }
    void refresh() {
        refreshRescue();
        boolean paired = Monitor.prefs(this).contains(Cast.VIEWER);
        remember.setVisibility(paired || Cast.running ? View.GONE : View.VISIBLE);
        forget.setVisibility(paired && !Cast.running ? View.VISIBLE : View.GONE);
        pairingHelp.setVisibility(Cast.running ? View.GONE : View.VISIBLE);
        pairingHelp.setText(paired ? "Đã ghép một máy tính. Mỗi khi bạn cho phép chia sẻ, máy này có thể xem mà không cần nhập lại mã." :
            "Chỉ bật khi dùng máy tính riêng. Sau lần nhập mã đầu tiên, máy đó có thể tự kết nối mỗi khi bạn cho phép chia sẻ.");
        cast.setText(Cast.running ? "Dừng chia sẻ" : "Chia sẻ màn hình");
        castInfo.setText(Cast.status);
        castInfo.setTextColor(Cast.running ? blue : muted);
        boolean active = Monitor.running, granted = Monitor.allowed(this);
        boolean notified = notificationsReady();
        if (granted && guide != null && guide.isShowing()) guide.dismiss();
        state.setText(active ? "Đang theo dõi USB" : !granted ? "Cần quyền từ máy tính" : !notified ? "Cần bật thông báo" : "Sẵn sàng");
        info.setText(!granted ? "Trên Windows, mở Mirra → Cứu hộ & dự phòng → Dự phòng Android → 2. Cấp quyền. Android không hiện hộp thoại cho quyền này." :
                !notified ? "Đã có quyền hệ thống. Cho phép thông báo để xem và dừng dịch vụ USB khi cần." :
                "Sau 3 giây kết nối USB, Mirra sẽ thử bật gỡ lỗi. Máy tính mới vẫn cần bạn xác nhận trên điện thoại.");
        toggle.setText(active ? "Dừng theo dõi" : !granted ? "Xem cách cấp quyền" : !notified ? "Cho phép thông báo" : "Bật theo dõi USB");
        notifications.setVisibility(!notified && (!granted || active) ? View.VISIBLE : View.GONE);
        last.setText(Monitor.prefs(this).getString("last","Chưa có yêu cầu bật gỡ lỗi."));
    }
    void change() {
        if (Monitor.running) {
            Monitor.prefs(this).edit().putBoolean("enabled",false).apply();
            stopService(new Intent(this,Monitor.class)); return;
        }
        if (!Monitor.allowed(this)) { showGuide(); return; }
        if (!notificationsReady()) { askNotifications(); return; }
        new AlertDialog.Builder(this).setTitle("Bật theo dõi USB?")
            .setMessage("Mirra dùng quyền WRITE_SECURE_SETTINGS để thử bật gỡ lỗi khi nhận USB. Máy tính từng được cấp quyền có thể truy cập điện thoại. Hãy dừng theo dõi trước khi dùng cổng lạ.")
            .setNegativeButton("Hủy",null).setPositiveButton("Bật",(dialog,id)-> {
                if (!Monitor.allowed(this) || !notificationsReady()) { refresh(); return; }
                Monitor.prefs(this).edit().putBoolean("enabled",true).apply();
                try { startForegroundService(new Intent(this,Monitor.class)); }
                catch (RuntimeException e) {
                    Monitor.prefs(this).edit().putBoolean("enabled",false).apply();
                    Toast.makeText(this,"Android chặn dịch vụ nền.",Toast.LENGTH_LONG).show();
                }
            }).show();
    }
}
