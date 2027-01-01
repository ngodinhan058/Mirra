package io.mirra.usb;
import android.content.*;

public class RescueStop extends BroadcastReceiver {
    public void onReceive(Context context, Intent intent) {
        Rescue service = Rescue.instance;
        if (service != null) service.stop("Bạn đã dừng cứu hộ.");
    }
}
