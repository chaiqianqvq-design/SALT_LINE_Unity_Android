package com.saltline.network;

import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.PendingIntent;
import android.content.Intent;
import android.content.pm.ServiceInfo;
import android.net.VpnService;
import android.os.Build;
import android.os.ParcelFileDescriptor;
import com.easytier.jni.EasyTierJNI;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.atomic.AtomicBoolean;

public final class RoomVpnService extends VpnService {
    // Native calls stay ordered even when Android recreates the service.
    private static final ExecutorService worker = Executors.newSingleThreadExecutor();
    private static int nativeOwner = -1; // Accessed only by worker.
    private final AtomicBoolean destroyed = new AtomicBoolean();
    private volatile int request = -1;

    @Override public int onStartCommand(Intent intent, int flags, int startId) {
        if (intent == null) { stopSelf(); return START_NOT_STICKY; }
        final int next = intent.getIntExtra("generation", -1);
        if (!RoomNetwork.current(next)) { stopSelfResult(startId); return START_NOT_STICKY; }
        request = next;
        try { showNotification(); }
        catch (RuntimeException failure) {
            RoomNetwork.fail(next, "系统未允许保持联机连接");
            stopSelfResult(startId);
            return START_NOT_STICKY;
        }
        final String config = intent.getStringExtra("config");
        final String address = intent.getStringExtra("address");
        worker.execute(new Runnable() { @Override public void run() {
            connect(next, config, address, startId);
        }});
        return START_NOT_STICKY;
    }

    private void connect(int next, String config, String address, int startId) {
        if (destroyed.get() || !RoomNetwork.current(next)) return;
        try {
            if (config == null || config.length() > 4096 ||
                address == null || !address.matches("10\\.203\\.77\\.[0-9]{1,3}"))
                throw new IllegalArgumentException();
            EasyTierJNI.deleteNetworkInstance(RoomNetwork.INSTANCE);
            nativeOwner = next;
            if (EasyTierJNI.parseConfig(config) != 0 ||
                EasyTierJNI.runNetworkInstance(config) != 0)
                throw new IllegalStateException();
            if (destroyed.get() || !RoomNetwork.current(next)) {
                release(next);
                return;
            }
            Builder builder = new Builder().setSession("盐线联机")
                .setMtu(1380).addAddress(address, 24).addRoute("10.203.77.0", 24);
            builder.addAllowedApplication(getPackageName());
            builder.allowFamily(android.system.OsConstants.AF_INET6);
            ParcelFileDescriptor tun = builder.establish();
            if (tun == null) throw new IllegalStateException();
            int fd = tun.detachFd();
            try {
                if (EasyTierJNI.setTunFd(RoomNetwork.INSTANCE, fd) != 0)
                    throw new IllegalStateException();
            } catch (RuntimeException | LinkageError failure) {
                ParcelFileDescriptor.adoptFd(fd).close();
                throw failure;
            }
            RoomNetwork.update(next, "ready");
        } catch (Exception | LinkageError failure) {
            RoomNetwork.fail(next, "自动组网启动失败，请重新加入房间");
            release(next);
            stopSelfResult(startId);
        }
    }

    private static void release(int owner) {
        if (nativeOwner != owner) return;
        try { EasyTierJNI.deleteNetworkInstance(RoomNetwork.INSTANCE); }
        catch (RuntimeException | LinkageError ignored) {}
        nativeOwner = -1;
    }

    private void showNotification() {
        final String channel = "saltline-room";
        if (Build.VERSION.SDK_INT >= 26) {
            NotificationManager manager = getSystemService(NotificationManager.class);
            manager.createNotificationChannel(new NotificationChannel(channel,
                "联机连接", NotificationManager.IMPORTANCE_LOW));
        }
        Intent open = getPackageManager().getLaunchIntentForPackage(getPackageName());
        Notification.Builder builder = Build.VERSION.SDK_INT >= 26
            ? new Notification.Builder(this, channel) : new Notification.Builder(this);
        builder.setSmallIcon(android.R.drawable.stat_sys_upload_done)
            .setContentTitle("盐线联机").setContentText("房间连接运行中").setOngoing(true);
        if (open != null) builder.setContentIntent(PendingIntent.getActivity(this, 0, open,
            PendingIntent.FLAG_UPDATE_CURRENT | PendingIntent.FLAG_IMMUTABLE));
        if (Build.VERSION.SDK_INT >= 29)
            startForeground(7641, builder.build(), ServiceInfo.FOREGROUND_SERVICE_TYPE_CONNECTED_DEVICE);
        else startForeground(7641, builder.build());
    }

    @Override public void onRevoke() {
        RoomNetwork.fail(request, "联机连接已被系统关闭，请重新加入");
        stopSelf();
    }

    @Override public void onDestroy() {
        destroyed.set(true);
        RoomNetwork.fail(request, "联机连接已停止，请重新加入");
        final int previous = request;
        worker.execute(new Runnable() { @Override public void run() { release(previous); }});
        stopForeground(true);
        super.onDestroy();
    }
}
